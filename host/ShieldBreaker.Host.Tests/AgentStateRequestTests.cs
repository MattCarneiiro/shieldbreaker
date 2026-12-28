using System.Text;
using System.Text.Json.Nodes;

namespace ShieldBreaker.Host.Tests;

/// <summary>Asks for the state of a fake agent through the paired protocol.</summary>
public sealed class AgentStateRequestTests : IDisposable
{
    private sealed class Clock : TimeProvider
    {
        internal long Seconds;
        public override long TimestampFrequency => 1;
        public override long GetTimestamp() => Seconds;
    }

    private readonly Clock clock = new();
    private readonly FakeAgent fake = new();
    private readonly Workspace project = new("ShieldBreaker", @"C:\Work\Shield");
    private readonly ProjectSelection projects;
    private readonly AgentHub hub;
    private readonly DevRequests dev;
    private readonly ProbeProtocol protocol;

    public AgentStateRequestTests()
    {
        projects = new(new WorkspaceRegistry([project, new("Other", @"C:\Work\Other")]), _ => true);
        hub = new([FakeAgent.Definition], [fake], _ => { }, _ => true, clock);
        dev = new(new AgentStateHandler(hub), new AgentEventsHandler(hub));
        protocol = new(dev: dev);
    }

    public void Dispose() => hub.Dispose();

    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, name + ".json"));

    private static byte[] Request(string type, string extra) => Encoding.UTF8.GetBytes(
        $"{{\"version\":1,\"type\":\"{type}\",\"requestId\":\"2d7a5c19-4e63-4b0f-9a2d-8c5f1e7b3a46\"{extra}}}");

    private ProbeProtocol.Reply? Raw(byte[] request) => protocol.Respond(request, authenticated: true,
        session: new HostSnapshot(false, 1), projects: projects);

    private JsonNode Send(byte[] request) => JsonNode.Parse(Raw(request)!.Body)!;

    private JsonNode State() => Send(Fixture("agent_state"));

    private JsonNode? Session() => State()["data"]!["session"];

    private static (long, string, string?, long) Values(JsonNode session) => (session["id"]!.GetValue<long>(),
        session["state"]!.GetValue<string>(), session["lastTurn"]?.GetValue<string>(),
        session["seconds"]!.GetValue<long>());

    private void Allow()
    {
        projects.Describe(true, "ShieldBreaker");
        dev.SetAllowed("agent.read", true);
    }

    private AgentSession Start()
    {
        Assert.Equal(AgentStart.Started, hub.Start(FakeAgent.Definition, project, null, out var session));
        return session!;
    }

    [Fact]
    public void FixturesMatchAFinishedTurnAndReadingNeedsItsGrant()
    {
        Assert.Equal("blocked", State()["status"]!.GetValue<string>());
        dev.SetAllowed("agent.read", true);
        Assert.Equal("no_project", State()["status"]!.GetValue<string>());
        projects.Describe(true, "ShieldBreaker");
        Assert.Null(Session());

        var session = Start();
        session.Ready("thread");
        session.Prompt("Secret words");
        clock.Seconds = 12;
        session.TurnEnded(AgentTurn.Completed);
        var reply = Raw(Fixture("agent_state"))!;
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Fixture("agent_state_ack")), JsonNode.Parse(reply.Body)));
        Assert.Equal("", reply.LogMessage);
    }

    [Fact]
    public void TheStateFollowsTheSession()
    {
        Allow();
        var session = Start();
        Assert.Equal((1L, "starting", null, 0L), Values(Session()!));
        session.Prompt("Hello");
        clock.Seconds = 3;
        Assert.Equal((1L, "working", null, 3L), Values(Session()!));
        session.TurnEnded(AgentTurn.Interrupted);
        Assert.Equal((1L, "idle", "interrupted", 3L), Values(Session()!));
        session.Prompt("Again");
        session.Exited(null);
        Assert.Equal((1L, "ended", "failed", 0L), Values(Session()!));
        projects.Describe(true, "Other");
        Assert.Null(Session());
    }

    [Fact]
    public void EventsCarryTheStateOfTheirSession()
    {
        Allow();
        var session = Start();
        session.Ready("thread");
        session.Prompt("Hello");
        session.Event(AgentEventKind.Message, "Done");
        session.TurnEnded(AgentTurn.Failed, "No network");
        var reply = Send(Request("agent_events", ",\"cursor\":\"1:0\""));
        Assert.Equal((1L, "idle", "failed", 0L), Values(reply["data"]!["session"]!));
        Assert.Equal(3, reply["data"]!["events"]!.AsArray().Count);
    }

    [Fact]
    public void AnUnknownAgentIsNotFound()
    {
        Allow();
        Assert.Equal("not_found",
            Send(Request("agent_state", ",\"agent\":\"Gemini\""))["status"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("")]
    [InlineData(",\"agent\":1")]
    [InlineData(",\"agent\":\"\"")]
    [InlineData(",\"agent\":\"a/b\"")]
    [InlineData(",\"agent\":\"Codex\",\"session\":\"1\"")]
    public void MalformedRequestsCloseTheConnection(string extra)
    {
        Allow();
        Assert.Null(Raw(Request("agent_state", extra)));
    }
}
