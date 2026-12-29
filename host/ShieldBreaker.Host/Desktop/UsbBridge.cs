namespace ShieldBreaker.Host.Desktop;

internal enum UsbState
{
    AdbMissing,
    NoTablet,
    NotAllowed,
    SeveralDevices,
    Ready,
    PortTakenOnTablet,
    PortTakenOnPc,
    NoAnswer,
    Failed
}

/// <summary>
/// Keeps "adb reverse tcp:38471 tcp:38471" while exactly one authorized USB device is connected, with the checks of
/// scripts/Start-UsbTest.ps1. It replaces no mapping and removes only one that it made. The serial stays in memory.
/// </summary>
internal sealed class UsbBridge(Func<IAdb?> adb)
{
    private const string Endpoint = "tcp:38471";

    // The device on which this program made the mapping.
    private string? owned;

    internal static string Describe(UsbState state) => state switch
    {
        UsbState.AdbMissing => "adb.exe was not found. Choose it, or add Android Platform-Tools to PATH.",
        UsbState.NoTablet => "No tablet on the cable. Connect it and keep USB debugging on.",
        UsbState.NotAllowed => "The tablet has not allowed this PC. Unlock it and accept the USB debugging prompt.",
        UsbState.SeveralDevices => "More than one USB device is connected. Leave only the tablet.",
        UsbState.Ready => "Ready for the tablet on the cable.",
        UsbState.PortTakenOnTablet =>
            "Another program uses port 38471 on the tablet. Remove its adb reverse mapping. Wi-Fi still works.",
        UsbState.PortTakenOnPc => "Another program uses port 38471 on this PC. Close it. Wi-Fi still works.",
        UsbState.NoAnswer => "adb did not answer. Unplug the cable and connect it again.",
        _ => "adb could not set up the cable. Unplug it and connect it again."
    };

    internal async Task<UsbState> Check(CancellationToken stop)
    {
        if (adb() is not { } tool) return UsbState.AdbMissing;
        var (serial, problem) = await Find(tool, stop);
        if (serial is null) return problem;

        var list = await tool.Run(stop, "-s", serial, "reverse", "--list");
        if (list.ExitCode != 0) return Problem(list);
        string? target = Target(list.Output);
        if (target == Endpoint) return UsbState.Ready;
        if (owned == serial) owned = null;
        if (target is not null) return UsbState.PortTakenOnTablet;

        var made = await tool.Run(stop, "-s", serial, "reverse", "--no-rebind", Endpoint, Endpoint);
        if (made.ExitCode != 0) return Problem(made);
        owned = serial;
        return UsbState.Ready;
    }

    /// <summary>The serial of the only USB device, or null with the reason.</summary>
    internal static async Task<(string? Serial, UsbState Problem)> Find(IAdb tool, CancellationToken stop)
    {
        // With -d, adb answers only when exactly one USB device is there.
        var found = await tool.Run(stop, "-d", "get-serialno");
        if (found.ExitCode != 0) return (null, Problem(found));
        string serial = found.Output.Trim();
        return serial.Length == 0 || serial == "unknown" || serial.Any(char.IsWhiteSpace) || serial.StartsWith('-')
            ? (null, UsbState.Failed) : (serial, UsbState.Ready);
    }

    /// <summary>Removes the mapping of this program. Any other mapping of the port stays.</summary>
    internal async Task Remove(CancellationToken stop)
    {
        if (owned is not { } serial || adb() is not { } tool) return;
        var list = await tool.Run(stop, "-s", serial, "reverse", "--list");
        if (list.ExitCode == 0 && Target(list.Output) == Endpoint)
            await tool.Run(stop, "-s", serial, "reverse", "--remove", Endpoint);
        owned = null;
    }

    /// <summary>Where the device port goes, from lines of "name device-endpoint pc-endpoint".</summary>
    internal static string? Target(string list)
    {
        foreach (string line in list.Split('\n'))
        {
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && parts[^2] == Endpoint) return parts[^1];
        }
        return null;
    }

    internal static UsbState Problem(AdbResult result)
    {
        if (result.ExitCode == AdbResult.NoAnswer) return UsbState.NoAnswer;
        bool Says(string text) => result.Error.Contains(text, StringComparison.OrdinalIgnoreCase);
        if (Says("unauthorized") || Says("authorizing")) return UsbState.NotAllowed;
        if (Says("more than one")) return UsbState.SeveralDevices;
        if (Says("no devices") || Says("not found") || Says("offline")) return UsbState.NoTablet;
        return UsbState.Failed;
    }
}
