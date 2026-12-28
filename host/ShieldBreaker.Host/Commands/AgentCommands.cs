namespace ShieldBreaker.Host.Commands;

/// <summary>Shows the configured agents and their sessions on the local console only. Never shows what they wrote.</summary>
internal sealed class AgentCommands(AgentHub hub) : ICommandHandler
{
    public string Domain => "agent";
    public IReadOnlyDictionary<string, Func<CommandResult>> Actions { get; } = new Dictionary<string, Func<CommandResult>>
    {
        ["list"] = () => new CommandResult(List(hub))
    };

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
