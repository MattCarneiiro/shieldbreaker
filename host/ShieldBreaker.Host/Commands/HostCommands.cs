namespace ShieldBreaker.Host.Commands;

internal sealed class HostCommands(HostRuntime runtime) : ICommandHandler
{
    public string Domain => "host";

    public IReadOnlyDictionary<string, Func<CommandResult>> Actions { get; } =
        new Dictionary<string, Func<CommandResult>>
        {
            ["status"] = () => new CommandResult("Host is running."),
            ["uptime"] = () => new CommandResult(FormatUptime(runtime.Uptime)),
            ["exit"] = () => new CommandResult(ShouldExit: true)
        };

    private static string FormatUptime(TimeSpan elapsed) =>
        $"Uptime: {elapsed.Days}d {elapsed.Hours}h {elapsed.Minutes}m {elapsed.Seconds}s";
}
