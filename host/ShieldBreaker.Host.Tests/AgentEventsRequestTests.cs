using System.Text;
using System.Text.Json.Nodes;

namespace ShieldBreaker.Host.Tests;

/// <summary>Reads the events of a fake agent through the paired protocol.</summary>
public sealed class AgentEventsRequestTests : IDisposable
{
    private readonly FakeAgent fake = new();
    private readonly Workspace project = new("ShieldBreaker", @"C:\Work\Shield");
    private readonly ProjectSelection projects;
    private readonly AgentHub hub;
    private readonly DevRequests dev;
    private readonly ProbeProtocol protocol;

    public AgentEventsRequestTests()
    {
        projects = new(new WorkspaceRegistry([project, new("Other", @"C:\Work\Other")]), _ => true);
        hub = new([FakeAgent.Definition], [fake], _ => { }, _ => true);
        dev = new(new AgentEventsHandler(hub));
        protocol = new(dev: dev);
    }

    public void Dispose() => hub.Dispose();

    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, name + ".json"));

    private static byte[] Request(string extra) => Encoding.UTF8.GetBytes(
        $"{{\"version\":1,\"type\":\"agent_events\",\"requestId\":\"9b4f2d61-7a3c-4e58-8c1d-2f6a9e0b5c34\"{extra}}}");

    private ProbeProtocol.Reply? Raw(byte[] request) => protocol.Respond(request, authenticated: true,
        session: new HostSnapshot(false, 1), projects: projects);

    private JsonNode Send(byte[] request)
    {
        var reply = Raw(request);
        Assert.NotNull(reply);
        Assert.InRange(reply.Body.Length, 1, AgentEventsHandler.ReplyBytes);
        return JsonNode.Parse(reply.Body)!;
    }

    private JsonNode Read(string cursor) => Send(Request($",\"cursor\":\"{cursor}\""));

    private static string Status(JsonNode reply) => reply["status"]!.GetValue<string>();
    private static string Next(JsonNode reply) => reply["data"]!["cursor"]!.GetValue<string>();
    private static bool Flag(JsonNode reply, string name) => reply["data"]![name]!.GetValue<bool>();

    private static string[] Texts(JsonNode reply) =>
        reply["data"]!["events"]!.AsArray().Select(item => item!["text"]!.GetValue<string>()).ToArray();

    private void Allow()
    {
        projects.Describe(true, "ShieldBreaker");
        dev.SetAllowed("agent.read", true);
    }

    private AgentSession Start()
    {
        Assert.Equal(AgentStart.Started, hub.Start(FakeAgent.Definition, project, null, out var session));
        session!.Ready("thread");
        return session;
    }

    /// <summary>Reads until nothing is waiting.</summary>
    private (List<string> Texts, string Cursor, int Parts) Drain(string cursor)
    {
        var texts = new List<string>();
        for (int parts = 1; ; parts++)
        {
            Assert.InRange(parts, 1, 500);
            var reply = Read(cursor);
            texts.AddRange(Texts(reply));
            Assert.True(!Flag(reply, "more") || Next(reply) != cursor, "The position must move.");
            cursor = Next(reply);
            if (!Flag(reply, "more")) return (texts, cursor, parts);
        }
    }

    [Fact]
    public void FixturesMatchASessionAndReadingNeedsItsGrant()
    {
        var session = Start();
        session.Prompt("Fix the failing test.");
        session.Event(AgentEventKind.Message, "The parser drops the last line.\nI changed one condition.");
        Assert.Equal("blocked", Status(Send(Fixture("agent_events"))));
        dev.SetAllowed("agent.read", true);
        Assert.Equal("no_project", Status(Send(Fixture("agent_events"))));
        projects.Describe(true, "ShieldBreaker");
        var reply = Send(Fixture("agent_events"));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Fixture("agent_events_ack")), reply), reply.ToJsonString());
        Assert.Empty(Texts(Read(Next(reply))));
    }

    [Fact]
    public void OnlyTheFirstReadIsLoggedWithoutAnyText()
    {
        Allow();
        Start().Prompt("Secret words");
        Assert.Equal("Tablet agent_events: reading Codex in ShieldBreaker.",
            Raw(Request(",\"cursor\":\"1:0\""))!.LogMessage);
        Assert.Equal("", Raw(Request(",\"cursor\":\"1:1\""))!.LogMessage);
    }

    [Fact]
    public void ASessionOfAnotherProjectOrARemovedOneIsGone()
    {
        Allow();
        var session = Start();
        Assert.Equal("gone", Status(Read("0:0")));
        Assert.Equal("gone", Status(Read("2:0")));
        projects.Describe(true, "Other");
        Assert.Equal("gone", Status(Read("1:0")));
        projects.Describe(true, "ShieldBreaker");
        session.Exited(null);
        Assert.Equal("ok", Status(Read("1:0")));
        Start();
        Assert.Equal("ok", Status(Read("1:0")));
        Assert.Equal(AgentClose.Closed, hub.Close(1, "ShieldBreaker"));
        Assert.Equal("gone", Status(Read("1:0")));
    }

    [Fact]
    public void PartsDeliverEveryEventOnce()
    {
        Allow();
        var session = Start();
        var expected = Enumerable.Range(0, 300).Select(number => $"{number}-" + new string('x', number % 90)).ToList();
        expected.ForEach(text => session.Event(AgentEventKind.Activity, text));
        var (texts, cursor, parts) = Drain("1:0");
        Assert.Equal(expected, texts);
        Assert.Equal("1:300", cursor);
        Assert.InRange(parts, 2, 20);
    }

    [Theory]
    [InlineData("a")]
    [InlineData("\"\\")]
    [InlineData("漢")]
    [InlineData("😀")]
    [InlineData("\u00a0\ue000")]
    public void TheLargestEventsAlwaysFit(string unit)
    {
        Allow();
        var session = Start();
        string text = "x" + string.Concat(Enumerable.Repeat(unit, 9000 / unit.Length)) + "y";
        session.Event(AgentEventKind.Message, text);
        session.Event(AgentEventKind.Message, "end");
        var (texts, _, _) = Drain("1:0");
        Assert.Equal(text + "end", string.Concat(texts));
    }

    [Fact]
    public void AReaderThatFellBehindContinuesAtTheOldestEvent()
    {
        Allow();
        var session = Start();
        for (int number = 0; number < AgentSession.MaxEvents + 5; number++)
            session.Event(AgentEventKind.Activity, $"{number}");
        var reply = Read("1:0");
        Assert.True(Flag(reply, "skipped"));
        Assert.Equal("5", Texts(reply)[0]);
        Assert.False(Flag(Read(Next(reply)), "skipped"));
    }

    [Theory]
    [InlineData("")]
    [InlineData(",\"cursor\":1")]
    [InlineData(",\"cursor\":\"1\"")]
    [InlineData(",\"cursor\":\"1:-1\"")]
    [InlineData(",\"cursor\":\"01:1\"")]
    [InlineData(",\"cursor\":\"1:1\\n\"")]
    [InlineData(",\"cursor\":\"1:9999999999999999999\"")]
    [InlineData(",\"cursor\":\"1:0\",\"agent\":\"Codex\"")]
    public void MalformedRequestsCloseTheConnection(string extra)
    {
        Allow();
        Assert.Null(Raw(Request(extra)));
    }
}
