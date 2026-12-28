using System.ComponentModel;

namespace ShieldBreaker.Host;

/// <summary>Open means that the conversation already has a session. Limit means that too many agents run.</summary>
internal enum AgentStart { Started, Open, Limit, Failed }

/// <summary>Busy means that the session is starting, working or waiting, so it stays.</summary>
internal enum AgentClose { Closed, Busy, Gone }

/// <summary>Owns the agent sessions. An agent can have several in one project.</summary>
internal sealed class AgentHub(IReadOnlyList<AgentDefinition> agents, IReadOnlyList<IAgentAdapter> adapters,
    Action<string> log, Func<string, bool>? fileExists = null, TimeProvider? clock = null,
    Func<bool>? mayApprove = null) : IDisposable
{
    internal const int MaxRunning = 4;
    internal const int MaxSessions = 8;

    private readonly Func<string, bool> exists = fileExists ?? File.Exists;
    private readonly Lock gate = new();
    private readonly AgentApprovalDesk approvals = new(mayApprove);
    private readonly List<AgentSession> sessions = [];
    private long started;
    // Counts the creations and prompts of all sessions, so that they can be ordered by their latest use.
    private long uses;
    private bool disposed;

    internal IReadOnlyList<AgentDefinition> Agents => agents;

    /// <summary>What the sessions did lately.</summary>
    internal AgentNotices Notices { get; } = new();

    internal AgentDefinition? FindAgent(string name) => agents.FirstOrDefault(agent => agent.Name == name);

    internal IAgentAdapter? Adapter(AgentDefinition agent) =>
        AgentConfiguration.CheckProgram(agent.Program, exists)
            ? adapters.FirstOrDefault(adapter => adapter.Kind == agent.Kind) : null;

    /// <summary>Sessions of one project, or of all of them, oldest first. Ended sessions stay until one is closed or
    /// the list is full.</summary>
    internal IReadOnlyList<AgentSession> Sessions(string? workspace = null)
    {
        lock (gate) return [.. sessions.Where(session => workspace is null || session.Workspace == workspace)];
    }

    /// <summary>The same sessions, the one used latest first.</summary>
    internal IReadOnlyList<AgentSession> Recent(string? workspace = null) =>
        [.. Sessions(workspace).OrderByDescending(session => session.Used)];

    internal AgentSession? Find(long id, string workspace)
    {
        lock (gate) return sessions.FirstOrDefault(session => session.Id == id && session.Workspace == workspace);
    }

    /// <summary>
    /// Starts another session of an agent in a project. A saved conversation that already has a session which did not
    /// end keeps that one.
    /// </summary>
    internal AgentStart Start(AgentDefinition agent, Workspace workspace, string? savedId, out AgentSession? session)
    {
        session = null;
        List<AgentSession> dropped = [];
        lock (gate)
        {
            if (disposed) return AgentStart.Failed;
            if (savedId is not null && sessions.FirstOrDefault(item => item.Agent == agent &&
                item.Workspace == workspace.Name && item.Continues(savedId) && Running(item)) is { } open)
            {
                session = open;
                return AgentStart.Open;
            }
            if (Adapter(agent) is not { } adapter) return AgentStart.Failed;
            if (sessions.Count(Running) >= MaxRunning) return AgentStart.Limit;
            long id = started + 1;
            var opened = new AgentSession(id, agent, workspace.Name, log, clock,
                () => Interlocked.Increment(ref uses), savedId,
                kind => Notices.Add(new(kind, agent.Name, workspace.Name, id)), approvals);
            try
            {
                opened.Connect(adapter.Open(agent, workspace.Path, savedId, opened));
            }
            catch (Exception error) when (error is IOException or Win32Exception or InvalidOperationException
                or UnauthorizedAccessException)
            {
                return AgentStart.Failed;
            }
            started++;
            sessions.Add(opened);
            // Fewer sessions run than the list holds, so there is always an ended one to drop.
            while (sessions.Count > MaxSessions && sessions.Where(item => !Running(item)).MinBy(item => item.Used)
                is { } oldest)
            {
                sessions.Remove(oldest);
                dropped.Add(oldest);
            }
            session = opened;
        }
        foreach (var item in dropped) item.Dispose();
        return AgentStart.Started;
    }

    /// <summary>Removes a session of a project that does nothing and ends its program.</summary>
    internal AgentClose Close(long id, string workspace)
    {
        AgentSession? target;
        lock (gate)
        {
            target = sessions.FirstOrDefault(session => session.Id == id && session.Workspace == workspace);
            if (target is null) return AgentClose.Gone;
            if (!target.TryEnd()) return AgentClose.Busy;
            sessions.Remove(target);
        }
        target.Dispose();
        return AgentClose.Closed;
    }

    public void Dispose()
    {
        AgentSession[] open;
        lock (gate)
        {
            disposed = true;
            open = [.. sessions];
        }
        foreach (var session in open) session.Dispose();
    }

    private static bool Running(AgentSession session) => session.Snapshot.State != AgentState.Ended;
}
