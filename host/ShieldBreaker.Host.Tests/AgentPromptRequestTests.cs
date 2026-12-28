using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ShieldBreaker.Host.Tests;

/// <summary>Sends prompts to a fake agent through the paired protocol.</summary>
public sealed class AgentPromptRequestTests : IDisposable
{
    /// <summary>A program that ends as soon as it starts.</summary>
    private sealed class BrokenAgent : IAgentAdapter
    {
        public AgentKind Kind => AgentKind.Codex;

        public IAgentConnection Open(AgentDefinition agent, string folder, string? savedId, IAgentSink sink)
        {
            var connection = new FakeAgent.Connection(sink, folder, savedId);
            sink.Exited(null);
            return connection;
        }
    }

    private static readonly AgentDefinition Claude =
        new("Claude", AgentKind.ClaudeCode, @"C:\Tools\claude.exe", AgentAccess.Read);

    private readonly FakeAgent fake = new();
    private readonly FakeAgent other = new(AgentKind.ClaudeCode);
    private readonly ProjectSelection projects = new(
        new WorkspaceRegistry([new("ShieldBreaker", @"C:\Work\Shield"), new("Other", @"C:\Work\Other")]), _ => true);
    private readonly AgentHub hub;
    private readonly DevRequests dev;
    private readonly ProbeProtocol protocol;

    public AgentPromptRequestTests()
    {
        hub = new([FakeAgent.Definition, Claude], [fake, other], _ => { }, _ => true);
        dev = new(new AgentPromptHandler(hub));
        protocol = new(dev: dev);
    }

