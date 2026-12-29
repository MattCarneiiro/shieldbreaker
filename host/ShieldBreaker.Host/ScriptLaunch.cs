using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;

namespace ShieldBreaker.Host;

internal enum ScriptKind
{
    PowerShell,
    Batch
}

/// <summary>A script the PC owner pinned to a slot by path and SHA-256 hash.</summary>
internal sealed record AuthorizedScript(int Slot, string Path, string Sha256, ScriptKind Kind);

internal sealed record ScriptConfiguration(IReadOnlyList<AuthorizedScript> Scripts, IReadOnlyList<string> Warnings);

/// <summary>
/// Loads the owner's script list. The tablet only names a slot. It never sends a path, arguments or script text.
/// </summary>
internal static class ScriptLaunch
{
    internal const int Slots = 4;
    internal const int MaxConfigurationBytes = 16 * 1024;
    internal const int MaxScriptBytes = 1024 * 1024;
    internal const string FileName = "authorized-scripts.json";

    // cmd.exe expands or splits on these characters even inside quotes, so batch paths may not contain them.
    internal static readonly char[] BatchSpecial = ['%', '^', '&', '|', '<', '>', '!', '"'];

    // powershell.exe -File reads brackets as a wildcard, so the path could run another file.
    private static readonly char[] PowerShellSpecial = ['[', ']'];
    private static readonly JsonDocumentOptions Options = new() { AllowDuplicateProperties = false, MaxDepth = 3 };

    internal static string Id(int slot) => $"script.slot{slot}";

    internal static string Fingerprint(AuthorizedScript script) => GrantStore.Hash(script.Path, script.Sha256);

    internal static bool IsId(string id) =>
        id.Length == 12 && id.StartsWith("script.slot", StringComparison.Ordinal) && id[11] is >= '1' and <= '4';

    internal static string DefaultPath() => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ShieldBreaker", FileName);

    /// <summary>Returns the interpreter kind for a canonical local path with a supported extension.</summary>
    internal static ScriptKind? Check(string path)
    {
        if (TargetLaunch.Canonical(path) is null) return null;
        string extension = System.IO.Path.GetExtension(path);
        if (extension.Equals(".ps1", StringComparison.OrdinalIgnoreCase))
            return path.IndexOfAny(PowerShellSpecial) < 0 ? ScriptKind.PowerShell : null;
        if (extension.Equals(".bat", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".cmd", StringComparison.OrdinalIgnoreCase))
        {
            return path.IndexOfAny(BatchSpecial) < 0 ? ScriptKind.Batch : null;
        }
        return null;
    }

