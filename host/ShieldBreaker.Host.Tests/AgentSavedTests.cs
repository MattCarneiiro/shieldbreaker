using System.Text;
using System.Text.Json.Nodes;

namespace ShieldBreaker.Host.Tests;

public sealed class AgentSavedTests : IDisposable
{
    /// <summary>A list that the test finishes itself.</summary>
    private sealed class SlowAgent : IAgentAdapter
    {
        internal TaskCompletionSource<IReadOnlyList<SavedAgentSession>> List { get; set; } = new();
        internal int Searches;
        public AgentKind Kind => AgentKind.ClaudeCode;

        public IAgentConnection Open(AgentDefinition agent, string folder, string? savedId, IAgentSink sink) =>
            throw new IOException();

        public Task<IReadOnlyList<SavedAgentSession>> ListSaved(AgentDefinition agent, string folder,
            CancellationToken stop)
        {
            Interlocked.Increment(ref Searches);
            return List.Task;
        }
    }

    private const string First = "0199a2b4-7c1e-7d3a-9f10-2b6c8e4a1d55";
    private static readonly AgentDefinition Claude = new("Claude", AgentKind.ClaudeCode, @"C:\Tools\claude.exe", AgentAccess.Write);

    private readonly FakeAgent fake = new();
    private readonly SlowAgent slow = new();
    private readonly AgentHub hub;
    private readonly ProjectSelection projects;
    private readonly DevRequests dev;
    private readonly ProbeProtocol protocol;
    private readonly List<string> log = [];
    private bool available = true;

    public AgentSavedTests()
    {
        hub = new([FakeAgent.Definition, Claude], [fake, slow], _ => { }, _ => available);
        projects = new(new WorkspaceRegistry([new("ShieldBreaker", @"C:\Work\Shield"), new("Other", @"C:\Work\Other")]),
            _ => true);
        var saved = new AgentSavedSessions(hub);
        dev = new(new AgentSavedHandler(saved), new AgentResumeHandler(saved));
        protocol = new(dev: dev);
        fake.Saved.Add(new(First, "Fix the build", DateTimeOffset.FromUnixTimeSeconds(1798400000)));
        fake.Saved.Add(new("01999f08-2a5b-7c61-8e44-6d0b3f9a7c12", "Add a test for the reply limit",
            DateTimeOffset.FromUnixTimeSeconds(1798313600)));
    }

