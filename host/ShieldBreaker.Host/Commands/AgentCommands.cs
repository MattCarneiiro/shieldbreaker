namespace ShieldBreaker.Host.Commands;

/// <summary>
/// Shows the configured agents and their sessions on the local console only, and stops the working ones. Never shows
/// what they wrote.
/// </summary>
internal sealed class AgentCommands(AgentHub hub) : ICommandHandler
{
    public string Domain => "agent";
    public IReadOnlyDictionary<string, Func<CommandResult>> Actions { get; } = new Dictionary<string, Func<CommandResult>>
    {
        ["list"] = () => new CommandResult(List(hub)),
        ["stop"] = () => new CommandResult(Stop(hub))
    };

    private static string Stop(AgentHub hub)
    {
        int count = hub.Sessions().Count(session => session.Interrupt());
        return count == 0 ? "No agent is working." : $"Stopping {count} agent session{(count == 1 ? "" : "s")}.";
    }

    private static string List(AgentHub hub)
    {
        if (hub.Agents.Count == 0)
            return @"No agents configured. Add them to %LOCALAPPDATA%\ShieldBreaker\agents.json and restart the Host.";
        var lines = hub.Agents.Select(agent => $"{agent.Name} [{AgentConfiguration.Wire(agent.Kind)}, " +
            $"{AgentConfiguration.Wire(agent.Access)}{(hub.Adapter(agent) is null ? ", not available" : "")}]: {agent.Program}");
        var running = hub.Sessions().Select(session => session.Snapshot).Select(session =>
            $"Session {session.Id}: {session.Agent} in {session.Workspace} is {session.State.ToString().ToLowerInvariant()}" +
            (session.LastTurn is { } turn ? $". The latest turn {AgentSession.Describe(turn)}." : "."));
        return string.Join(Environment.NewLine, lines.Concat(running));
    }
}
