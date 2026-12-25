namespace ShieldBreaker.Host.Commands;

internal sealed class ActionCommands : ICommandHandler
{
    public string Domain => "action";
    public IReadOnlyDictionary<string, Func<CommandResult>> Actions { get; }

    public ActionCommands(ActionRegistry registry)
    {
        var routes = new Dictionary<string, Func<CommandResult>>
        {
            ["list"] = () => new CommandResult(string.Join(Environment.NewLine, registry.List().Select(
                entry => $"{entry.Id} [{(entry.Allowed ? "allowed" : "blocked")}] {entry.Description}")))
        };

        // Register complete console lines so input never becomes an executable or an argument.
        foreach (var entry in registry.List())
        {
            string id = entry.Id;
            routes[$"allow {id}"] = () => SetPermission(id, true);
            routes[$"revoke {id}"] = () => SetPermission(id, false);
            routes[$"test {id}"] = () => new CommandResult(registry.TryRun(id)?.Message ?? $"Blocked: {id}.");
        }
        Actions = routes;

        CommandResult SetPermission(string id, bool enabled)
        {
            registry.SetAllowed(id, enabled);
            return new CommandResult(enabled ? $"Allowed: {id}." : $"Blocked: {id}.");
        }
    }
}
