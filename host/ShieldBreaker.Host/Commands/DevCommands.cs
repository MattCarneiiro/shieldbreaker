namespace ShieldBreaker.Host.Commands;

/// <summary>Grants for developer requests. Only the local console changes them, and all of them start blocked.</summary>
internal sealed class DevCommands : ICommandHandler
{
    public string Domain => "dev";
    public IReadOnlyDictionary<string, Func<CommandResult>> Actions { get; }

    public DevCommands(DevRequests requests)
    {
        var routes = new Dictionary<string, Func<CommandResult>>
        {
            ["list"] = () => new CommandResult(requests.Permissions.Count == 0 ? "No developer permissions."
                : string.Join(Environment.NewLine, requests.Permissions.Select(permission =>
                    $"{permission.Id} [{(requests.IsAllowed(permission.Id) ? "allowed" : "blocked")}] {permission.Description}")))
        };
        // Register complete console lines, as action grants do.
        foreach (var permission in requests.Permissions)
        {
            string id = permission.Id;
            routes[$"allow {id}"] = () => Set(id, true);
            routes[$"revoke {id}"] = () => Set(id, false);
        }
        Actions = routes;

        CommandResult Set(string id, bool enabled)
        {
            requests.SetAllowed(id, enabled);
            return new CommandResult(enabled ? $"Allowed: {id}." : $"Blocked: {id}.");
        }
    }
}
