using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;

namespace ShieldBreaker.Host;

internal enum TargetKind
{
    File,
    Folder
}

internal sealed record LaunchTarget(int Slot, string Path, TargetKind Kind);

internal sealed record TargetConfiguration(IReadOnlyList<LaunchTarget> Targets, IReadOnlyList<string> Warnings);

/// <summary>
/// Opens files and folders that the PC owner listed in a local file. The tablet only names a slot.
/// Executables and scripts stay out: applications belong to fixed launch actions and scripts to a later feature.
/// </summary>
internal static class TargetLaunch
{
    internal const int Slots = 4;
    internal const int MaxConfigurationBytes = 16 * 1024;
    internal const string FileName = "launch-targets.json";

    private static readonly HashSet<string> BlockedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".appref-ms", ".application", ".bat", ".cmd", ".com", ".cpl", ".dll", ".exe", ".gadget", ".hta", ".inf",
        ".jar", ".js", ".jse", ".library-ms", ".lnk", ".msc", ".msi", ".msp", ".ocx", ".pif", ".ps1", ".ps1xml",
        ".psc1", ".psd1", ".psm1", ".reg", ".scf", ".scr", ".settingcontent-ms", ".sys", ".url", ".vb", ".vbe",
        ".vbs", ".ws", ".wsc", ".wsf", ".wsh"
    };

    private static readonly JsonDocumentOptions Options = new() { AllowDuplicateProperties = false, MaxDepth = 3 };

    internal static string Id(int slot) => $"open.slot{slot}";

    internal static string Fingerprint(LaunchTarget target) => GrantStore.Hash(target.Kind.ToString(), target.Path);

    /// <summary>Reads a small JSON file. Windows PowerShell 5.1 writes UTF-8 with a byte order mark, so skip it.</summary>
    internal static ReadOnlyMemory<byte> ReadJson(string file)
    {
        byte[] bytes = File.ReadAllBytes(file);
        return bytes.AsMemory(bytes.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) ? 3 : 0);
    }

    internal static bool IsId(string id) =>
        id.Length == 10 && id.StartsWith("open.slot", StringComparison.Ordinal) && id[9] is >= '1' and <= '4';

    internal static string DefaultPath() => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ShieldBreaker", FileName);

    /// <summary>Reads the owner's list once at startup. Problems skip entries but never stop the Host.</summary>
    internal static TargetConfiguration Load(string file, Func<string, TargetKind?> probe, string? pathExtensions = null)
    {
        var warnings = new List<string>();
        var targets = new List<LaunchTarget>();
        try
        {
            if (!File.Exists(file)) return new(targets, warnings);
            if (new FileInfo(file).Length > MaxConfigurationBytes)
                return new(targets, ["Launch targets ignored: the file is larger than 16 KB."]);
            using var document = JsonDocument.Parse(ReadJson(file), Options);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Count() != 2 ||
                !root.TryGetProperty("version", out var version) || version.GetRawText() != "1" ||
                !root.TryGetProperty("targets", out var list) || list.ValueKind != JsonValueKind.Array)
            {
                return new(targets, ["Launch targets ignored: expected version 1 and a targets list."]);
            }
            foreach (var entry in list.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object || entry.EnumerateObject().Count() != 2 ||
                    !entry.TryGetProperty("slot", out var slotField) || slotField.ValueKind != JsonValueKind.Number ||
                    !slotField.TryGetInt32(out int slot) ||
                    slot is < 1 or > Slots || !entry.TryGetProperty("path", out var pathField) ||
                    pathField.ValueKind != JsonValueKind.String)
                {
                    warnings.Add("Skipped a launch target: each entry needs only a slot from 1 to 4 and a path.");
                    continue;
                }
                if (targets.Any(target => target.Slot == slot))
                {
                    warnings.Add($"Skipped slot {slot}: it is listed more than once.");
                    continue;
                }
                string path = pathField.GetString()!;
                if (Check(path, probe, pathExtensions) is not { } kind)
                {
                    warnings.Add($"Skipped slot {slot}: use an existing local file or folder, not a program or script.");
                    continue;
                }
                targets.Add(new LaunchTarget(slot, path, kind));
            }
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException
            or InvalidOperationException)
        {
            targets.Clear();
            warnings.Add("Launch targets ignored: the file could not be read as JSON.");
        }
        return new(targets, warnings);
    }

    /// <summary>Returns the kind only for a canonical, local, existing file or folder that is not executable.</summary>
    internal static TargetKind? Check(string path, Func<string, TargetKind?> probe, string? pathExtensions = null)
    {
        if (Canonical(path) is not { } full) return null;
        var kind = probe(full);
        // For a name without an extension, the shell runs a program or script with that name next to it.
        if (kind == TargetKind.File && (System.IO.Path.GetExtension(full).Length == 0 ||
            Blocked(System.IO.Path.GetExtension(full), pathExtensions))) return null;
        return kind;
    }

    /// <summary>Returns the full path only when the input is already an absolute, local and canonical path.</summary>
    internal static string? Canonical(string path)
    {
        if (path.Length is < 3 or > 260 || path.StartsWith(@"\\", StringComparison.Ordinal) ||
            path.StartsWith("//", StringComparison.Ordinal) || path.IndexOf(':', 2) >= 0 ||
            path.IndexOfAny(System.IO.Path.GetInvalidPathChars()) >= 0 || !System.IO.Path.IsPathFullyQualified(path))
        {
            return null;
        }
        string full;
        try
        {
            full = System.IO.Path.GetFullPath(path);
        }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
        // Windows quietly drops trailing dots and spaces, which could hide a real extension.
        return string.Equals(full.TrimEnd('\\', '/'), path.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase)
            ? full : null;
    }

    private static bool Blocked(string extension, string? pathExtensions) =>
        BlockedExtensions.Contains(extension) || (pathExtensions ?? "").Split(';',
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Contains(extension, StringComparer.OrdinalIgnoreCase);

    internal static TargetKind? Probe(string path) =>
        Directory.Exists(path) ? TargetKind.Folder : File.Exists(path) ? TargetKind.File : null;

    internal static bool TryOpen(LaunchTarget target) => OperatingSystem.IsWindows() &&
        TryOpen(target, Probe, Start, Environment.GetEnvironmentVariable("PATHEXT"));

    /// <summary>Checks the target again, because the file system can change after the Host starts.</summary>
    internal static bool TryOpen(LaunchTarget target, Func<string, TargetKind?> probe,
        Func<ProcessStartInfo, bool> start, string? pathExtensions = null)
    {
        if (Check(target.Path, probe, pathExtensions) != target.Kind) return false;
        var info = new ProcessStartInfo
        {
            // The separator stops the shell from running a sibling such as Projects.cmd instead of the folder.
            FileName = target.Kind == TargetKind.Folder && !System.IO.Path.EndsInDirectorySeparator(target.Path)
                ? target.Path + System.IO.Path.DirectorySeparatorChar : target.Path,
            UseShellExecute = true
        };
        try
        {
            return start(info);
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    private static bool Start(ProcessStartInfo info)
    {
        // Shell execution may hand the path to an already running app and return no process.
        using var process = Process.Start(info);
        return true;
    }
}
