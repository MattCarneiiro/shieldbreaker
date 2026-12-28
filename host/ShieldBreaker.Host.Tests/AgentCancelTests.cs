using System.Text;
using System.Text.Json.Nodes;
using ShieldBreaker.Host.Commands;

namespace ShieldBreaker.Host.Tests;

/// <summary>Stops turns of a fake agent from the tablet and the console.</summary>
public sealed class AgentCancelTests : IDisposable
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

        internal List<Timer> Timers { get; } = [];
        internal long Seconds;
        public override long TimestampFrequency => 1;
        public override long GetTimestamp() => Seconds;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Assert.Equal(Timeout.InfiniteTimeSpan, period);
            var timer = new Timer(callback, state, dueTime);
            Timers.Add(timer);
            return timer;
        }
    }

    private readonly Clock clock = new();
    private readonly FakeAgent fake = new();
    private readonly List<string> log = [];
    private readonly Workspace project = new("ShieldBreaker", @"C:\Work\Shield");
    private readonly Workspace second = new("Other", @"C:\Work\Other");
    private readonly ProjectSelection projects;
    private readonly AgentHub hub;
    private readonly DevRequests dev;
    private readonly ProbeProtocol protocol;

    public AgentCancelTests()
    {
        projects = new(new WorkspaceRegistry([project, second]), _ => true);
        hub = new([FakeAgent.Definition], [fake], log.Add, _ => true, clock);
        dev = new(new AgentCancelHandler(hub));
        protocol = new(dev: dev);
    }

    public void Dispose() => hub.Dispose();

    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, name + ".json"));

    private static byte[] Request(string extra) => Encoding.UTF8.GetBytes(
        $"{{\"version\":1,\"type\":\"agent_cancel\",\"requestId\":\"c3f8a1d6-5b29-4c74-a0e3-9d6b2f4c8e17\"{extra}}}");

    private ProbeProtocol.Reply? Raw(byte[] request) => protocol.Respond(request, authenticated: true,
        session: new HostSnapshot(false, 1), projects: projects);

    private string Status(byte[] request) => JsonNode.Parse(Raw(request)!.Body)!["status"]!.GetValue<string>();

    private void Allow()
    {
        projects.Describe(true, "ShieldBreaker");
        dev.SetAllowed("agent.cancel", true);
    }

    private AgentSession Working(Workspace? workspace = null)
    {
        Assert.Equal(AgentStart.Started, hub.Start(FakeAgent.Definition, workspace ?? project, null, out var session));
        session!.Ready("thread");
        Assert.Equal(AgentPrompt.Accepted, session.Prompt("Secret words"));
        return session;
    }

    private static int Interrupts(FakeAgent.Connection connection) => connection.Calls.Count(call => call == "interrupt");

    [Fact]
    public void FixturesStopATurnOnceAfterTheGrant()
    {
        var session = Working();
        Assert.Equal("blocked", Status(Fixture("agent_cancel")));
        dev.SetAllowed("agent.cancel", true);
        Assert.Equal("no_project", Status(Fixture("agent_cancel")));
        Assert.False(session.Stopping);
        projects.Describe(true, "ShieldBreaker");

        var reply = Raw(Fixture("agent_cancel"))!;
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Fixture("agent_cancel_ack")), JsonNode.Parse(reply.Body)));
        Assert.Equal("Tablet agent_cancel: Codex in ShieldBreaker.", reply.LogMessage);
        var again = Raw(Fixture("agent_cancel"))!;
        Assert.Equal("requested", JsonNode.Parse(again.Body)!["status"]!.GetValue<string>());
        Assert.Equal("", again.LogMessage);
        Assert.Equal(1, Interrupts(fake.Opened[0]));
        Assert.Equal(AgentSession.StopLimit, Assert.Single(clock.Timers).Due);
    }

    [Fact]
    public void ATurnThatStopsInTimeKeepsItsSession()
    {
        Allow();
        var session = Working();
        Assert.Equal("requested", Status(Fixture("agent_cancel")));
        session.TurnEnded(AgentTurn.Interrupted);
        Assert.True(clock.Timers[0].Disposed);
        Assert.False(session.Stopping);
        Assert.Equal("idle", Status(Fixture("agent_cancel")));
        clock.Timers[0].Fire();
        Assert.Equal((AgentState.Idle, AgentTurn.Interrupted), (session.Snapshot.State, session.Snapshot.LastTurn));

        // The limit of an earlier turn doesn't end the next one, and that one gets its own.
        session.Prompt("Again");
        clock.Timers[0].Fire();
        Assert.Equal(AgentState.Working, session.Snapshot.State);
        Assert.Equal("requested", Status(Fixture("agent_cancel")));
        Assert.Equal((2, 2), (Interrupts(fake.Opened[0]), clock.Timers.Count));
        Assert.DoesNotContain("dispose", fake.Opened[0].Calls);
    }

    [Fact]
    public void AnAgentThatIgnoresTheInterruptLosesItsSession()
    {
        Allow();
        var session = Working();
        Assert.Equal("requested", Status(Fixture("agent_cancel")));
        clock.Seconds = 10;
        clock.Timers[0].Fire();
        Assert.Equal((AgentState.Ended, AgentTurn.Interrupted, 10L),
            (session.Snapshot.State, session.Snapshot.LastTurn, session.Snapshot.Seconds));
        Assert.Equal(AgentEventKind.Notice, session.Read(0, 10).Events[^1].Kind);
        Assert.Equal(["Codex in ShieldBreaker: the agent did not stop, so its session ended."], log);
        Assert.Equal("gone", Status(Fixture("agent_cancel")));
        Assert.Equal(AgentPrompt.Ended, session.Prompt("More"));

        // The closed program reports its end later, and closing the hub doesn't close it twice.
        fake.Opened[0].Sink.Exited(null);
        hub.Dispose();
        Assert.Equal(1, fake.Opened[0].Calls.Count(call => call == "dispose"));
        Assert.Equal(AgentTurn.Interrupted, session.Snapshot.LastTurn);
        Assert.Single(log);
    }

    [Fact]
    public void ASessionOfAnotherProjectIsGone()
    {
        Allow();
        Working(second);
        Assert.Equal("gone", Status(Fixture("agent_cancel")));
        Assert.Empty(clock.Timers);
    }

    [Fact]
    public void TheConsoleStopsEveryWorkingAgent()
    {
        var console = new CommandDispatcher(new AgentCommands(hub));
        Assert.Equal("No agent is working.", console.Dispatch("agent.stop").Message);
        var first = Working();
        Assert.Equal("Stopping 1 agent session.", console.Dispatch("agent.stop").Message);
        Working(second);
        Assert.Equal("Stopping 2 agent sessions.", console.Dispatch("agent.stop").Message);
        Assert.All(fake.Opened, connection => Assert.Equal(1, Interrupts(connection)));
        first.TurnEnded(AgentTurn.Interrupted);
        Assert.Equal("Stopping 1 agent session.", console.Dispatch("agent.stop").Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData(",\"session\":1")]
    [InlineData(",\"session\":\"0\"")]
    [InlineData(",\"session\":\"01\"")]
    [InlineData(",\"session\":\"1:0\"")]
    [InlineData(",\"session\":\"1\",\"force\":\"yes\"")]
    public void MalformedRequestsCloseTheConnection(string extra)
    {
        Allow();
        Assert.Null(Raw(Request(extra)));
    }
}
