using System.Text.Json;

namespace ShieldBreaker.Host;

internal enum AgentPrompt { Accepted, Busy, Ended }

/// <summary>Seconds belong to the current turn, or to the latest one while the agent is idle.</summary>
internal sealed record AgentSnapshot(long Id, string Agent, string Workspace, AgentState State, AgentTurn? LastTurn,
    long Seconds);

/// <summary>
/// Events that follow a position. Next is the position of the following part. Skipped means that older events are
/// missing before this part, and More that newer ones are already waiting.
/// </summary>
internal sealed record AgentEventPart(long Next, IReadOnlyList<AgentEvent> Events, bool Skipped, bool More);

/// <summary>
/// One conversation between the tablet and an agent. It keeps the state and the latest events in memory only. No
/// lock is held while it calls the connection or reports a notice.
/// </summary>
internal sealed partial class AgentSession(long id, AgentDefinition agent, string workspace, Action<string> log,
    TimeProvider? clock = null, Func<long>? use = null, string? requestedId = null,
    Action<AgentNoticeKind>? notify = null, AgentApprovalDesk? approvals = null) : IAgentSink, IDisposable
{
    internal const int TitleChars = 60;
    internal const int MaxEvents = 400;
    internal const int MaxEventChars = 2000;
    // The longest text of one event as JSON. It leaves room in the reply frame for the rest of an agent_events reply.
    internal const int MaxEventBytes = 6 * 1024;

    // An interrupted turn that still runs after this time ends together with its session.
    internal static readonly TimeSpan StopLimit = TimeSpan.FromSeconds(10);

    private readonly TimeProvider time = clock ?? TimeProvider.System;
    private readonly AgentApprovalDesk desk = approvals ?? new();
    private readonly Lock gate = new();
    private readonly Queue<AgentEvent> events = new();
    private IAgentConnection? connection;
    private AgentState state = AgentState.Starting;
    private AgentTurn? lastTurn;
    private long totalEvents;
    private long turnStarted;
    private long turnSeconds;
    private long turns;
    // Runs from the interrupt of a turn until that turn ends.
    private ITimer? stopTimer;
    private string? title;
    private long used = use?.Invoke() ?? 0;

    internal long Id => id;
    internal AgentDefinition Agent => agent;
    internal string Workspace => workspace;

    /// <summary>The agent's own ID of this conversation, once it is known.</summary>
    internal string? SavedId { get; private set; }

    /// <summary>True when this session was asked to continue the conversation, or has its ID now.</summary>
    internal bool Continues(string savedId)
    {
        lock (gate) return savedId == requestedId || savedId == SavedId;
    }

    /// <summary>The start of the first prompt, for the tablet's list. Null before it. Never printed.</summary>
    internal string? Title
    {
        get { lock (gate) return title; }
    }

    /// <summary>Higher for a session that was created or received a prompt later.</summary>
    internal long Used
    {
        get { lock (gate) return used; }
    }

    /// <summary>The files that the agent changed in this session.</summary>
    internal AgentChanges Changes { get; } = new();

    internal AgentSnapshot Snapshot
    {
        get
        {
            lock (gate)
                return new(id, agent.Name, workspace, state, lastTurn, InTurn ? Elapsed() : turnSeconds);
        }
    }

    private bool InTurn => state is AgentState.Working or AgentState.Waiting;

    private long Elapsed() => (long)time.GetElapsedTime(turnStarted).TotalSeconds;

    /// <summary>Called once by the hub, before any prompt.</summary>
    internal void Connect(IAgentConnection opened)
    {
        lock (gate) connection = opened;
    }

    internal AgentPrompt Prompt(string text)
    {
        IAgentConnection target;
        lock (gate)
        {
            if (state == AgentState.Ended || connection is null) return AgentPrompt.Ended;
            if (InTurn) return AgentPrompt.Busy;
            state = AgentState.Working;
            turns++;
            turnStarted = time.GetTimestamp();
            title ??= FirstLine(text);
            used = use?.Invoke() ?? 0;
            Add(AgentEventKind.Prompt, text);
            target = connection;
        }
        target.Prompt(text);
        return AgentPrompt.Accepted;
    }

    /// <summary>True from an interrupt until its turn ends.</summary>
    internal bool Stopping
    {
        get { lock (gate) return stopTimer is not null; }
    }

    /// <summary>
    /// Asks the agent to stop its turn. Returns false when no turn is running. A repeated call doesn't interrupt again
    /// or restart the limit.
    /// </summary>
    internal bool Interrupt()
    {
        IAgentConnection target;
        List<Request> declined;
        lock (gate)
        {
            if (!InTurn || connection is null) return false;
            if (stopTimer is not null) return true;
            target = connection;
            stopTimer = time.CreateTimer(Abandon, turns, StopLimit, Timeout.InfiniteTimeSpan);
            declined = Withdraw("The turn is stopping.");
        }
        // The agent learns about the stop before the answers, so it doesn't go on with another step.
        target.Interrupt();
        Decline(target, declined);
        return true;
    }

    /// <summary>Ends the session of an agent that ignored an interrupt.</summary>
    private void Abandon(object? interrupted)
    {
        IAgentConnection? target;
        List<Request> declined;
        lock (gate)
        {
            // The turn can end, or another one start, just before this call.
            if (!InTurn || (long)interrupted! != turns) return;
            declined = Withdraw(null);
            Add(AgentEventKind.Notice, "The agent did not stop in time, so the Host ended its session.");
            EndTurn(AgentTurn.Interrupted);
            state = AgentState.Ended;
            target = connection;
            connection = null;
        }
        Decline(target, declined);
        target?.Dispose();
        log($"{agent.Name} in {workspace}: the agent did not stop, so its session ended.");
    }

    /// <summary>Reads up to maxCount events from a position. A position that never existed starts at the oldest one.</summary>
    internal AgentEventPart Read(long position, int maxCount)
    {
        lock (gate)
        {
            long oldest = totalEvents - events.Count;
            bool known = position >= 0 && position <= totalEvents;
            long start = known ? Math.Max(position, oldest) : oldest;
            var part = events.Skip((int)(start - oldest)).Take(maxCount).ToArray();
            long next = start + part.Length;
            return new(next, part, start > (known ? position : 0), next < totalEvents);
        }
    }

    public void Ready(string savedId)
    {
        lock (gate)
        {
            SavedId = savedId;
            if (state == AgentState.Starting) state = AgentState.Idle;
        }
    }

    public void Event(AgentEventKind kind, string text)
    {
        lock (gate)
            if (state != AgentState.Ended) Add(kind, text);
    }

    public void Changed(AgentChange change)
    {
        lock (gate)
            if (state != AgentState.Ended) Changes.Add(change);
    }

    public void TurnEnded(AgentTurn result, string? error = null)
    {
        List<Request> declined;
        IAgentConnection? target;
        lock (gate)
        {
            if (!InTurn) return;
            declined = Withdraw("The turn ended.");
            target = connection;
            if (error is not null) Add(AgentEventKind.Error, error);
            EndTurn(result);
            state = AgentState.Idle;
        }
        Decline(target, declined);
        log($"{agent.Name} in {workspace}: the turn {Describe(result)}.");
        // The user ends a turn on purpose, so an interrupted one is no news.
        if (result == AgentTurn.Completed) notify?.Invoke(AgentNoticeKind.Completed);
        else if (result == AgentTurn.Failed) notify?.Invoke(AgentNoticeKind.Failed);
    }

    public void Exited(string? error)
    {
        bool failed;
        AgentNoticeKind? notice;
        lock (gate)
        {
            if (state == AgentState.Ended) return;
            // The process is gone, so nothing waits for an answer.
            Withdraw(null);
            failed = state == AgentState.Starting || InTurn;
            // A failed turn was already reported, so the end of its program adds nothing.
            notice = failed ? AgentNoticeKind.Failed
                : lastTurn == AgentTurn.Failed ? null : AgentNoticeKind.Ended;
            if (failed) Add(AgentEventKind.Error, error ?? "The agent ended unexpectedly.");
            if (InTurn) EndTurn(AgentTurn.Failed);
            else if (failed) lastTurn = AgentTurn.Failed;
            state = AgentState.Ended;
        }
        log($"{agent.Name} in {workspace}: the agent {(failed ? "ended unexpectedly" : "ended")}.");
        if (notice is { } kind) notify?.Invoke(kind);
    }

    /// <summary>
    /// Ends a session that is not starting, working or waiting, so that no later prompt reaches its program. The
    /// caller disposes it.
    /// </summary>
    internal bool TryEnd()
    {
        lock (gate)
        {
            if (state == AgentState.Starting || InTurn) return false;
            state = AgentState.Ended;
            return true;
        }
    }

    public void Dispose()
    {
        IAgentConnection? target;
        List<Request> declined;
        lock (gate)
        {
            declined = Withdraw(null);
            if (InTurn) EndTurn(AgentTurn.Interrupted);
            state = AgentState.Ended;
            target = connection;
        }
        Decline(target, declined);
        target?.Dispose();
    }

    internal static string Describe(AgentTurn turn) => turn switch
    {
        AgentTurn.Completed => "completed",
        AgentTurn.Interrupted => "was interrupted",
        AgentTurn.Failed => "failed",
        _ => throw new ArgumentOutOfRangeException(nameof(turn))
    };

    private void EndTurn(AgentTurn result)
    {
        lastTurn = result;
        turnSeconds = Elapsed();
        stopTimer?.Dispose();
        stopTimer = null;
    }

    /// <summary>The first line in at most 60 characters.</summary>
    private static string? FirstLine(string text)
    {
        string line = LogReadHandler.Clean(text.Trim().Split('\n')[0]).Trim();
        if (line.Length <= TitleChars) return line.Length == 0 ? null : line;
        return line[..Whole(line, TitleChars - 1)] + "…";
    }

    /// <summary>
    /// Splits long text, so that one event always fits a tablet frame. Some characters need up to six bytes each, so
    /// the length in characters is not enough.
    /// </summary>
    private void Add(AgentEventKind kind, string text)
    {
        string clean = LogReadHandler.Clean(text).Trim();
        while (clean.Length > 0)
        {
            int length = Whole(clean, Math.Min(MaxEventChars, clean.Length));
            while (JsonSerializer.SerializeToUtf8Bytes(clean[..length], ProbeProtocol.DisplayReplyOptions).Length >
                MaxEventBytes) length = Whole(clean, length / 2);
            events.Enqueue(new(kind, clean[..length]));
            totalEvents++;
            if (events.Count > MaxEvents) events.Dequeue();
            clean = clean[length..];
        }
    }

    /// <summary>A part never ends between the two halves of a character.</summary>
    private static int Whole(string text, int length) =>
        length < text.Length && char.IsHighSurrogate(text[length - 1]) ? length - 1 : length;
}
