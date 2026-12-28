using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ShieldBreaker.Host.Tests;

/// <summary>The requests that wait for the tablet: their queue, their end and the one answer of each.</summary>
public sealed class AgentApprovalTests : IDisposable
{
    /// <summary>A clock whose timers only run when a test fires them.</summary>
    private sealed class Clock : TimeProvider
    {
        internal sealed class Timer(TimerCallback callback, object? state, TimeSpan due) : ITimer
        {
            internal TimeSpan Due => due;
            internal bool Disposed { get; private set; }
            // A real timer can already be on its way when it is disposed, so a test may still fire it.
            internal void Fire() => callback(state);
            public bool Change(TimeSpan dueTime, TimeSpan period) => throw new NotSupportedException();
            public void Dispose() => Disposed = true;
            public ValueTask DisposeAsync() => throw new NotSupportedException();
        }

        internal ConcurrentQueue<Timer> Timers { get; } = new();
        internal long Seconds;
        public override long TimestampFrequency => 1;
        public override long GetTimestamp() => Seconds;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new Timer(callback, state, dueTime);
            Timers.Enqueue(timer);
            return timer;
        }

        internal Timer[] Approvals => [.. Timers.Where(timer => timer.Due == AgentSession.ApprovalLimit)];
    }

    /// <summary>A connection that counts answers from any thread.</summary>
    private sealed class Agent : IAgentAdapter, IAgentConnection
    {
        internal ConcurrentQueue<string> Calls { get; } = new();
        internal Action? OnCall { get; set; }
        public AgentKind Kind => AgentKind.Codex;
        public IAgentConnection Open(AgentDefinition agent, string folder, string? savedId, IAgentSink sink) => this;
        public void Prompt(string text) => Calls.Enqueue("prompt");
        public void Interrupt()
        {
            OnCall?.Invoke();
            Calls.Enqueue("interrupt");
        }

        public void Answer(string approvalId, bool allow)
        {
            OnCall?.Invoke();
            Calls.Enqueue($"answer {approvalId} {(allow ? "allow" : "decline")}");
        }

        public void Dispose() => Calls.Enqueue("dispose");

        internal string[] Answers => [.. Calls.Where(call => call.StartsWith("answer", StringComparison.Ordinal))];
    }

    private readonly Clock clock = new();
    private readonly Agent agent = new();
    private readonly List<string> log = [];
    private readonly Workspace project = new("ShieldBreaker", @"C:\Work\Shield");
    private readonly AgentHub hub;
    private volatile bool granted = true;
    private Action? grantRead;

    public AgentApprovalTests() => hub = new([FakeAgent.Definition], [agent], log.Add, _ => true, clock, () =>
    {
        grantRead?.Invoke();
        return granted;
    });

    public void Dispose()
    {
        grantRead = null;
        agent.OnCall = null;
        hub.Dispose();
    }

    private AgentSession Working(Workspace? workspace = null)
    {
        Assert.Equal(AgentStart.Started, hub.Start(FakeAgent.Definition, workspace ?? project, null, out var session));
        session!.Ready("thread");
        Assert.Equal(AgentPrompt.Accepted, session.Prompt("Hello"));
        return session;
    }

    private static void Ask(AgentSession session, string id, string title = "Run git push", string detail = "git push") =>
        session.RequestApproval(new(id, title, detail));

    private static string[] Notices(AgentSession session) => [.. session.Read(0, 400).Events
        .Where(item => item.Kind == AgentEventKind.Notice).Select(item => item.Text)];

    [Fact]
    public void ARequestWaitsAndGetsTheAnswerThatWasGiven()
    {
        var session = Working();
        Ask(session, "a");
        Ask(session, "a");
        Ask(session, "b", "Run git status", "git status");
        Assert.Equal(AgentState.Waiting, session.Snapshot.State);
        Assert.Empty(agent.Answers);
        Assert.Equal(AgentPrompt.Busy, session.Prompt("More"));
        clock.Seconds = 100;

        var (first, waiting) = session.OldestApproval();
        Assert.Equal((new WaitingApproval(1, "Run git push", "git push", 200), 2), (first!, waiting));
        Assert.True(session.AnswerApproval(1, allow: true));
        Assert.False(session.AnswerApproval(1, allow: true));
        Assert.False(session.AnswerApproval(1, allow: false));
        Assert.Equal(AgentState.Waiting, session.Snapshot.State);
        Assert.Equal(2, session.OldestApproval().Oldest!.Number);
        Assert.True(session.AnswerApproval(2, allow: false));

        Assert.Equal(AgentState.Working, session.Snapshot.State);
        Assert.Equal(((WaitingApproval?)null, 0), session.OldestApproval());
        Assert.Equal(["answer a allow", "answer b decline"], agent.Answers);
        Assert.Equal(["Asked: Run git push", "Asked: Run git status", "Allowed: Run git push",
            "Declined: Run git status"], Notices(session));
        Assert.All(clock.Approvals, timer => Assert.True(timer.Disposed));
    }

    [Fact]
    public void OnlyARequestThatTheTabletReceivedCanBeAllowed()
    {
        var session = Working();
        Ask(session, "a");
        Ask(session, "b");
        Assert.False(session.AnswerApproval(1, allow: true));
        session.OldestApproval();
        Assert.False(session.AnswerApproval(2, allow: true));
        Assert.Empty(agent.Answers);
        // Declining needs no look.
        Assert.True(session.AnswerApproval(2, allow: false));
        Assert.True(session.AnswerApproval(1, allow: true));
        Assert.Equal(["answer b decline", "answer a allow"], agent.Answers);
    }

    [Fact]
    public void NumbersGrowAcrossSessionsAndAreNeverReused()
    {
        var first = Working();
        var second = Working(new("Other", @"C:\Work\Other"));
        Ask(first, "a");
        Assert.Equal(1, first.OldestApproval().Oldest!.Number);
        Ask(second, "a");
        Assert.Equal(2, second.OldestApproval().Oldest!.Number);
        Assert.False(second.AnswerApproval(1, allow: false));
        first.AnswerApproval(1, allow: false);
        Ask(first, "a");
        Assert.Equal(3, first.OldestApproval().Oldest!.Number);
    }

    [Fact]
    public void AFullQueueDeclinesTheNextRequest()
    {
        var session = Working();
        for (int number = 0; number <= AgentSession.MaxApprovals; number++) Ask(session, $"{number}");
        Assert.Equal(AgentSession.MaxApprovals, session.OldestApproval().Waiting);
        Assert.Equal(["answer 8 decline"], agent.Answers);
        Assert.Equal("Declined: Run git push. Too many requests are waiting.", Notices(session)[^1]);
    }

    [Theory]
    [InlineData("", 1, "The request has no detail to show.")]
    [InlineData(" \n\t", 1, "The request has no detail to show.")]
    [InlineData("x", AgentSession.MaxDetailBytes - 1, "It is too large to show whole on the tablet.")]
    [InlineData("x", 2_000_000, "It is too large to show whole on the tablet.")]
    // A quote needs two bytes as JSON, and a hidden character six characters as an escape.
    [InlineData("\"", 8_000, "It is too large to show whole on the tablet.")]
    [InlineData("\u202E", 3_000, "It is too large to show whole on the tablet.")]
    public void ARequestThatCannotBeShownWholeIsDeclined(string character, int count, string reason)
    {
        var session = Working();
        Ask(session, "a", detail: string.Concat(Enumerable.Repeat(character, count)));
        Assert.Equal(AgentState.Working, session.Snapshot.State);
        Assert.Equal(["answer a decline"], agent.Answers);
        Assert.Equal([$"Declined: Run git push. {reason}"], Notices(session));
    }

    [Fact]
    public void TheLongestDetailStaysWhole()
    {
        var session = Working();
        string detail = new('x', AgentSession.MaxDetailBytes - 2);
        Ask(session, "a", detail: detail);
        Assert.Equal(detail, session.OldestApproval().Oldest!.Detail);
    }

    [Fact]
    public void HiddenCharactersAreShownInTheTitleTheDetailAndTheEvent()
    {
        var session = Working();
        Ask(session, "a", "Run a\u202Eb\nc" + new string('d', 300), "a\u200Bb\r\n\u001bc");
        var shown = session.OldestApproval().Oldest!;
        Assert.StartsWith(@"Run a\u202Eb cddd", shown.Title);
        Assert.Equal(AgentApprovalText.MaxTitleChars + 1, shown.Title.Length);
        Assert.Equal("a\\u200Bb\\u000D\n\\u001Bc", shown.Detail);
        Assert.Equal($"Asked: {shown.Title}", Notices(session)[0]);
    }

    [Fact]
    public void WithoutTheGrantARequestIsDeclinedAtOnce()
    {
        granted = false;
        var session = Working();
        Ask(session, "a");
        Assert.Equal(AgentState.Working, session.Snapshot.State);
        Assert.Equal(["answer a decline"], agent.Answers);
        Assert.Equal(["Declined: Run git push"], Notices(session));
        Assert.Empty(clock.Approvals);
    }

    [Theory]
    [InlineData("query")]
    [InlineData("answer")]
    [InlineData("expiry")]
    [InlineData("request")]
    public void ARevokedGrantDeclinesWhatWaits(string noticedBy)
    {
        var session = Working();
        Ask(session, "a");
        session.OldestApproval();
        granted = false;
        switch (noticedBy)
        {
            case "query": Assert.Equal(0, session.OldestApproval().Waiting); break;
            case "answer": Assert.False(session.AnswerApproval(1, allow: true)); break;
            case "expiry": clock.Approvals[0].Fire(); break;
            default: Ask(session, "b"); break;
        }
        Assert.Equal(noticedBy == "request" ? ["answer a decline", "answer b decline"] : ["answer a decline"],
            agent.Answers);
        Assert.Equal(AgentState.Working, session.Snapshot.State);
        Assert.Contains("Declined: Run git push. The grant agent.approve was revoked.", Notices(session));
        granted = true;
        Assert.False(session.AnswerApproval(1, allow: true));
    }

    [Fact]
    public void ARequestWithoutAnAnswerIsDeclinedAfterFiveMinutes()
    {
        var session = Working();
        Ask(session, "a");
        var timer = Assert.Single(clock.Approvals);
        Assert.Equal(TimeSpan.FromMinutes(5), timer.Due);
        clock.Seconds = 300;
        timer.Fire();
        timer.Fire();
        Assert.Equal(["answer a decline"], agent.Answers);
        Assert.Equal((AgentState.Working, 0), (session.Snapshot.State, session.OldestApproval().Waiting));
        Assert.Equal("Declined: Run git push. No answer arrived in 5 minutes.", Notices(session)[^1]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ALateTimerDoesNotExtendTheFiveMinutes(bool answer)
    {
        var session = Working();
        Ask(session, "a");
        session.OldestApproval();
        clock.Seconds = 300;
        if (answer) Assert.False(session.AnswerApproval(1, allow: true));
        else Assert.Null(session.OldestApproval().Oldest);
        Assert.Equal(["answer a decline"], agent.Answers);
    }

    [Theory]
    [InlineData("turn", "Declined: Run git push. The turn ended.", 1)]
    [InlineData("stop", "Declined: Run git push. The turn is stopping.", 1)]
    [InlineData("closed", "No longer asked: Run git push", 0)]
    [InlineData("exited", "Asked: Run git push", 0)]
    [InlineData("dispose", "Asked: Run git push", 1)]
    [InlineData("abandon", "The agent did not stop in time, so the Host ended its session.", 1)]
    public void EveryEndClearsTheQueueAndItsTimers(string end, string notice, int answers)
    {
        var session = Working();
        Ask(session, "a");
        session.OldestApproval();
        switch (end)
        {
            case "turn": session.TurnEnded(AgentTurn.Completed); break;
            case "stop": Assert.True(session.Interrupt()); break;
            case "closed": session.ApprovalClosed("a"); session.ApprovalClosed("a"); break;
            case "exited": session.Exited(null); break;
            case "dispose": session.Dispose(); session.Dispose(); break;
            default:
                // The request arrives while the agent is stopping, so the queue is already empty.
                session.Interrupt();
                clock.Timers.Single(timer => timer.Due == AgentSession.StopLimit).Fire();
                break;
        }
        Assert.Equal(answers, agent.Answers.Length);
        Assert.DoesNotContain("answer a allow", agent.Answers);
        Assert.Equal(notice, Notices(session)[^1]);
        Assert.NotEqual(AgentState.Waiting, session.Snapshot.State);
        Assert.True(clock.Approvals[0].Disposed);
        clock.Approvals[0].Fire();
        Assert.False(session.AnswerApproval(1, allow: true));
        Assert.Equal(answers, agent.Answers.Length);
    }

    [Fact]
    public void StopWorksWhileWaitingAndDeclinesLaterRequests()
    {
        var session = Working();
        Ask(session, "a");
        Assert.True(session.Interrupt());
        Ask(session, "b");
        // The agent hears about the stop first.
        Assert.Equal(["prompt", "interrupt", "answer a decline", "answer b decline"], agent.Calls);
        Assert.Equal("Declined: Run git push. The turn is stopping.", Notices(session)[^1]);
        session.TurnEnded(AgentTurn.Interrupted);
        Ask(session, "c");
        Assert.Equal("Declined: Run git push. No turn is running.", Notices(session)[^1]);
        Assert.Equal(AgentState.Idle, session.Snapshot.State);
    }

    [Fact]
    public void TheGrantIsReadAndTheAgentCalledWithoutALockOfTheSessionOrTheHub()
    {
        var session = Working();
        int checks = 0;
        void Free()
        {
            checks++;
            // Another thread can only read these while no lock is held.
            Assert.True(Task.Run(() => (session.Snapshot, hub.Sessions())).Wait(TimeSpan.FromSeconds(10)));
        }
        grantRead = Free;
        agent.OnCall = Free;
        Ask(session, "a");
        Ask(session, "b");
        Ask(session, "c");
        session.OldestApproval();
        session.AnswerApproval(1, allow: true);
        clock.Approvals[1].Fire();
        session.Interrupt();
        Assert.Equal(3, agent.Answers.Length);
        Assert.True(checks >= 10, $"{checks}");
    }

    /// <summary>DevRequests holds its lock while a handler runs, so agents must be able to ask at the same time.</summary>
    [Fact]
    public async Task RequestsOfTheTabletAndTheAgentDoNotBlockEachOther()
    {
        DevRequests? dev = null;
        var fake = new Agent();
        using var real = new AgentHub([FakeAgent.Definition], [fake], _ => { }, _ => true,
            mayApprove: () => dev?.IsAllowed("agent.approve") == true);
        dev = new DevRequests(new AgentApprovalHandler(real), new AgentAnswerHandler(real),
            new AgentStateHandler(real), new AgentCancelHandler(real));
        dev.SetAllowed("agent.read", true);
        dev.SetAllowed("agent.approve", true);
        var projects = new ProjectSelection(new WorkspaceRegistry([project]), _ => true);
        projects.Describe(true, "ShieldBreaker");
        var protocol = new ProbeProtocol(dev: dev);
        Assert.Equal(AgentStart.Started, real.Start(FakeAgent.Definition, project, null, out var session));
        session!.Prompt("Hello");

        string Send(string type, string extra) => JsonNode.Parse(protocol.Respond(Encoding.UTF8.GetBytes(
            $"{{\"version\":1,\"type\":\"{type}\",\"requestId\":\"6a1f3c82-9d4b-4e07-b5a1-3c8e2f9d7b64\"{extra}}}"),
            authenticated: true, session: new HostSnapshot(false, 1), projects: projects)!.Body)!.ToJsonString();

        var asking = Task.Run(() =>
        {
            for (int number = 0; number < 500; number++) Ask(session, $"{number}");
        });
        var reading = Task.Run(() =>
        {
            for (int number = 1; !asking.IsCompleted; number++)
            {
                Send("agent_approval", ",\"session\":\"1\"");
                Send("agent_answer", $",\"session\":\"1\",\"approval\":\"{number}\",\"decision\":\"decline\"");
                Send("agent_state", ",\"agent\":\"Codex\"");
            }
        });
        await Task.WhenAll(asking, reading).WaitAsync(TimeSpan.FromSeconds(30));
        session.TurnEnded(AgentTurn.Completed);
        Assert.Equal(500, fake.Answers.Length);
        Assert.Equal(500, fake.Answers.Select(answer => answer.Split(' ')[1]).Distinct().Count());
    }

    [Fact]
    public void EachRequestGetsOneAnswerWhenEverythingHappensAtOnce()
    {
        for (int round = 0; round < 60; round++)
        {
            var session = Working(new($"P{round}", @"C:\Work\Shield"));
            agent.Calls.Clear();
            clock.Timers.Clear();
            for (int number = 0; number < AgentSession.MaxApprovals; number++) Ask(session, $"{number}");
            long first = session.OldestApproval().Oldest!.Number;
            var timers = clock.Approvals;
            var closed = new[] { "1", "5" };
            Action[] actions =
            [
                () => { for (long number = first; number < first + 8; number++) session.AnswerApproval(number, allow: false); },
                () => session.AnswerApproval(first, allow: true),
                () => { foreach (var timer in timers) timer.Fire(); },
                () => { foreach (string id in closed) session.ApprovalClosed(id); },
                round % 3 == 0 ? () => session.Interrupt()
                    : round % 3 == 1 ? () => session.TurnEnded(AgentTurn.Completed) : session.Dispose
            ];
            Parallel.ForEach(actions, new ParallelOptions { MaxDegreeOfParallelism = actions.Length }, action => action());

            var ids = agent.Answers.Select(answer => answer.Split(' ')[1]).ToArray();
            Assert.Equal(ids.Length, ids.Distinct().Count());
            // Only the agent's own close may leave a request without an answer.
            Assert.Empty(Enumerable.Range(0, 8).Select(number => $"{number}").Except(ids).Except(closed));
            session.Dispose();
        }
    }

    private static string CodexAsk(int id) =>
        $"{{\"id\":{id},\"method\":\"item/commandExecution/requestApproval\"," +
        "\"params\":{\"threadId\":\"T\",\"command\":\"git push\"}}";

    private (AgentSession Session, FakeTransport Program, AgentHub Hub) Codex()
    {
        var program = new FakeTransport();
        var codex = new AgentHub([FakeAgent.Definition], [new CodexAdapter(program.Start)], _ => { }, _ => true, clock,
            () => granted);
        Assert.Equal(AgentStart.Started, codex.Start(FakeAgent.Definition, project, null, out var session));
        session!.Prompt("Hello");
        program.Receive("""{"id":1,"result":{}}""");
        program.Receive("""{"id":2,"result":{"thread":{"id":"T"}}}""");
        program.Receive("""{"id":3,"result":{"turn":{"id":"U"}}}""");
        program.Take();
        return (session, program, codex);
    }

    private static string Decision(int id, bool allow) =>
        $"{{\"id\":{id},\"result\":{{\"decision\":\"{(allow ? "accept" : "decline")}\"}}}}";

    [Fact]
    public void CodexReceivesExactlyOneDecisionForEachRequest()
    {
        var (session, program, codex) = Codex();
        using var _ = codex;
        program.Receive(CodexAsk(10));
        program.Receive(CodexAsk(11));
        program.Receive(CodexAsk(12));
        program.Receive(CodexAsk(13));
        long first = session.OldestApproval().Oldest!.Number;
        Assert.True(session.AnswerApproval(first, allow: true));
        Assert.False(session.AnswerApproval(first, allow: true));
        program.Receive("""{"method":"serverRequest/resolved","params":{"threadId":"T","requestId":11}}""");
        Assert.False(session.AnswerApproval(first + 1, allow: false));
        clock.Seconds = 300;
        session.CheckApprovals();
        Assert.Equal([Decision(10, true), Decision(12, false), Decision(13, false)], program.Take());

        program.Receive(CodexAsk(14));
        program.Receive("""{"method":"turn/completed","params":{"threadId":"T","turn":{"id":"U","status":"completed"}}}""");
        Assert.Empty(program.Take());
        Assert.Equal(0, session.OldestApproval().Waiting);
    }

    [Fact]
    public void CodexReceivesADeclineAfterTheInterrupt()
    {
        var (session, program, codex) = Codex();
        using var _ = codex;
        program.Receive(CodexAsk(10));
        session.Interrupt();
        var sent = program.Take();
        Assert.Contains("turn/interrupt", sent[0].Replace("\\/", "/"));
        Assert.Equal(Decision(10, false), Assert.Single(sent.Skip(1)));
    }

    [Fact]
    public void ClaudeCodeReceivesExactlyOneResponseForEachRequest()
    {
        var claude = new FakeClaude();
        using var real = new AgentHub([FakeClaude.Definition()], [new ClaudeCodeAdapter(claude.Start)], _ => { },
            _ => true, clock, () => true);
        Assert.Equal(AgentStart.Started, real.Start(FakeClaude.Definition(), project, null, out var session));
        session!.Prompt("Hello");
        claude.Says(FakeClaude.Opened);
        claude.Sent.Clear();
        static string Tool(string id) => $$$$"""{"type":"control_request","request_id":"{{{{id}}}}","request":{"subtype":"can_use_tool","tool_name":"Bash","input":{"command":"git push"}}}""";

        claude.Says(Tool("a"), Tool("b"), Tool("c"));
        var shown = session.OldestApproval().Oldest!;
        Assert.Contains("git push", shown.Detail);
        Assert.True(session.AnswerApproval(shown.Number, allow: true));
        Assert.False(session.AnswerApproval(shown.Number, allow: true));
        claude.Says("""{"type":"control_cancel_request","request_id":"b"}""", FakeClaude.Completed);

        var responses = claude.Sent.Select(message => JsonNode.Parse(message)!["response"]!).ToArray();
        Assert.Equal([("a", "allow"), ("c", "deny")], responses.Select(response =>
            (response["request_id"]!.GetValue<string>(), response["response"]!["behavior"]!.GetValue<string>())));
        // An allow sends nothing beyond the input, so no rule or permission can follow from it.
        Assert.Equal(["behavior", "updatedInput"],
            responses[0]["response"]!.AsObject().Select(field => field.Key));
        Assert.Equal(AgentState.Idle, session.Snapshot.State);
    }
}
