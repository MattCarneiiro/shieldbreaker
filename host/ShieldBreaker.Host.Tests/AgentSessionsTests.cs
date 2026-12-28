using System.Text;
using System.Text.Json.Nodes;

namespace ShieldBreaker.Host.Tests;

/// <summary>Several sessions of fake agents, listed and ended through the paired protocol.</summary>
public sealed class AgentSessionsTests : IDisposable
{
    private sealed class Clock : TimeProvider
    {
        internal long Seconds;
        public override long TimestampFrequency => 1;
        public override long GetTimestamp() => Seconds;
    }

    private static readonly AgentDefinition Codex = FakeAgent.Definition;
    private static readonly AgentDefinition Claude =
        new("Claude", AgentKind.ClaudeCode, @"C:\Tools\claude.exe", AgentAccess.Read);

    private readonly Clock clock = new();
    private readonly FakeAgent fake = new();
    private readonly FakeAgent claude = new(AgentKind.ClaudeCode);
    private readonly Workspace project = new("ShieldBreaker", @"C:\Work\Shield");
    private readonly Workspace other = new("Other", @"C:\Work\Other");
    private readonly ProjectSelection projects;
    private readonly AgentHub hub;
    private readonly DevRequests dev;
    private readonly ProbeProtocol protocol;
    private readonly List<string> log = [];

    public AgentSessionsTests()
    {
        projects = new(new WorkspaceRegistry([project, other]), _ => true);
        hub = new([Codex, Claude], [fake, claude], log.Add, _ => true, clock);
        dev = new(new AgentSessionsHandler(hub), new AgentCloseHandler(hub), new AgentStateHandler(hub),
            new AgentPromptHandler(hub));
        protocol = new(dev: dev);
    }

