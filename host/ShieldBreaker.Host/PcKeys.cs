using System.Runtime.InteropServices;

namespace ShieldBreaker.Host;

internal enum PcCommand { Lock, ScreenOff, Desktop, TaskView, Screenshot, Sleep }

internal sealed record PcAction(string Id, PcCommand Command, string Description);

/// <summary>
/// What locks this PC, turns off its screen and puts it to sleep. A test replaces all of it. The shortcuts of Windows
/// go through <see cref="InputDevice"/>.
/// </summary>
internal sealed record PowerDevice(Func<bool> Lock, Func<bool> ScreenOff, Func<bool> Sleep)
{
    private const int AllWindows = 0xFFFF, SystemCommand = 0x0112, MonitorPower = 0xF170, Off = 2;

    internal static PowerDevice Windows { get; } = new(
        () => OperatingSystem.IsWindows() && LockWorkStation(),
        () => OperatingSystem.IsWindows() && TurnScreenOff(),
        () => OperatingSystem.IsWindows() && PutToSleep(HasModernStandby(), TurnScreenOff,
            () => SetSuspendState(false, false, false)));

    /// <summary>
    /// A PC with Modern Standby has no classic sleep, so Windows refuses that request. There, Windows goes to sleep
    /// when the screen is turned off.
    /// </summary>
    internal static bool PutToSleep(bool modernStandby, Func<bool> screenOff, Func<bool> suspend) =>
        modernStandby ? screenOff() : suspend();

    // It returns at once, so a window that hangs can't hold the Host.
    private static bool TurnScreenOff() => SendNotifyMessage(AllWindows, SystemCommand, MonitorPower, Off);

    // AoAc of SYSTEM_POWER_CAPABILITIES, which is 76 bytes long.
    private static bool HasModernStandby()
    {
        const int alwaysOnAlwaysConnected = 20;
        var capabilities = new byte[128];
        return GetPwrCapabilities(capabilities) && capabilities[alwaysOnAlwaysConnected] != 0;
    }

    [DllImport("powrprof.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool GetPwrCapabilities([Out] byte[] capabilities);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool LockWorkStation();

    [DllImport("user32.dll", EntryPoint = "SendNotifyMessageW", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SendNotifyMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("powrprof.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool SetSuspendState([MarshalAs(UnmanagedType.U1)] bool hibernate,
        [MarshalAs(UnmanagedType.U1)] bool force, [MarshalAs(UnmanagedType.U1)] bool noWakeEvents);
}

/// <summary>
/// The keys for the PC itself. The screen goes off and the PC goes to sleep a moment after the request, so that the
/// tablet has its answer first.
/// </summary>
internal sealed class PcKeys(PowerDevice power, RemoteInput input, TimeProvider time, Action<string> log) : IDisposable
{
    internal static readonly TimeSpan Moment = TimeSpan.FromSeconds(1);
    private const ushort Tab = 0x09, PrintScreen = 0x2C, Windows = 0x5B;

    // A fixed catalogue. The tablet sends only one of these IDs.
    internal static IReadOnlyList<PcAction> Catalog { get; } =
    [
        new("pc.lock", PcCommand.Lock, "Lock this PC."),
        new("pc.screenoff", PcCommand.ScreenOff, "Turn off the screen."),
        new("pc.desktop", PcCommand.Desktop, "Show the desktop with Win+D."),
        new("pc.taskview", PcCommand.TaskView, "Show all windows with Win+Tab."),
        new("pc.screenshot", PcCommand.Screenshot, "Save a picture of the screen with Win+PrintScreen."),
        new("pc.sleep", PcCommand.Sleep, "Put this PC to sleep.")
    ];

    internal static bool IsId(string id) => Catalog.Any(action => action.Id == id);

    private readonly Lock gate = new();
    private readonly Dictionary<PcCommand, ITimer> waiting = [];
    private bool closed;

    internal ActionOutcome Run(PcCommand command) => command switch
    {
        PcCommand.Lock => power.Lock() ? new("Locked the PC.") : new("Could not lock the PC.", Succeeded: false),
        PcCommand.ScreenOff => Later(command, power.ScreenOff, "Turning off the screen.", "Could not turn off the screen."),
        PcCommand.Sleep => Later(command, power.Sleep, "Putting the PC to sleep.", "Could not put the PC to sleep."),
        PcCommand.Desktop => Shortcut("Win+D", 'D'),
        PcCommand.TaskView => Shortcut("Win+Tab", Tab),
        PcCommand.Screenshot => Shortcut("Win+PrintScreen", PrintScreen),
        _ => throw new ArgumentOutOfRangeException(nameof(command))
    };

    // Windows takes these itself. The rules for a locked PC and for a key that someone holds are those of the keyboard.
    private ActionOutcome Shortcut(string name, ushort key) => input.Shell(Windows, key) == "done"
        ? new($"Sent {name}.")
        : new($"Could not send {name}.", Succeeded: false);

    private ActionOutcome Later(PcCommand command, Func<bool> act, string done, string failed)
    {
        lock (gate)
        {
            if (closed) return new(failed, Succeeded: false);
            // A second tap before the moment has passed adds nothing.
            if (!waiting.ContainsKey(command))
                waiting[command] = time.CreateTimer(_ =>
                {
                    lock (gate)
                        if (!waiting.Remove(command, out var timer)) return;
                        else timer.Dispose();
                    // Sleep returns only when the PC wakes, so it runs outside the lock.
                    if (!act()) log(failed);
                }, null, Moment, Timeout.InfiniteTimeSpan);
        }
        return new(done);
    }

    public void Dispose()
    {
        lock (gate)
        {
            closed = true;
            foreach (var timer in waiting.Values) timer.Dispose();
            waiting.Clear();
        }
    }
}