    /// <summary>
    /// Reads the owner's list once at startup. Problems skip entries but never stop the Host. Only the settings window
    /// passes keepChanged, to show a script that is missing or changed. Nothing runs from such a list.
    /// </summary>
    internal static ScriptConfiguration Load(string file, bool keepChanged = false)
    {
        var warnings = new List<string>();
        var scripts = new List<AuthorizedScript>();
        try
        {
            if (!File.Exists(file)) return new(scripts, warnings);
            if (new FileInfo(file).Length > MaxConfigurationBytes)
                return new(scripts, ["Authorized scripts ignored: the file is larger than 16 KB."]);
            using var document = JsonDocument.Parse(TargetLaunch.ReadJson(file), Options);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Count() != 2 ||
                !root.TryGetProperty("version", out var version) || version.GetRawText() != "1" ||
                !root.TryGetProperty("scripts", out var list) || list.ValueKind != JsonValueKind.Array)
            {
                return new(scripts, ["Authorized scripts ignored: expected version 1 and a scripts list."]);
            }
            foreach (var entry in list.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object || entry.EnumerateObject().Count() != 3 ||
                    !entry.TryGetProperty("slot", out var slotField) || slotField.ValueKind != JsonValueKind.Number ||
                    !slotField.TryGetInt32(out int slot) ||
                    slot is < 1 or > Slots || !entry.TryGetProperty("path", out var pathField) ||
                    pathField.ValueKind != JsonValueKind.String || !entry.TryGetProperty("sha256", out var hashField) ||
                    hashField.ValueKind != JsonValueKind.String)
                {
                    warnings.Add("Skipped a script: each entry needs only a slot from 1 to 4, a path and a sha256.");
                    continue;
                }
                if (scripts.Any(script => script.Slot == slot))
                {
                    warnings.Add($"Skipped script slot {slot}: it is listed more than once.");
                    continue;
                }
                string path = pathField.GetString()!;
                string hash = hashField.GetString()!;
                if (Check(path) is not { } kind || !IsHash(hash))
                {
                    warnings.Add($"Skipped script slot {slot}: use a local .ps1, .bat or .cmd path and a 64-character SHA-256.");
                    continue;
                }
                if (!keepChanged && !Matches(path, hash))
                {
                    warnings.Add($"Skipped script slot {slot}: the file is missing or does not match its SHA-256.");
                    continue;
                }
                scripts.Add(new AuthorizedScript(slot, path, hash.ToUpperInvariant(), kind));
            }
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException
            or InvalidOperationException)
        {
            scripts.Clear();
            warnings.Add("Authorized scripts ignored: the file could not be read as JSON.");
        }
        return new(scripts, warnings);
    }

    private static bool IsHash(string hash) => hash.Length == 64 && hash.All(Uri.IsHexDigit);

    internal static bool Matches(string path, string hash)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return Matches(stream, hash);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    internal static bool Matches(FileStream stream, string hash)
    {
        if (stream.Length > MaxScriptBytes) return false;
        stream.Position = 0;
        byte[] actual = SHA256.HashData(stream);
        return CryptographicOperations.FixedTimeEquals(actual, Convert.FromHexString(hash));
    }

    /// <summary>Builds the fixed interpreter command. Only the pinned path is passed.</summary>
    internal static ProcessStartInfo StartInfo(AuthorizedScript script, string systemDirectory)
    {
        var info = new ProcessStartInfo
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = System.IO.Path.GetDirectoryName(script.Path)!
        };
        if (script.Kind == ScriptKind.PowerShell)
        {
            // The machine's execution policy still applies. The Host never bypasses it.
            info.FileName = System.IO.Path.Combine(systemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
            foreach (string argument in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-File", script.Path })
                info.ArgumentList.Add(argument);
        }
        else
        {
            info.FileName = System.IO.Path.Combine(systemDirectory, "cmd.exe");
            // /s keeps the inner quotes. Without them cmd.exe splits a path at a comma, semicolon or equals sign
            // and runs whatever file the first part names.
            info.Arguments = $"/d /s /c \"\"{script.Path}\"\"";
        }
        return info;
    }

    /// <summary>Starts a process and returns a task with its exit code, or null if Windows did not start it.</summary>
    internal static Task<int>? Start(ProcessStartInfo info)
    {
        var process = Process.Start(info);
        if (process is null) return null;
        return Wait(process);

        static async Task<int> Wait(Process process)
        {
            using (process)
            {
                await process.WaitForExitAsync().ConfigureAwait(false);
                return process.ExitCode;
            }
        }
    }
}

/// <summary>
/// Runs pinned scripts. Each slot runs once at a time. The file stays locked against writes, renames and deletes
/// from the hash check until the script exits, so the interpreter reads exactly the authorized bytes.
/// </summary>
internal sealed class ScriptRunner(string systemDirectory, Func<ProcessStartInfo, Task<int>?> start, Action<string> log)
{
    private readonly object gate = new();
    private readonly HashSet<int> running = new();

    internal static ScriptRunner? CreateForWindows(TextWriter output) => OperatingSystem.IsWindows()
        ? new ScriptRunner(Environment.SystemDirectory, ScriptLaunch.Start, line => output.WriteLine(line))
        : null;

    internal bool IsRunning(int slot)
    {
        lock (gate) return running.Contains(slot);
    }

    internal ActionOutcome Run(AuthorizedScript script)
    {
        string kind = script.Kind == ScriptKind.PowerShell ? "PowerShell" : "batch";
        lock (gate)
        {
            if (!running.Add(script.Slot))
                return new ActionOutcome($"Script slot {script.Slot} is still running.", Succeeded: false);
        }
        FileStream? stream = null;
        Task<int>? task = null;
        try
        {
            if (ScriptLaunch.Check(script.Path) != script.Kind || !Path.IsPathFullyQualified(systemDirectory))
                return Failed();
            stream = new FileStream(script.Path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (!ScriptLaunch.Matches(stream, script.Sha256)) return Failed("the file no longer matches its SHA-256");
            task = start(ScriptLaunch.StartInfo(script, systemDirectory));
            if (task is null) return Failed();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Win32Exception
            or InvalidOperationException)
        {
            return Failed();
        }
        finally
        {
            if (task is null)
            {
                stream?.Dispose();
                lock (gate) running.Remove(script.Slot);
            }
        }
        var locked = stream;
        task.ContinueWith(finished =>
        {
            locked.Dispose();
            lock (gate) running.Remove(script.Slot);
            log(finished.IsCompletedSuccessfully
                ? $"Script slot {script.Slot} finished with exit code {finished.Result}."
                : $"Script slot {script.Slot} finished without an exit code.");
        }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        return new ActionOutcome($"Script started: slot {script.Slot} ({kind}).");

        ActionOutcome Failed(string? reason = null) => new(reason is null
            ? $"Could not start script slot {script.Slot}."
            : $"Could not start script slot {script.Slot}: {reason}.", Succeeded: false);
    }
}
