using ShieldBreaker.Host.Desktop;

namespace ShieldBreaker.Host.Tests.Desktop;

/// <summary>One cable with at most one tablet, and its reverse mappings. Errors use the text of adb.</summary>
internal sealed class FakeAdb : IAdb
{
    private readonly List<string> calls = [];
    private readonly Dictionary<string, Dictionary<string, string>> mappings = new(StringComparer.Ordinal);

    /// <summary>Null while nothing is on the cable.</summary>
    internal string? Serial { get; set; } = "TABLET01";

    /// <summary>Fails every command with this text of adb.</summary>
    internal string? Error { get; set; }

    internal string[] Calls
    {
        get { lock (calls) return [.. calls]; }
    }

    internal Dictionary<string, string> Mappings(string serial) =>
        mappings.TryGetValue(serial, out var found) ? found : mappings[serial] = new(StringComparer.Ordinal);

    /// <summary>A cable that is pulled out takes the mappings with it.</summary>
    internal void Unplug()
    {
        if (Serial is { } serial) mappings.Remove(serial);
        Serial = null;
    }

    public Task<AdbResult> Run(CancellationToken stop, params string[] arguments)
    {
        lock (calls) calls.Add(string.Join(' ', arguments));
        return Task.FromResult(Answer(arguments));
    }

    private AdbResult Answer(string[] arguments)
    {
        if (Error is not null) return new(1, Error: Error);
        if (Serial is null) return new(1, Error: "error: no devices/emulators found");
        if (arguments is ["-d", "get-serialno"]) return new(0, Serial + "\r\n");
        if (arguments is not ["-s", var serial, "reverse", .. var rest] || serial != Serial)
            return new(1, Error: $"error: device '{arguments[1]}' not found");
        var table = Mappings(serial);
        switch (rest)
        {
            case ["--list"]:
                return new(0, string.Concat(table.Select(entry => $"UsbFfs {entry.Key} {entry.Value}\r\n")));
            case ["--no-rebind", var device, var pc]:
                return table.TryAdd(device, pc) ? new(0) : new(1, Error: "error: cannot rebind");
            case ["--remove", var device]:
                return table.Remove(device) ? new(0) : new(1, Error: "error: listener not found");
            default:
                return new(1, Error: "error: unknown command");
        }
    }
}
