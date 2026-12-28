using System.Text;
using System.Text.Json.Nodes;
using ShieldBreaker.Host.Commands;

namespace ShieldBreaker.Host.Tests;

/// <summary>Reads and answers approval requests of a fake agent through the paired protocol.</summary>
public sealed class AgentApprovalRequestTests : IDisposable
{
    private sealed class Clock : TimeProvider
    {
        public override long TimestampFrequency => 1;
        public override long GetTimestamp() => 0;
    }

    private readonly FakeAgent fake = new();
    private readonly Workspace project = new("ShieldBreaker", @"C:\Work\Shield");
    private readonly ProjectSelection projects;
    private readonly AgentHub hub;
    private readonly DevRequests dev;
    private readonly ProbeProtocol protocol;

    public AgentApprovalRequestTests()
    {
        projects = new(new WorkspaceRegistry([project, new("Other", @"C:\Work\Other")]), _ => true);
        hub = new([FakeAgent.Definition], [fake], _ => { }, _ => true, new Clock(),
            () => dev!.IsAllowed("agent.approve"));
        dev = new(new AgentApprovalHandler(hub), new AgentAnswerHandler(hub));
        protocol = new(dev: dev);
    }

    public void Dispose() => hub.Dispose();

    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, name + ".json"));

    private static byte[] Request(string type, string extra) => Encoding.UTF8.GetBytes(
        $"{{\"version\":1,\"type\":\"{type}\",\"requestId\":\"6a1f3c82-9d4b-4e07-b5a1-3c8e2f9d7b64\"{extra}}}");

    private static byte[] Query(long session = 1) => Request("agent_approval", $",\"session\":\"{session}\"");

    private static byte[] Answer(long approval, string decision, long session = 1) => Request("agent_answer",
        $",\"session\":\"{session}\",\"approval\":\"{approval}\",\"decision\":\"{decision}\"");

    private ProbeProtocol.Reply? Raw(byte[] request) => protocol.Respond(request, authenticated: true,
        session: new HostSnapshot(false, 1), projects: projects);

    private JsonNode Send(byte[] request) => JsonNode.Parse(Raw(request)!.Body)!;

    private string Status(byte[] request) => Send(request)["status"]!.GetValue<string>();

    private void Allow()
    {
        projects.Describe(true, "ShieldBreaker");
        dev.SetAllowed("agent.read", true);
        dev.SetAllowed("agent.approve", true);
    }

    private AgentSession Working()
    {
        Assert.Equal(AgentStart.Started, hub.Start(FakeAgent.Definition, project, null, out var session));
        session!.Ready("thread");
        session.Prompt("Hello");
        return session;
    }

    private static readonly AgentApproval Push = new("codex-1", "Run git push",
        "Command:\n    git push\nAgent's reason (text of the agent, not a part of the command):\n    Publish the branch");

    [Fact]
    public void FixturesMatchARequestAndItsAnswer()
    {
        Assert.Equal("blocked", Status(Fixture("agent_approval")));
        Assert.Equal("blocked", Status(Fixture("agent_answer")));
        dev.SetAllowed("agent.read", true);
        dev.SetAllowed("agent.approve", true);
        Assert.Equal("no_project", Status(Fixture("agent_approval")));
        Assert.Equal("no_project", Status(Fixture("agent_answer")));
        projects.Describe(true, "ShieldBreaker");
        Assert.Equal("gone", Status(Fixture("agent_approval")));
        Assert.Equal("gone", Status(Fixture("agent_answer")));

        var session = Working();
        session.RequestApproval(Push);
        var read = Raw(Fixture("agent_approval"))!;
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Fixture("agent_approval_ack")), JsonNode.Parse(read.Body)));
        Assert.Equal("", read.LogMessage);

        var answered = Raw(Fixture("agent_answer"))!;
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Fixture("agent_answer_ack")), JsonNode.Parse(answered.Body)));
        Assert.Equal("Tablet agent_answer: Codex in ShieldBreaker, allowed.", answered.LogMessage);
        Assert.Equal("answer codex-1 allow", fake.Opened[0].Calls[^1]);
        var repeated = Raw(Fixture("agent_answer"))!;
        Assert.Equal("", repeated.LogMessage);
        Assert.Equal("gone", JsonNode.Parse(repeated.Body)!["status"]!.GetValue<string>());

        var empty = Send(Fixture("agent_approval"))["data"]!;
        Assert.Equal((0, "Codex"), (empty["waiting"]!.GetValue<int>(), empty["agent"]!.GetValue<string>()));
        Assert.Null(empty["approval"]);
        Assert.True(empty.AsObject().ContainsKey("approval"));
    }

    [Fact]
    public void ADeclineNamesNoTextOnTheConsole()
    {
        Allow();
        Working().RequestApproval(Push);
        var reply = Raw(Answer(1, "decline"))!;
        Assert.Equal("Tablet agent_answer: Codex in ShieldBreaker, declined.", reply.LogMessage);
        Assert.Equal("answer codex-1 decline", fake.Opened[0].Calls[^1]);
        Assert.Contains("Session 1: Codex in ShieldBreaker is working.",
            new AgentCommands(hub).Actions["list"]().Message);
    }

    [Fact]
    public void AnAllowNeedsTheRequestToHaveBeenSent()
    {
        Allow();
        Working().RequestApproval(Push);
        Assert.Equal("gone", Status(Answer(1, "allow")));
        Send(Query());
        Assert.Equal("answered", Status(Answer(1, "allow")));
    }

    [Fact]
    public void ARequestBelongsToItsProjectAndSession()
    {
        Allow();
        var session = Working();
        session.RequestApproval(Push);
        Send(Query());
        Assert.Equal("gone", Status(Query(2)));
        Assert.Equal("gone", Status(Answer(1, "allow", session: 2)));
        Assert.Equal("gone", Status(Answer(2, "allow")));
        projects.Describe(true, "Other");
        Assert.Equal("gone", Status(Query()));
        Assert.Equal("gone", Status(Answer(1, "allow")));
        projects.Describe(true, "ShieldBreaker");
        session.Exited(null);
        Assert.Equal("gone", Status(Query()));
        Assert.Equal("gone", Status(Answer(1, "allow")));
        Assert.DoesNotContain(fake.Opened[0].Calls, call => call.StartsWith("answer", StringComparison.Ordinal));
    }

    [Fact]
    public void ARevokedGrantBlocksTheAnswerAndTheNextReadDeclines()
    {
        Allow();
        Working().RequestApproval(Push);
        Send(Query());
        dev.SetAllowed("agent.approve", false);
        Assert.Equal("blocked", Status(Answer(1, "allow")));
        Assert.Equal(0, Send(Query())["data"]!["waiting"]!.GetValue<int>());
        Assert.Equal("answer codex-1 decline", fake.Opened[0].Calls[^1]);
        dev.SetAllowed("agent.approve", true);
        Assert.Equal("gone", Status(Answer(1, "allow")));
    }

    [Fact]
    public void TheLargestRequestFitsItsFrame()
    {
        var long_ = new Workspace(new string('漢', 32), @"C:\Work\Long");
        var definition = FakeAgent.Definition with { Name = new string('漢', 32) };
        using var full = new AgentHub([definition], [fake], _ => { }, _ => true, new Clock(), () => true);
        var selection = new ProjectSelection(new WorkspaceRegistry([long_]), _ => true);
        selection.Describe(true, long_.Name);
        var requests = new DevRequests(new AgentApprovalHandler(full));
        requests.SetAllowed("agent.read", true);
        Assert.Equal(AgentStart.Started, full.Start(definition, long_, null, out var session));
        session!.Prompt("Hello");
        // Characters beyond the basic plane need the most bytes of the frame for each character of the title.
        string title = string.Concat(Enumerable.Repeat("😀", 200));
        string detail = string.Concat(Enumerable.Repeat("😀", (AgentSession.MaxDetailBytes - 2) / 12));
        for (int number = 0; number < AgentSession.MaxApprovals; number++)
            session.RequestApproval(new($"{number}", title, detail));

        var reply = new ProbeProtocol(dev: requests).Respond(Query(), authenticated: true,
            session: new HostSnapshot(false, 1), projects: selection)!;
        var data = JsonNode.Parse(reply.Body)!["data"]!;
        Assert.Equal(detail, data["approval"]!["detail"]!.GetValue<string>());
        Assert.InRange(reply.Body.Length, AgentSession.MaxDetailBytes, DevRequests.ReplyLimit);
    }

    [Theory]
    [InlineData("agent_approval", "")]
    [InlineData("agent_approval", ",\"session\":1")]
    [InlineData("agent_approval", ",\"session\":\"0\"")]
    [InlineData("agent_approval", ",\"session\":\"1\",\"approval\":\"1\"")]
    [InlineData("agent_answer", ",\"session\":\"1\",\"approval\":\"1\"")]
    [InlineData("agent_answer", ",\"session\":\"1\",\"approval\":\"0\",\"decision\":\"allow\"")]
    [InlineData("agent_answer", ",\"session\":\"1\",\"approval\":1,\"decision\":\"allow\"")]
    [InlineData("agent_answer", ",\"session\":\"1\",\"approval\":\"1\",\"decision\":\"acceptForSession\"")]
    [InlineData("agent_answer", ",\"session\":\"1\",\"approval\":\"1\",\"decision\":true")]
    [InlineData("agent_answer", ",\"session\":\"1\",\"approval\":\"1\",\"decision\":\"allow\",\"all\":\"1\"")]
    public void MalformedRequestsCloseTheConnection(string type, string extra)
    {
        Allow();
        Assert.Null(Raw(Request(type, extra)));
    }

    [Fact]
    public void TheGrantsAreSeparateAndStartBlocked()
    {
        Assert.Equal(["agent.approve", "agent.read"], dev.Permissions.Select(permission => permission.Id));
        Assert.Equal("Allow or decline what an agent asks to do.", AgentPermissions.Approve.Description);
        Assert.All(dev.Permissions, permission => Assert.False(dev.IsAllowed(permission.Id)));
    }
}
