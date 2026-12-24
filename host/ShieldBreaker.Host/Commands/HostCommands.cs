namespace ShieldBreaker.Host.Commands;

internal sealed class HostCommands(HostRuntime runtime, Func<ConnectionState>? connection = null) : ICommandHandler
{
    public string Domain => "host";

    public IReadOnlyDictionary<string, Func<CommandResult>> Actions { get; } =
        new Dictionary<string, Func<CommandResult>>
        {
            ["status"] = () => new CommandResult("Host is running."),
            ["connection"] = () => new CommandResult(Describe(connection?.Invoke() ?? ConnectionState.Off)),
            ["uptime"] = () => new CommandResult(FormatUptime(runtime.Uptime)),
            ["exit"] = () => new CommandResult(ShouldExit: true)
        };

    private static string Describe(ConnectionState state) => state switch
    {
        ConnectionState.Off => "Connection: off.",
        ConnectionState.UsbDiagnostic => "Connection: USB diagnostics only.",
        ConnectionState.WaitingUsb => "Connection: waiting on USB.",
        ConnectionState.WaitingWifi => "Connection: waiting on Wi-Fi.",
        ConnectionState.ConnectedUsb => "Connection: connected via USB.",
        ConnectionState.ConnectedWifi => "Connection: connected via Wi-Fi.",
        _ => throw new ArgumentOutOfRangeException(nameof(state))
    };

    private static string FormatUptime(TimeSpan elapsed) =>
        $"Uptime: {elapsed.Days}d {elapsed.Hours}h {elapsed.Minutes}m {elapsed.Seconds}s";
}
