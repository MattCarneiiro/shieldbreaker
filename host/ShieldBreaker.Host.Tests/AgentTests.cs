using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ShieldBreaker.Host.Commands;

namespace ShieldBreaker.Host.Tests;

public sealed class AgentTests : IDisposable
{
    private sealed class Clock : TimeProvider
    {
        internal long Seconds;
        public override long TimestampFrequency => 1;
        public override long GetTimestamp() => Seconds;
    }

    private static readonly AgentDefinition Codex = FakeAgent.Definition;
    private static readonly AgentDefinition Claude = new("Claude", AgentKind.ClaudeCode, @"C:\Tools\claude.exe", AgentAccess.Write);

    private readonly string file = Path.Combine(Path.GetTempPath(), $"shield-agents-{Guid.NewGuid():N}.json");
    private readonly Clock clock = new();
    private readonly FakeAgent fake = new();
    private readonly List<string> log = [];
    private readonly Workspace project = new("ShieldBreaker", @"C:\Work\Shield");
    private readonly Workspace other = new("Other", @"C:\Work\Other");
    private bool installed = true;
    private readonly AgentHub hub;

    public AgentTests() => hub = new([Codex, Claude], [fake], log.Add, _ => installed, clock);

    public void Dispose()
    {
        hub.Dispose();
        File.Delete(file);
    }

    private AgentConfiguration Load(string json)
    {
        File.WriteAllText(file, json);
        return AgentConfiguration.Load(file, path => !path.Contains("missing"));
    }

    private static string Entry(string name = "Codex", string kind = "codex", string program = @"C:\\Tools\\codex.exe",
        string access = "read") =>
        $"{{\"name\":\"{name}\",\"kind\":\"{kind}\",\"program\":\"{program}\",\"access\":\"{access}\"}}";

    private static string Entries(params string[] entries) => $"{{\"version\":1,\"agents\":[{string.Join(",", entries)}]}}";

    [Fact]
    public void ConfigurationKeepsValidAgents()
    {
        Assert.Equal((0, 0), (AgentConfiguration.Load(file, _ => true).Agents.Count, AgentConfiguration.Load(file, _ => true).Warnings.Count));
        var loaded = Load(Entries(Entry(), Entry("Claude", "claude_code", @"C:\\Tools\\claude.exe", "write")));
        Assert.Empty(loaded.Warnings);
        Assert.Equal([Codex, Claude], loaded.Agents);
    }

