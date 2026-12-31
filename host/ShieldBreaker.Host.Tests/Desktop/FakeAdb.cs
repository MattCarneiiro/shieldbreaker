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

    /// <summary>What adb says instead of "no devices" while no usable tablet is there.</summary>
    internal string? Refusal { get; set; }

    /// <summary>What "adb devices" lists while no tablet is there, such as an emulator.</summary>
    internal string OtherDevices { get; set; } = "";

    /// <summary>Runs when the adb server ends.</summary>
    internal Action? Killed { get; set; }

    /// <summary>The private files of the app on the tablet, by their path.</summary>
    internal Dictionary<string, string> AppFiles { get; } = new(StringComparer.Ordinal);

    /// <summary>The tablet refuses to save the pin of the PC.</summary>
    internal bool RefusesWrites { get; set; }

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
        if (arguments is ["devices"]) return new(0, "List of devices attached\r\n" + OtherDevices + "\r\n");
        if (arguments is ["kill-server"])
        {
            Killed?.Invoke();
            return new(0);
        }
        if (Serial is null) return new(1, Error: Refusal ?? "error: no devices/emulators found");
        if (arguments is ["-d", "get-serialno"]) return new(0, Serial + "\r\n");
        if (arguments is ["-s", var shellSerial, "shell", var command] && shellSerial == Serial) return Shell(command);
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

    /// <summary>Understands exactly the commands of the pairing, so a changed command fails a test.</summary>
    private AdbResult Shell(string command)
    {
        const string app = "run-as io.github.mattcarneiiro.shieldbreaker ";
        const string host = "no_backup/sb-host.pin";
        if (!command.StartsWith(app, StringComparison.Ordinal)) return new(1, Error: "unexpected command");
        string rest = command[app.Length..];
        if (rest == $"sh -c 'if test -e {host}; then cat {host}; else echo EMPTY; fi'")
            return new(0, AppFiles.GetValueOrDefault(host, "EMPTY") + "\n");
        if (rest.StartsWith("cat ", StringComparison.Ordinal))
        {
            return AppFiles.TryGetValue(rest[4..], out var content) ? new(0, content + "\n")
                : new(1, Error: $"cat: {rest[4..]}: No such file or directory");
        }
        const string write = "sh -c 'umask 077; set -C; echo ";
        if (rest.StartsWith(write, StringComparison.Ordinal) && rest.EndsWith($" > {host}'", StringComparison.Ordinal))
        {
            string pin = rest[write.Length..^$" > {host}'".Length];
            return !RefusesWrites && AppFiles.TryAdd(host, pin) ? new(0) : new(1, Error: "sh: can't create file");
        }
        return new(1, Error: "unexpected command");
    }
}