    public void Dispose() => hub.Dispose();

    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, name + ".json"));

    private ProbeProtocol.Reply? Raw(byte[] request) => protocol.Respond(request, authenticated: true,
        session: new HostSnapshot(false, 1), projects: projects);

    private JsonNode Send(byte[] request) => JsonNode.Parse(Raw(request)!.Body)!;

    private static byte[] Request(string fields) => Encoding.UTF8.GetBytes(
        $"{{\"version\":1,\"type\":\"agent_prompt\",\"requestId\":\"5e1c2b7a-9d34-4a86-b1f0-3c8e6a2d4f17\",{fields}}}");

    private static string Json(string value) => JsonSerializer.Serialize(value, ProbeProtocol.DisplayReplyOptions);

    private string Status(long session, string text = "Hello", string agent = "Codex") =>
        Send(Request($"\"agent\":{Json(agent)},\"session\":\"{session}\",\"text\":{Json(text)}"))["status"]!
            .GetValue<string>();

    private void Allow(string project = "ShieldBreaker")
    {
        projects.Describe(true, project);
        dev.SetAllowed("agent.prompt", true);
    }

    [Fact]
    public void FixturesStartASessionAfterTheGrantAndKeepTheTextOffTheConsole()
    {
        var blocked = Raw(Fixture("agent_prompt"))!;
        Assert.Equal("blocked", JsonNode.Parse(blocked.Body)!["status"]!.GetValue<string>());
        Assert.Empty(fake.Opened);
        dev.SetAllowed("agent.prompt", true);
        Assert.Equal("no_project", Send(Fixture("agent_prompt"))["status"]!.GetValue<string>());

        projects.Describe(true, "ShieldBreaker");
        var reply = Raw(Fixture("agent_prompt"))!;
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Fixture("agent_prompt_ack")), JsonNode.Parse(reply.Body)));
        Assert.Equal("Tablet agent_prompt: Codex in ShieldBreaker.", reply.LogMessage);
        var connection = Assert.Single(fake.Opened);
        Assert.Equal((@"C:\Work\Shield", null), (connection.Folder, connection.SavedId));
        Assert.Equal(["prompt Fix the failing test."], connection.Calls);
        Assert.Equal(new(AgentEventKind.Prompt, "Fix the failing test."), Assert.Single(hub.Sessions()[0].Read(0, 10).Events));
    }

    [Fact]
    public void AnExistingSessionTakesOnePromptAtATime()
    {
        Allow();
        Assert.Equal("accepted", Status(0));
        Assert.Equal("busy", Status(0));
        Assert.Equal("busy", Status(1));
        var session = hub.Sessions()[0];
        session.TurnEnded(AgentTurn.Completed);
        Assert.Equal("accepted", Status(1, "Line one\nLine two"));
        Assert.Equal("prompt Line one\nLine two", fake.Opened[0].Calls[^1]);
        Assert.Single(fake.Opened);

        session.TurnEnded(AgentTurn.Completed);
        Assert.Equal("gone", Status(1, agent: "Claude"));
        Assert.Equal("gone", Status(2));
        projects.Describe(true, "Other");
        Assert.Equal("gone", Status(1));
        projects.Describe(true, "ShieldBreaker");
        session.Exited(null);
        Assert.Equal("gone", Status(1));
    }

    [Fact]
    public void ANewSessionReplacesAStoppedOne()
    {
        Allow();
        Assert.Equal("accepted", Status(0));
        hub.Sessions()[0].TurnEnded(AgentTurn.Completed);
        var reply = Send(Request("\"agent\":\"Codex\",\"session\":\"0\",\"text\":\"Again\""));
        Assert.Equal(2, reply["data"]!["session"]!.GetValue<long>());
        Assert.Equal("dispose", fake.Opened[0].Calls[^1]);
        Assert.Equal("gone", Status(1));
    }

    [Fact]
    public void ProblemsOfTheAgentHaveTheirOwnStatus()
    {
        Allow();
        Assert.Equal("not_found", Status(0, agent: "Gemini"));
        fake.Failure = new IOException();
        Assert.Equal("failed", Status(0));
        fake.Failure = null;
        for (int number = 0; number < AgentHub.MaxRunning; number++)
        {
            Assert.Equal(AgentStart.Started, hub.Start(FakeAgent.Definition, new($"P{number}", @"C:\P"), null, out _));
        }
        Assert.Equal("limit", Status(0));

        using var broken = new AgentHub([FakeAgent.Definition], [new BrokenAgent()], _ => { }, _ => true);
        var requests = new DevRequests(new AgentPromptHandler(broken));
        requests.SetAllowed("agent.prompt", true);
        var reply = new ProbeProtocol(dev: requests).Respond(Fixture("agent_prompt"), authenticated: true,
            session: new HostSnapshot(false, 1), projects: projects)!;
        Assert.Equal("failed", JsonNode.Parse(reply.Body)!["status"]!.GetValue<string>());
        Assert.Equal("", reply.LogMessage);
    }

    [Fact]
    public void TheLongestTextIsAccepted()
    {
        Allow();
        Assert.Equal("accepted", Status(0, new string('a', AgentPromptHandler.MaxTextChars - 2) + "😀"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("\"agent\":\"Codex\",\"session\":\"0\"")]
    [InlineData("\"agent\":\"Codex\",\"session\":\"0\",\"text\":\"\"")]
    [InlineData("\"agent\":\"Codex\",\"session\":\"0\",\"text\":\" \\n \"")]
    [InlineData("\"agent\":\"Codex\",\"session\":\"0\",\"text\":\"a\\tb\"")]
    [InlineData("\"agent\":\"Codex\",\"session\":\"0\",\"text\":\"a\\r\\nb\"")]
    [InlineData("\"agent\":\"Codex\",\"session\":\"0\",\"text\":\"a\\u001bb\"")]
    [InlineData("\"agent\":\"Codex\",\"session\":\"0\",\"text\":\"a\\u0085b\"")]
    [InlineData("\"agent\":\"Codex\",\"session\":\"0\",\"text\":\"a\\ud800b\"")]
    [InlineData("\"agent\":\"Codex\",\"session\":\"0\",\"text\":1")]
    [InlineData("\"agent\":\"Codex\",\"session\":0,\"text\":\"a\"")]
    [InlineData("\"agent\":\"Codex\",\"session\":\"01\",\"text\":\"a\"")]
    [InlineData("\"agent\":\"Codex\",\"session\":\"-1\",\"text\":\"a\"")]
    [InlineData("\"agent\":\"a/b\",\"session\":\"0\",\"text\":\"a\"")]
    [InlineData("\"agent\":\"Codex\",\"session\":\"0\",\"text\":\"a\",\"folder\":\"x\"")]
    public void MalformedRequestsCloseTheConnection(string fields)
    {
        Allow();
        Assert.Null(Raw(Request(fields.Length == 0 ? "\"agent\":\"Codex\"" : fields)));
        Assert.Empty(fake.Opened);
    }

    [Fact]
    public void ALongerTextThanAllowedClosesTheConnection()
    {
        Allow();
        Assert.Null(Raw(Request($"\"agent\":\"Codex\",\"session\":\"0\",\"text\":\"{new string('a', 501)}\"")));
        Assert.Null(Raw(Request($"\"agent\":\"Codex\",\"session\":\"0\",\"text\":\"{new string('漢', 400)}\"")));
    }
}
