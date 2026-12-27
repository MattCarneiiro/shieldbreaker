namespace ShieldBreaker.Host.Commands;

/// <summary>
/// Adds <c>host.window</c>, which shows the foreground process name on the local console only. The console itself is
/// in front while the owner types, so the command waits a few seconds to let them switch to the window to check.
/// </summary>
internal sealed class WindowCommands(Func<string?> foreground, Action<TimeSpan> wait, Action<string> notice)
    : ICommandHandler
{
    internal static readonly TimeSpan Delay = TimeSpan.FromSeconds(5);

    public string Domain => "host";

    public IReadOnlyDictionary<string, Func<CommandResult>> Actions =>
        new Dictionary<string, Func<CommandResult>> { ["window"] = Read };

    internal static WindowCommands CreateDefault(TextWriter output) =>
        new(ForegroundWindow.ProcessName, Thread.Sleep, output.WriteLine);

    private CommandResult Read()
    {
        notice($"Switch to the window to check. Reading the foreground process in {Delay.TotalSeconds:0} seconds.");
        wait(Delay);
        return new CommandResult(foreground() is { } name
            ? $"Foreground process: {name}."
            : "Foreground process: none.");
    }
}
