using System.ComponentModel;

namespace ShieldBreaker.Host;

/// <summary>Busy means that this agent is already working in this project. Limit means that too many agents run.</summary>
internal enum AgentStart { Started, Busy, Limit, Failed }

/// <summary>Owns the agent sessions. Each agent has one session per project.</summary>
internal sealed class AgentHub(IReadOnlyList<AgentDefinition> agents, IReadOnlyList<IAgentAdapter> adapters,
    Action<string> log, Func<string, bool>? fileExists = null, TimeProvider? clock = null) : IDisposable
{
    internal const int MaxRunning = 4;

    private readonly Func<string, bool> exists = fileExists ?? File.Exists;
    private readonly Lock gate = new();
    private readonly List<AgentSession> sessions = [];
    private long started;
    private bool disposed;

    internal IReadOnlyList<AgentDefinition> Agents => agents;

    internal AgentDefinition? FindAgent(string name) => agents.FirstOrDefault(agent => agent.Name == name);

    internal IAgentAdapter? Adapter(AgentDefinition agent) =>
        AgentConfiguration.CheckProgram(agent.Program, exists)
            ? adapters.FirstOrDefault(adapter => adapter.Kind == agent.Kind) : null;

    /// <summary>Sessions of one project, or of all of them, oldest first. Ended sessions stay until they are replaced.</summary>
    internal IReadOnlyList<AgentSession> Sessions(string? workspace = null)
    {
        lock (gate) return [.. sessions.Where(session => workspace is null || session.Workspace == workspace)];
    }

    internal AgentSession? Find(long id, string workspace)
    {
        lock (gate) return sessions.FirstOrDefault(session => session.Id == id && session.Workspace == workspace);
    }

    /// <summary>Starts an agent in a project. It replaces an earlier session of the same agent that is not working.</summary>
    internal AgentStart Start(AgentDefinition agent, Workspace workspace, string? savedId, out AgentSession? session)
    {
        session = null;
        lock (gate)
        {
            if (disposed || Adapter(agent) is not { } adapter) return AgentStart.Failed;
            var earlier = sessions.FirstOrDefault(item => item.Agent == agent && item.Workspace == workspace.Name);
            if (earlier?.Snapshot.State is AgentState.Starting or AgentState.Working or AgentState.Waiting)
                return AgentStart.Busy;
            if (sessions.Count(item => item != earlier && item.Snapshot.State != AgentState.Ended) >= MaxRunning)
                return AgentStart.Limit;
            var opened = new AgentSession(started + 1, agent, workspace.Name, log, clock);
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
            if (earlier is not null)
            {
                sessions.Remove(earlier);
                earlier.Dispose();
            }
            sessions.Add(opened);
            session = opened;
            return AgentStart.Started;
        }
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
}
