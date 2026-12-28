namespace ShieldBreaker.Host.Commands;

/// <summary>
/// Shows the registered servers with their ports, health paths and current state on the local console only.
/// </summary>
internal sealed class ServerCommands : ICommandHandler
{
    public string Domain => "server";
    public IReadOnlyDictionary<string, Func<CommandResult>> Actions { get; }

    public ServerCommands(LocalServers servers,
        Func<LocalServer, CancellationToken, Task<ServerCheck>>? check = null)
    {
        Actions = new Dictionary<string, Func<CommandResult>>
        {
            ["list"] = () => new CommandResult(List(servers, check))
        };
    }

    private static string List(LocalServers servers, Func<LocalServer, CancellationToken, Task<ServerCheck>>? check)
    {
        if (servers.All.Count == 0)
        {
            return @"No local servers registered. Add them to %LOCALAPPDATA%\ShieldBreaker\local-servers.json and restart the Host.";
        }
        var results = servers.CheckAll(check);
        return string.Join(Environment.NewLine, servers.All.Zip(results, (server, result) =>
            $"{server.Name}: port {server.Port}, " +
            (server.Health is null ? "no health path" : $"health {server.Health}") +
            $", {ServersStatusRequest.Describe(result.State)}" +
            (result.LatencyMs is { } latency ? $" ({latency} ms)" : "")));
    }
}