    public void Dispose() => hub.Dispose();

    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, name + ".json"));

    private static byte[] Request(string type, string extra = "") => Encoding.UTF8.GetBytes(
        $"{{\"version\":1,\"type\":\"{type}\",\"requestId\":\"7b1d4e92-3a6c-4f58-9b07-2c8e5a1f6d34\"{extra}}}");

    private ProbeProtocol.Reply? Raw(byte[] request) => protocol.Respond(request, authenticated: true,
        session: new HostSnapshot(false, 1), projects: projects);

    private JsonNode Send(byte[] request) => JsonNode.Parse(Raw(request)!.Body)!;

    private string Status(byte[] request) => Send(request)["status"]!.GetValue<string>();

    private string Close(long session) => Status(Request("agent_close", $",\"session\":\"{session}\""));

    private JsonNode List() => Send(Fixture("agent_sessions"))["data"]!;

    private static long[] Ids(JsonNode list) =>
        [.. list["sessions"]!.AsArray().Select(item => item!["session"]!["id"]!.GetValue<long>())];

    private void Allow()
    {
        projects.Describe(true, "ShieldBreaker");
        dev.SetAllowed("agent.read", true);
        dev.SetAllowed("agent.cancel", true);
    }

    private AgentSession Start(AgentDefinition? agent = null, Workspace? workspace = null, string? savedId = null)
    {
        Assert.Equal(AgentStart.Started, hub.Start(agent ?? Codex, workspace ?? project, savedId, out var session));
        return session!;
    }

    private AgentSession Idle(string prompt = "Hello", Workspace? workspace = null)
    {
        var session = Start(workspace: workspace);
        session.Ready("thread " + session.Id);
        Assert.Equal(AgentPrompt.Accepted, session.Prompt(prompt));
        session.TurnEnded(AgentTurn.Completed);
        return session;
    }

    [Fact]
    public void FixturesListAndEndSessionsAfterTheirGrants()
    {
        Assert.Equal("blocked", Status(Fixture("agent_sessions")));
        Assert.Equal("blocked", Status(Fixture("agent_close")));
        dev.SetAllowed("agent.read", true);
        dev.SetAllowed("agent.cancel", true);
        Assert.Equal("no_project", Status(Fixture("agent_close")));
        // The list covers every project, so it needs none.
        Assert.Empty(List()["sessions"]!.AsArray());
        projects.Describe(true, "ShieldBreaker");

        var first = Start();
        first.Ready("thread");
        first.Prompt("Fix the failing test.");
        clock.Seconds = 12;
        first.TurnEnded(AgentTurn.Completed);
        Start(Claude);
        var reply = Raw(Fixture("agent_sessions"))!;
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Fixture("agent_sessions_ack")), JsonNode.Parse(reply.Body)));
        Assert.Equal("", reply.LogMessage);

        var closed = Raw(Fixture("agent_close"))!;
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Fixture("agent_close_ack")), JsonNode.Parse(closed.Body)));
        Assert.Equal("Tablet agent_close: Codex in ShieldBreaker.", closed.LogMessage);
        Assert.Equal("dispose", fake.Opened[0].Calls[^1]);
        Assert.Equal([2], Ids(List()));
        Assert.Equal("gone", Status(Fixture("agent_close")));
    }

    [Fact]
    public void AnAgentKeepsSeveralSessionsOfOneProject()
    {
        Allow();
        var first = Start();
        var second = Start();
        first.Prompt("One");
        second.Prompt("Two");
        Assert.Equal(2, fake.Opened.Count);
        Assert.DoesNotContain("dispose", fake.Opened[0].Calls);
        Assert.Equal([first, second], hub.Sessions("ShieldBreaker"));
        // The latest prompt or creation comes first.
        Assert.Equal([2, 1], Ids(List()));
        first.TurnEnded(AgentTurn.Completed);
        first.Prompt("Again");
        Assert.Equal([1, 2], Ids(List()));
    }

    [Fact]
    public void ARunningSavedConversationKeepsItsSession()
    {
        var first = Start(savedId: "saved");
        Assert.Equal(AgentStart.Open, hub.Start(Codex, project, "saved", out var again));
        Assert.Same(first, again);
        // An agent can report another ID than the one that was asked for. Both lead to this session.
        first.Ready("forked");
        Assert.Equal(AgentStart.Open, hub.Start(Codex, project, "forked", out again));
        Assert.Equal(AgentStart.Open, hub.Start(Codex, project, "saved", out again));
        Assert.Single(fake.Opened);

        Start(Claude, savedId: "saved");
        Start(workspace: other, savedId: "saved");
        first.Exited(null);
        Assert.NotSame(first, Start(savedId: "saved"));
    }

    [Fact]
    public void TheTitleIsTheFirstLineOfTheFirstPrompt()
    {
        var session = Start();
        session.Ready("thread");
        Assert.Null(session.Title);
        session.Prompt("\n  Fix the build  \nand the tests");
        session.TurnEnded(AgentTurn.Completed);
        session.Prompt("Something else");
        Assert.Equal("Fix the build", session.Title);

        var exact = Start();
        exact.Prompt(new string('a', 60));
        Assert.Equal(new string('a', 60), exact.Title);
        var longer = Start();
        longer.Prompt(new string('a', 58) + "😀bc");
        Assert.Equal(new string('a', 58) + "…", longer.Title);
    }

    [Fact]
    public void TheListKeepsEightAndDropsTheEndedSessionUsedLongestAgo()
    {
        var sessions = new List<AgentSession>();
        for (int number = 0; number < AgentHub.MaxSessions; number++)
        {
            var session = Start();
            session.Ready("thread");
            sessions.Add(session);
            if (number > 0) session.Exited(null);
        }
        // The first one is the oldest, but it takes a prompt after all the others were created.
        sessions[0].Prompt("Again");
        sessions[0].Exited(null);
        var ninth = Start();
        Assert.Equal([sessions[0], .. sessions.Skip(2), ninth], hub.Sessions());
        Assert.Equal("dispose", fake.Opened[1].Calls[^1]);
    }

    [Fact]
    public void ARunningSessionIsNeverDropped()
    {
        var oldest = Start();
        oldest.Ready("thread");
        for (int number = 0; number < AgentHub.MaxSessions; number++)
        {
            var session = Start();
            session.Ready("thread");
            session.Exited(null);
        }
        Assert.Equal(AgentHub.MaxSessions, hub.Sessions().Count);
        Assert.Contains(oldest, hub.Sessions());
        Assert.DoesNotContain("dispose", fake.Opened[0].Calls);
    }

    [Fact]
    public void ABusySessionStaysAndAnEndedOneCanLeave()
    {
        Allow();
        var session = Start();
        Assert.Equal("busy", Close(1));
        session.Ready("thread");
        session.Prompt("Hello");
        Assert.Equal("busy", Close(1));
        session.RequestApproval(new("1", "Run", "run"));
        Assert.Equal("busy", Close(1));
        Assert.DoesNotContain("dispose", fake.Opened[0].Calls);
        session.TurnEnded(AgentTurn.Completed);
        session.Exited(null);
        Assert.Equal("closed", Close(1));
        Assert.Empty(hub.Sessions());

        // Only the selected project.
        Idle(workspace: other);
        Assert.Equal("gone", Close(2));
        projects.Describe(true, "Other");
        Assert.Equal("closed", Close(2));
    }

    [Fact]
    public void APromptThatArrivesWithTheEndReachesNoProgram()
    {
        var session = Idle();
        Assert.Equal(AgentClose.Closed, hub.Close(session.Id, project.Name));
        Assert.Equal(AgentPrompt.Ended, session.Prompt("Late"));
        Assert.Equal(["prompt Hello", "dispose"], fake.Opened[0].Calls);
        session.Exited(null);
        Assert.Equal(AgentState.Ended, session.Snapshot.State);
    }

    [Fact]
    public void TheStatePrefersARunningSessionUsedLatest()
    {
        Allow();
        long State() => Send(Fixture("agent_state"))["data"]!["session"]!["id"]!.GetValue<long>();
        var first = Idle();
        var second = Idle();
        Assert.Equal(2, State());
        first.Prompt("Again");
        Assert.Equal(1, State());
        first.TurnEnded(AgentTurn.Completed);
        first.Exited(null);
        Assert.Equal(2, State());
        second.Exited(null);
        Assert.Equal(1, State());
    }

    [Fact]
    public void TheLongestListFitsItsFrame()
    {
        Allow();
        string name = new('漢', 32);
        var wide = new Workspace(name, @"C:\Work\Wide");
        var long1 = new AgentDefinition(name, AgentKind.Codex, @"C:\Tools\codex.exe", AgentAccess.Read);
        using var full = new AgentHub([long1], [fake], _ => { }, _ => true);
        for (int number = 0; number < AgentHub.MaxSessions; number++)
        {
            Assert.Equal(AgentStart.Started, full.Start(long1, wide, null, out var session));
            session!.Prompt(string.Concat(Enumerable.Repeat("😀", 100)));
            session.Exited(null);
        }
        var requests = new DevRequests(new AgentSessionsHandler(full));
        requests.SetAllowed("agent.read", true);
        var reply = new ProbeProtocol(dev: requests).Respond(Fixture("agent_sessions"), authenticated: true,
            session: new HostSnapshot(false, 1), projects: projects)!;
        Assert.InRange(reply.Body.Length, 1, AgentSessionsHandler.ReplyBytes);
        var data = JsonNode.Parse(reply.Body)!["data"]!;
        Assert.True(data["truncated"]!.GetValue<bool>());
        Assert.InRange(data["sessions"]!.AsArray().Count, 1, AgentHub.MaxSessions - 1);
        Assert.Equal(8, Ids(data)[0]);
    }

    [Theory]
    [InlineData("agent_sessions", ",\"project\":\"ShieldBreaker\"")]
    [InlineData("agent_close", "")]
    [InlineData("agent_close", ",\"session\":1")]
    [InlineData("agent_close", ",\"session\":\"0\"")]
    [InlineData("agent_close", ",\"session\":\"01\"")]
    [InlineData("agent_close", ",\"session\":\"1\",\"force\":\"yes\"")]
    public void MalformedRequestsCloseTheConnection(string type, string extra)
    {
        Allow();
        Assert.Null(Raw(Request(type, extra)));
    }
}