    public void Dispose() => hub.Dispose();

    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, name + ".json"));

    private static byte[] Message(string name, string field, string value)
    {
        var message = JsonNode.Parse(Fixture(name))!;
        message[field] = value;
        return Encoding.UTF8.GetBytes(message.ToJsonString());
    }

    private ProbeProtocol.Reply? Respond(byte[] message)
    {
        var reply = protocol.Respond(message, authenticated: true, session: new HostSnapshot(false, 1), projects: projects);
        if (reply is { LogMessage.Length: > 0 }) log.Add(reply.LogMessage);
        return reply;
    }

    private JsonNode Send(byte[] message) => JsonNode.Parse(Respond(message)!.Body)!;

    private static string Status(JsonNode reply) => reply["status"]!.GetValue<string>();

    /// <summary>Asks again while the search runs, like the tablet.</summary>
    private async Task<JsonNode> List(byte[]? message = null)
    {
        message ??= Fixture("agent_saved");
        for (int attempt = 0; attempt < 500; attempt++)
        {
            var reply = Send(message);
            if (Status(reply) != "loading") return reply;
            await Task.Delay(10);
        }
        throw new TimeoutException();
    }

    private void Allow()
    {
        Assert.True(dev.SetAllowed("agent.read", true));
        Assert.True(dev.SetAllowed("agent.prompt", true));
        projects.Describe(true, "ShieldBreaker");
    }

    [Fact]
    public async Task TheContractsMatchAListAndAResume()
    {
        Assert.Equal("blocked", Status(Send(Fixture("agent_saved"))));
        Assert.Equal("blocked", Status(Send(Fixture("agent_resume"))));
        dev.SetAllowed("agent.read", true);
        Assert.Equal("no_project", Status(Send(Fixture("agent_saved"))));
        Assert.Equal("blocked", Status(Send(Fixture("agent_resume"))));
        dev.SetAllowed("agent.prompt", true);
        Assert.Equal("no_project", Status(Send(Fixture("agent_resume"))));
        projects.Describe(true, "ShieldBreaker");

        // Nothing was listed yet.
        log.Clear();
        Assert.Equal("not_found", Status(Send(Fixture("agent_resume"))));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Fixture("agent_saved_ack")), await List()));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Fixture("agent_resume_ack")), Send(Fixture("agent_resume"))));
        var opened = Assert.Single(fake.Opened);
        Assert.Equal((@"C:\Work\Shield", First), (opened.Folder, opened.SavedId));
        Assert.Equal(["Tablet agent_saved: searching Codex sessions in ShieldBreaker.",
            "Tablet agent_resume: continued Codex in ShieldBreaker."], log);
    }

    [Fact]
    public async Task OnlyTheListOfThatProjectAndAgentCanBeContinued()
    {
        Allow();
        await List();
        Assert.Equal("not_found", Status(Send(Message("agent_resume", "saved", "unlisted"))));
        Assert.Equal("not_found", Status(Send(Message("agent_resume", "agent", "Claude"))));
        Assert.Equal("not_found", Status(Send(Message("agent_resume", "agent", "Nobody"))));
        Assert.Equal("not_found", Status(Send(Message("agent_saved", "agent", "Nobody"))));
        projects.Describe(true, "Other");
        Assert.Equal("not_found", Status(Send(Fixture("agent_resume"))));
        Assert.Empty(fake.Opened);
    }

    [Fact]
    public async Task AResumeReportsWhyNothingStarted()
    {
        Allow();
        await List();
        Assert.Equal("resumed", Status(Send(Fixture("agent_resume"))));
        // While it runs, the conversation keeps its session.
        var again = Send(Fixture("agent_resume"));
        Assert.Equal(("resumed", 1L), (Status(again), again["data"]!["session"]!.GetValue<long>()));
        Assert.Single(fake.Opened);
        Assert.Contains("Tablet agent_resume: Codex in ShieldBreaker is already open.", log);
        fake.Opened[0].Sink.Exited(null);
        fake.Failure = new IOException("private");
        Assert.Equal("failed", Status(Send(Fixture("agent_resume"))));
        fake.Failure = null;
        for (int number = 0; number < AgentHub.MaxRunning; number++)
            Assert.Equal(AgentStart.Started, hub.Start(FakeAgent.Definition, new($"P{number}", @"C:\P"), null, out _));
        Assert.Equal("limit", Status(Send(Fixture("agent_resume"))));
        Assert.DoesNotContain("private", string.Concat(log));
    }

    [Fact]
    public async Task ASearchRunsOnceAndAgainAfterItsResult()
    {
        Allow();
        var request = Message("agent_saved", "agent", "Claude");
        Assert.Equal("loading", Status(Send(request)));
        Assert.Equal("loading", Status(Send(request)));
        slow.List.SetResult([new("a", "  Two\r\n\tlines\u0007 ", DateTimeOffset.MinValue), new("a", "Again", default),
            new("bad id", "Skipped", default), new("b", "", default), new("c", new string('x', 78) + "😀yz", default)]);
        var sessions = (await List(request))["data"]!["sessions"]!.AsArray();
        Assert.Equal(["a", "b", "c"], sessions.Select(item => item!["id"]!.GetValue<string>()));
        Assert.Equal(["Two lines", "Untitled", new string('x', 78) + "…"],
            sessions.Select(item => item!["title"]!.GetValue<string>()));
        Assert.Equal(0, sessions[0]!["updated"]!.GetValue<long>());
        Assert.Equal(1, slow.Searches);

        slow.List = new();
        Assert.Equal("loading", Status(Send(request)));
        slow.List.SetException(new IOException("private"));
        Assert.Equal("failed", Status(await List(request)));
        Assert.Equal(2, slow.Searches);
        Assert.DoesNotContain("private", string.Concat(log));
        Assert.Contains("Tablet agent_saved: could not list Claude sessions in ShieldBreaker.", log);

        available = false;
        Assert.Equal("failed", Status(Send(request)));
    }

    [Fact]
    public async Task ASlowSearchFails()
    {
        var saved = new AgentSavedSessions(hub, TimeSpan.FromMilliseconds(50));
        var search = saved.Search(Claude, new("ShieldBreaker", @"C:\Work\Shield"), out bool started)!;
        Assert.True(started);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => search);
    }

    [Fact]
    public async Task TheLongestListFitsItsFrame()
    {
        Allow();
        fake.Saved.Clear();
        for (int number = 0; number < 12; number++)
            fake.Saved.Add(new(number.ToString().PadLeft(64, 'a'), string.Concat(Enumerable.Repeat("😀", 40)),
                DateTimeOffset.MaxValue));
        var reply = await List();
        var sessions = reply["data"]!["sessions"]!.AsArray();
        Assert.InRange(sessions.Count, 1, 9);
        // A session that did not fit was not delivered.
        Assert.Equal("not_found",
            Status(Send(Message("agent_resume", "saved", "9".PadLeft(64, 'a')))));
        Assert.Equal("resumed", Status(Send(Message("agent_resume", "saved", "0".PadLeft(64, 'a')))));
    }

    [Fact]
    public void MalformedRequestsCloseTheConnection()
    {
        Allow();
        Assert.Null(Respond(Message("agent_saved", "agent", "a/b")));
        Assert.Null(Respond(Message("agent_saved", "extra", "1")));
        Assert.Null(Respond(Message("agent_resume", "saved", "../x")));
        Assert.Null(Respond(Message("agent_resume", "saved", new string('a', 65))));
        Assert.Null(Respond(Message("agent_resume", "agent", "")));
    }
}