    [Fact]
    public void ConfigurationSkipsInvalidAgents()
    {
        string[] bad = [Entry("a/b"), Entry("codex"), Entry("Kind", "gemini"), Entry("Access", access: "full"),
            Entry("Relative", program: "codex.exe"), Entry("Batch", program: @"C:\\Tools\\codex.cmd"),
            Entry("Network", program: @"\\\\server\\codex.exe"), Entry("Gone", program: @"C:\\missing.exe"), "1",
            Entry("Extra").Replace("}", ",\"args\":\"x\"}")];
        foreach (string entry in bad)
        {
            var loaded = Load(Entries(Entry(), entry));
            Assert.Equal([Codex], loaded.Agents);
            Assert.Single(loaded.Warnings);
            Assert.DoesNotContain(@"C:\", loaded.Warnings[0]);
        }
        var many = Load(Entries([.. Enumerable.Range(1, 5).Select(number => Entry($"Agent {number}"))]));
        Assert.Equal((4, 1), (many.Agents.Count, many.Warnings.Count));
        foreach (string json in new[] { "", "[]", "{\"version\":2,\"agents\":[]}", "{\"version\":1}", new string(' ', 17 * 1024) })
        {
            var loaded = Load(json);
            Assert.Empty(loaded.Agents);
            Assert.Single(loaded.Warnings);
        }
    }

    private AgentSession Start(Workspace? workspace = null, string? savedId = null)
    {
        Assert.Equal(AgentStart.Started, hub.Start(Codex, workspace ?? project, savedId, out var session));
        return session!;
    }

    [Fact]
    public void ASessionFollowsItsTurns()
    {
        var session = Start(savedId: "saved");
        var agent = Assert.Single(fake.Opened);
        Assert.Equal((project.Path, "saved"), (agent.Folder, agent.SavedId));
        Assert.Equal(new AgentSnapshot(1, "Codex", "ShieldBreaker", AgentState.Starting, null, 0), session.Snapshot);
        Assert.False(session.Interrupt());

        session.Ready("thread");
        Assert.Equal((AgentState.Idle, "thread"), (session.Snapshot.State, session.SavedId));
        Assert.Equal(AgentPrompt.Accepted, session.Prompt("Fix it"));
        clock.Seconds = 5;
        Assert.Equal((AgentState.Working, 5L), (session.Snapshot.State, session.Snapshot.Seconds));
        Assert.Equal(AgentPrompt.Busy, session.Prompt("More"));
        Assert.True(session.Interrupt());
        session.Event(AgentEventKind.Message, "On it");
        session.TurnEnded(AgentTurn.Failed, "No network");
        session.TurnEnded(AgentTurn.Completed);
        clock.Seconds = 60;
        Assert.Equal((AgentState.Idle, AgentTurn.Failed, 5L),
            (session.Snapshot.State, session.Snapshot.LastTurn, session.Snapshot.Seconds));
        Assert.Equal(["prompt Fix it", "interrupt"], agent.Calls);
        Assert.Equal([new(AgentEventKind.Prompt, "Fix it"), new(AgentEventKind.Message, "On it"),
            new(AgentEventKind.Error, "No network")], session.Read(0, 10).Events);
        Assert.Equal(["Codex in ShieldBreaker: the turn failed."], log);
    }

    [Fact]
    public void APromptBeforeTheAgentIsReadyStartsTheTurn()
    {
        var session = Start();
        Assert.Equal(AgentPrompt.Accepted, session.Prompt("Hello"));
        session.Ready("thread");
        Assert.Equal(AgentState.Working, session.Snapshot.State);
    }

    [Fact]
    public void AnUnexpectedEndFailsTheTurnAndANormalEndDoesNot()
    {
        var session = Start();
        session.Ready("thread");
        session.Prompt("Hello");
        session.Exited(null);
        session.Event(AgentEventKind.Message, "late");
        Assert.Equal((AgentState.Ended, AgentTurn.Failed), (session.Snapshot.State, session.Snapshot.LastTurn));
        Assert.Equal(AgentEventKind.Error, session.Read(0, 10).Events[^1].Kind);
        Assert.Equal(AgentPrompt.Ended, session.Prompt("Again"));

        var quiet = Start(other);
        quiet.Ready("thread");
        quiet.Exited(null);
        Assert.Equal((AgentState.Ended, null), (quiet.Snapshot.State, quiet.Snapshot.LastTurn));
        Assert.Empty(quiet.Read(0, 10).Events);

        var broken = Start();
        broken.Exited("Sign in first.");
        Assert.Equal(new(AgentEventKind.Error, "Sign in first."), Assert.Single(broken.Read(0, 10).Events));
    }

    [Fact]
    public void ApprovalsAreDeclinedWhileNobodyCanAnswer()
    {
        var session = Start();
        session.Prompt("Hello");
        session.RequestApproval(new("7", "Run git push", "git push"));
        Assert.Equal("answer 7 decline", fake.Opened[0].Calls[^1]);
        Assert.Equal(new(AgentEventKind.Notice, "Declined: Run git push"), session.Read(0, 10).Events[^1]);
        Assert.Equal(AgentState.Working, session.Snapshot.State);
    }

    [Fact]
    public void EventsAreCleanedSplitAndLimited()
    {
        var session = Start();
        session.Event(AgentEventKind.Message, " \u001b[1mone\r\n\ttwo\u0007 ");
        session.Event(AgentEventKind.Message, " \r\n ");
        Assert.Equal("[1mone\n\ttwo", Assert.Single(session.Read(0, 10).Events).Text);
        session.Event(AgentEventKind.Message, "x" + new string('a', 1998) + string.Concat(Enumerable.Repeat("😀", 501)));
        var part = session.Read(1, 10);
        Assert.Equal([1999, 1002], part.Events.Select(item => item.Text.Length));
        Assert.Equal((3L, false, false), (part.Next, part.Skipped, part.More));

        for (int number = 0; number < AgentSession.MaxEvents; number++) session.Event(AgentEventKind.Activity, $"{number}");
        var first = session.Read(1, 2);
        Assert.Equal(["0", "1"], first.Events.Select(item => item.Text));
        Assert.Equal((5L, true, true), (first.Next, first.Skipped, first.More));
        Assert.Equal((403L, false), (session.Read(403, 5).Next, session.Read(403, 5).More));
        Assert.Equal((4L, true), (session.Read(9999, 1).Next, session.Read(9999, 1).Skipped));
    }

    [Fact]
    public void TheHubKeepsOneSessionPerAgentAndProject()
    {
        var first = Start();
        Assert.Equal(AgentStart.Busy, hub.Start(Codex, project, null, out _));
        var second = Start(other);
        first.Ready("thread");
        first.Prompt("Hello");
        Assert.Equal(AgentStart.Busy, hub.Start(Codex, project, null, out _));
        first.TurnEnded(AgentTurn.Completed);
        fake.Failure = new IOException();
        Assert.Equal(AgentStart.Failed, hub.Start(Codex, project, null, out _));
        Assert.Equal(AgentState.Idle, first.Snapshot.State);
        fake.Failure = null;
        var third = Start();
        Assert.Equal("dispose", fake.Opened[0].Calls[^1]);
        Assert.Equal([second, third], hub.Sessions());
        Assert.Equal([third], hub.Sessions("ShieldBreaker"));
        Assert.Equal((null, third), (hub.Find(third.Id, "Other"), hub.Find(third.Id, "ShieldBreaker")));

        Assert.Equal(AgentStart.Failed, hub.Start(Claude, project, null, out _));
        installed = false;
        Assert.Equal(AgentStart.Failed, hub.Start(Codex, new("New", @"C:\New"), null, out _));
    }

    [Fact]
    public void TheHubLimitsRunningAgentsAndEndsThem()
    {
        for (int number = 0; number < AgentHub.MaxRunning; number++) Start(new($"P{number}", @"C:\P"));
        Assert.Equal(AgentStart.Limit, hub.Start(Codex, project, null, out _));
        fake.Opened[0].Sink.Exited(null);
        Start();
        hub.Dispose();
        Assert.All(fake.Opened, connection => Assert.Contains("dispose", connection.Calls));
        Assert.Equal(AgentStart.Failed, hub.Start(Codex, other, null, out _));
    }

    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, name + ".json"));

    [Fact]
    public void TheTabletSeesNamesAndKindsAfterTheGrant()
    {
        bool available = true;
        var projects = new ProjectSelection(new WorkspaceRegistry([project]), _ => available);
        var dev = new DevRequests(new AgentListHandler(hub));
        var protocol = new ProbeProtocol(dev: dev);
        JsonNode Send() => JsonNode.Parse(protocol.Respond(Fixture("agents_list"), authenticated: true,
            session: new HostSnapshot(false, 1), projects: projects)!.Body)!;

        Assert.Equal("blocked", Send()["status"]!.GetValue<string>());
        Assert.True(dev.SetAllowed("agent.read", true));
        Assert.Equal("no_project", Send()["status"]!.GetValue<string>());
        projects.Describe(true, "ShieldBreaker");
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Fixture("agents_list_ack")), Send()));
        Assert.Null(protocol.Respond(Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(Fixture("agents_list"))
            .Replace("\"version\": 1", "\"version\": 1, \"extra\": 1")), authenticated: true,
            session: new HostSnapshot(false, 1), projects: projects));
    }

    [Fact]
    public void TheLongestListFitsItsFrame()
    {
        var longest = Enumerable.Range(1, 4).Select(number =>
            new AgentDefinition(new string('漢', 31) + number, AgentKind.ClaudeCode, @"C:\a.exe", AgentAccess.Read)).ToArray();
        using var full = new AgentHub(longest, [], _ => { }, _ => true);
        var projects = new ProjectSelection(new WorkspaceRegistry([new(new string('漢', 32), @"C:\Work")]), _ => true);
        projects.Describe(true, new string('漢', 32));
        var dev = new DevRequests(new AgentListHandler(full));
        dev.SetAllowed("agent.read", true);
        Assert.NotNull(new ProbeProtocol(dev: dev).Respond(Fixture("agents_list"), authenticated: true,
            session: new HostSnapshot(false, 1), projects: projects));
    }

    [Fact]
    public void TheConsoleShowsStatesButNoContent()
    {
        var commands = new AgentCommands(hub);
        var session = Start();
        session.Prompt("Secret words");
        session.TurnEnded(AgentTurn.Completed);
        string text = commands.Actions["list"]().Message!;
        Assert.Contains(@"Codex [codex, read]: C:\Tools\codex.exe", text);
        Assert.Contains("Claude [claude_code, write, not available]", text);
        Assert.Contains("Session 1: Codex in ShieldBreaker is idle. The latest turn completed.", text);
        Assert.DoesNotContain("Secret", text + string.Concat(log));
        using var empty = new AgentHub([], [], _ => { });
        Assert.Contains("agents.json", new AgentCommands(empty).Actions["list"]().Message);
    }

    [Fact]
    public async Task AProcessExchangesLinesAndReportsItsEnd()
    {
        // findstr copies its input to its output when the input ends.
        var messages = new ConcurrentQueue<string>();
        var ended = new TaskCompletionSource<int?>();
        var transport = AgentProcess.Start(new(Path.Combine(Environment.SystemDirectory, "findstr.exe"), ["^"], Path.GetTempPath()),
            message => messages.Enqueue(message.GetProperty("text").GetString()!), code => ended.TrySetResult(code));
        transport.Send(new { text = "olá" });
        transport.Send(new { other = 1 });
        transport.Send(new[] { 1 });
        transport.Send(new { text = "two\nlines" });
        transport.Dispose();
        transport.Send(new { text = "late" });
        Assert.Equal(0, await ended.Task.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.Equal(["olá", "two\nlines"], messages);
    }

    [Fact]
    public async Task AProcessThatIgnoresTheEndIsStopped()
    {
        var ended = new TaskCompletionSource<int?>();
        var transport = AgentProcess.Start(new(Path.Combine(Environment.SystemDirectory, "ping.exe"), ["-n", "60", "127.0.0.1"],
            Path.GetTempPath()), _ => { }, code => ended.TrySetResult(code));
        transport.Dispose();
        await ended.Task.WaitAsync(TimeSpan.FromSeconds(20));
    }
}
