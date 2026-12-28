using System.Text;
using System.Text.Json.Nodes;

namespace ShieldBreaker.Host.Tests;

/// <summary>Collects the notices of fake agents and reads them through the paired protocol.</summary>
public sealed class AgentNoticesTests : IDisposable
{
    /// <summary>A clock whose one timer only runs when a test fires it.</summary>
    private sealed class Clock : TimeProvider, ITimer
    {
        private Action? fire;

        internal void Fire() => fire!();

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            fire = () => callback(state);
            return this;
        }

        public bool Change(TimeSpan dueTime, TimeSpan period) => false;
        public void Dispose() { }
        public ValueTask DisposeAsync() => default;
    }

    private readonly Clock clock = new();
    private readonly FakeAgent fake = new();
    private readonly List<string> log = [];
    private readonly Workspace project = new("ShieldBreaker", @"C:\Work\Shield");
    private readonly ProjectSelection projects;
    private readonly AgentHub hub;
    private readonly DevRequests dev;
    private bool approve;
    private readonly ProbeProtocol protocol;

    public AgentNoticesTests()
    {
        projects = new(new WorkspaceRegistry([project]), _ => true);
        hub = new([FakeAgent.Definition], [fake], log.Add, _ => true, clock, () => approve);
        // The list handler registers the grant that the notices read.
        DevRequests requests = null!;
        requests = new(new AgentListHandler(hub),
            new AgentNoticesHandler(hub, () => requests.IsAllowed(AgentPermissions.Read.Id)));
        dev = requests;
        protocol = new(dev: dev);
    }

    public void Dispose() => hub.Dispose();

    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, name + ".json"));

    private static byte[] Request(string extra) => Encoding.UTF8.GetBytes(
        $"{{\"version\":1,\"type\":\"agent_notices\",\"requestId\":\"3f8c2a91-5d47-4e06-a1b3-9c7e4d2f8a65\"{extra}}}");

    private ProbeProtocol.Reply? Raw(byte[] request) => protocol.Respond(request, authenticated: true,
        session: new HostSnapshot(false, 1), projects: projects);

    private JsonNode Send(string cursor) => JsonNode.Parse(Raw(Request($",\"cursor\":\"{cursor}\""))!.Body)!;

    private JsonNode Data(string cursor) => Send(cursor)["data"]!;

    private JsonNode All() => Data("00000000:0");

    private static string Cursor(JsonNode data) => data["cursor"]!.GetValue<string>();

    private static string[] Kinds(JsonNode data) =>
        [.. data["notices"]!.AsArray().Select(item => $"{item!["kind"]} {item["session"]}")];

    private void Allow() => dev.SetAllowed("agent.read", true);

    private AgentSession Start(Workspace? workspace = null)
    {
        Assert.Equal(AgentStart.Started, hub.Start(FakeAgent.Definition, workspace ?? project, null, out var session));
        return session!;
    }

    private AgentSession Working(Workspace? workspace = null)
    {
        var session = Start(workspace);
        session.Ready("thread");
        Assert.Equal(AgentPrompt.Accepted, session.Prompt("Secret words"));
        return session;
    }

    [Fact]
    public void FixturesAnswerOffWithoutTheGrantAndPrintNothing()
    {
        var session = Working();
        session.TurnEnded(AgentTurn.Completed);
        session.Exited(null);
        var off = Raw(Fixture("agent_notices"))!;
        Assert.Equal("off", JsonNode.Parse(off.Body)!["status"]!.GetValue<string>());
        Assert.Null(JsonNode.Parse(off.Body)!["data"]);
        Assert.Equal("", off.LogMessage);

        Allow();
        var reply = Raw(Fixture("agent_notices"))!;
        Assert.Equal("", reply.LogMessage);
        var expected = JsonNode.Parse(Fixture("agent_notices_ack"))!;
        // The instance is random for each Host run.
        expected["data"]!["cursor"] = hub.Notices.Instance + ":2";
        Assert.True(JsonNode.DeepEquals(expected, JsonNode.Parse(reply.Body)));
        Assert.DoesNotContain("Secret", Encoding.UTF8.GetString(reply.Body));

        dev.SetAllowed("agent.read", false);
        Assert.Equal("off", Send("new")["status"]!.GetValue<string>());
    }

    [Fact]
    public void ANewCursorSkipsWhatHappenedBefore()
    {
        Allow();
        var session = Working();
        session.TurnEnded(AgentTurn.Completed);
        var first = Data("new");
        Assert.Empty(Kinds(first));
        Assert.False(first["skipped"]!.GetValue<bool>());
        Assert.Matches("^[0-9a-f]{8}:1$", Cursor(first));
        Assert.Empty(Kinds(Data(Cursor(first))));

        session.Prompt("Again");
        session.TurnEnded(AgentTurn.Failed, "Secret reason");
        var next = Data(Cursor(first));
        Assert.Equal(["failed 1"], Kinds(next));
        Assert.Empty(Kinds(Data(Cursor(next))));
    }

    [Fact]
    public void OnlyWhatTheUserDidNotAskForIsNews()
    {
        Allow();
        var interrupted = Working();
        interrupted.Interrupt();
        interrupted.TurnEnded(AgentTurn.Interrupted);
        var abandoned = Working();
        abandoned.Interrupt();
        clock.Fire();
        abandoned.Exited(null);
        var closed = Working();
        closed.TurnEnded(AgentTurn.Interrupted);
        hub.Close(closed.Id, project.Name);
        closed.Exited(null);
        Assert.Empty(Kinds(All()));

        var waiting = Working();
        // An approval that is declined at once is not a wait.
        waiting.RequestApproval(new("1", "Run", "run"));
        Assert.Empty(Kinds(All()));
        approve = true;
        waiting.RequestApproval(new("2", "Run", "run"));
        waiting.RequestApproval(new("2", "Run", "run"));
        Assert.Equal(["waiting 4"], Kinds(All()));

        Working();
        hub.Dispose();
        foreach (var connection in fake.Opened) connection.Sink.Exited(null);
        Assert.Equal(1, hub.Notices.Position);
    }

    [Fact]
    public void AFailureThatEndsTheProgramIsOneNotice()
    {
        Allow();
        var during = Working();
        during.Exited("Secret reason");
        var after = Working();
        after.TurnEnded(AgentTurn.Failed, "No network");
        after.Exited(null);
        Start().Exited(null);
        var quiet = Start();
        quiet.Ready("thread");
        quiet.Exited(null);
        Assert.Equal(["failed 1", "failed 2", "failed 3", "ended 4"], Kinds(All()));
    }

    [Fact]
    public void TheLatest32StayAndAnotherRunStartsAtTheOldest()
    {
        Allow();
        var session = Working();
        for (int number = 0; number < AgentNotices.MaxNotices + 3; number++)
        {
            session.TurnEnded(number % 2 == 0 ? AgentTurn.Completed : AgentTurn.Failed);
            session.Prompt("Next");
        }
        string instance = hub.Notices.Instance;
        var other = All();
        Assert.True(other["skipped"]!.GetValue<bool>());
        Assert.InRange(Kinds(other).Length, 1, AgentNotices.MaxNotices);
        Assert.True(Data($"{instance}:2")["skipped"]!.GetValue<bool>());
        Assert.False(Data($"{instance}:3")["skipped"]!.GetValue<bool>());
        // A position that never existed starts at the oldest notice too.
        Assert.Equal(Cursor(other), Cursor(Data($"{instance}:999")));
        Assert.Equal(["completed 1"], Kinds(Data($"{instance}:34")));
        Assert.Empty(Kinds(Data($"{instance}:35")));
    }

    [Fact]
    public void NoticesOfRemovedSessionsAreSkipped()
    {
        Allow();
        var gone = Working();
        gone.TurnEnded(AgentTurn.Completed);
        var kept = Working();
        kept.TurnEnded(AgentTurn.Completed);
        hub.Close(gone.Id, project.Name);
        var data = All();
        Assert.Equal(["completed 2"], Kinds(data));
        Assert.Equal(hub.Notices.Instance + ":2", Cursor(data));
        hub.Close(kept.Id, project.Name);
        Assert.Empty(Kinds(All()));
        Assert.Equal(hub.Notices.Instance + ":2", Cursor(All()));
    }

    [Fact]
    public void ALongListArrivesInPartsThatFitTheFrame()
    {
        var wide = new Workspace(new string('漢', 32), @"C:\Work\Wide");
        var definition = new AgentDefinition(new string('漢', 32), AgentKind.Codex, @"C:\Tools\codex.exe",
            AgentAccess.Read);
        using var full = new AgentHub([definition], [fake], _ => { }, _ => true);
        Assert.Equal(AgentStart.Started, full.Start(definition, wide, null, out var session));
        session!.Ready("thread");
        for (int number = 0; number < AgentNotices.MaxNotices; number++)
        {
            session.Prompt("Next");
            session.TurnEnded(AgentTurn.Completed);
        }
        DevRequests requests = null!;
        requests = new(new AgentListHandler(full),
            new AgentNoticesHandler(full, () => requests.IsAllowed(AgentPermissions.Read.Id)));
        requests.SetAllowed("agent.read", true);
        var reader = new ProbeProtocol(dev: requests);
        string cursor = "00000000:0";
        int received = 0, parts = 0;
        do
        {
            var reply = reader.Respond(Request($",\"cursor\":\"{cursor}\""), authenticated: true,
                session: new HostSnapshot(false, 1), projects: projects)!;
            Assert.InRange(reply.Body.Length, 1, AgentNoticesHandler.ReplyBytes);
            var data = JsonNode.Parse(reply.Body)!["data"]!;
            received += data["notices"]!.AsArray().Count;
            cursor = Cursor(data);
            parts++;
        }
        while (cursor != full.Notices.Instance + ":32" && parts < 10);
        Assert.Equal(AgentNotices.MaxNotices, received);
        Assert.InRange(parts, 2, 5);
    }

    [Theory]
    [InlineData("")]
    [InlineData(",\"cursor\":1")]
    [InlineData(",\"cursor\":\"\"")]
    [InlineData(",\"cursor\":\"0\"")]
    [InlineData(",\"cursor\":\"9A1F4C2E:0\"")]
    [InlineData(",\"cursor\":\"9a1f4c2:0\"")]
    [InlineData(",\"cursor\":\"9a1f4c2e:01\"")]
    [InlineData(",\"cursor\":\"9a1f4c2e:-1\"")]
    [InlineData(",\"cursor\":\"new\",\"project\":\"ShieldBreaker\"")]
    public void MalformedRequestsCloseTheConnection(string extra)
    {
        Allow();
        Assert.Null(Raw(Request(extra)));
    }
}
