using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace ShieldBreaker.Host;

/// <summary>One distribution subkey. The values keep the types the registry holds.</summary>
internal sealed record WslEntry(string Id, object? Name, object? State, object? Flags);

internal sealed record WslRegistry(string? DefaultId, IReadOnlyList<WslEntry> Entries);

internal sealed record WslDistribution(string Name, int Version, bool Default);

/// <summary>Exit code and raw standard output of one finished wsl.exe query.</summary>
internal sealed record WslOutput(int Exit, byte[] Bytes);

/// <summary>
/// Lists the installed WSL distributions of the Host user and opens a terminal for one of them. Names come from the
/// registry, so no localized console text is parsed. Only wsl.exe knows which distributions are running.
/// </summary>
internal sealed class WslDistributions(string? executable, Func<WslRegistry> registry,
    Func<ProcessStartInfo, CancellationToken, WslOutput> run, Action<ProcessStartInfo> start)
{
    internal const int MaxEntries = 16;
    internal const int MaxNameLength = 64;
    internal const int ListReplyBytes = 2048;
    private const int MaxOutput = 64 * 1024;
    private const int Installed = 1;
    private const int VersionTwoFlag = 0x8;
    private const string RegistryKey = @"Software\Microsoft\Windows\CurrentVersion\Lxss";

    // Both queries share this. It leaves room below the two seconds a handler has.
    private static readonly TimeSpan Budget = TimeSpan.FromMilliseconds(1500);

    internal static readonly DevPermission ReadPermission = new("wsl.read", "List the WSL distributions on this PC.");
    internal static readonly DevPermission OpenPermission = new("wsl.open", "Open a terminal for a WSL distribution on this PC.");

    // Developer requests run one at a time, so this needs no lock.
    private readonly HashSet<string> noted = new(StringComparer.OrdinalIgnoreCase);

    internal static WslDistributions ForThisPc()
    {
        if (!OperatingSystem.IsWindows()) return new(null, () => new(null, []), RunBounded, StartVisible);
        string path = Path.Combine(Environment.SystemDirectory, "wsl.exe");
        return new(File.Exists(path) ? path : null, ReadRegistry, RunBounded, StartVisible);
    }

    internal DevReply List()
    {
        if (executable is null) return new("wsl_unavailable");
        if (Read() is not var (known, note)) return Unreadable();
        var running = known.Count == 0 ? [] : Running(known);
        if (running is null) return new("failed", Log: Lines(note, "WSL: could not check which distributions are running."));

        var entries = known.Take(MaxEntries).Select(distribution => new
        {
            name = distribution.Name,
            version = distribution.Version,
            running = running.Contains(distribution.Name),
            @default = distribution.Default
        }).ToArray();
        DevReply Build(int count) =>
            new("ok", new { distributions = entries.Take(count), truncated = count < known.Count }, note);
        var kept = DevRequests.Fit("wsl_list", entries, ListReplyBytes, part => Build(part.Length));
        return Build(kept.Length);
    }

    internal DevReply Open(string name, ProjectSelection projects)
    {
        if (executable is null) return new("wsl_unavailable");
        if (Read() is not var (known, note)) return Unreadable();
        // Only a name the list could show, matched exactly, reaches the command line.
        if (known.FirstOrDefault(distribution => distribution.Name == name) is not { } match)
            return new("not_found", Log: note);
        var project = projects.Current();
        try
        {
            start(OpenStartInfo(executable, match.Name, project?.Path));
        }
        catch (Exception error) when (error is Win32Exception or IOException or InvalidOperationException)
        {
            return new("failed", Log: Lines(note, $"Tablet wsl_open: could not open a terminal for {match.Name}."));
        }
        return new("opened", new { distribution = match.Name, project = project?.Name },
            Lines(note, $"Tablet wsl_open: opened a terminal for {match.Name}."));
    }

    internal static bool IsName(string name) =>
        name.Length is >= 1 and <= MaxNameLength && name[0] != '-' && !name.Any(char.IsControl) &&
        name.EnumerateRunes().All(rune => rune != Rune.ReplacementChar);

    /// <summary>Installed distributions the tablet may see, the default first. Null when the registry can't be read.</summary>
    private (List<WslDistribution> Known, string Note)? Read()
    {
        WslRegistry snapshot;
        try
        {
            snapshot = registry();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or SecurityException)
        {
            return null;
        }

        var known = new List<WslDistribution>();
        int skipped = 0;
        foreach (var entry in snapshot.Entries)
        {
            if (entry.State is not Installed) continue;
            if (entry.Name is not string name || !IsName(name))
            {
                if (noted.Add(entry.Id)) skipped++;
                continue;
            }
            // Docker Desktop keeps these for itself.
            if (name.Equals("docker-desktop", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("docker-desktop-data", StringComparison.OrdinalIgnoreCase) ||
                known.Any(other => other.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }
            // The registry's Version value is the file layout. The flag is what selects WSL 1 or WSL 2.
            int version = entry.Flags is int flags && (flags & VersionTwoFlag) != 0 ? 2 : 1;
            known.Add(new(name, version, entry.Id.Equals(snapshot.DefaultId, StringComparison.OrdinalIgnoreCase)));
        }
        return (known.OrderByDescending(distribution => distribution.Default)
                .ThenBy(distribution => distribution.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            skipped == 0 ? "" : $"WSL: skipped {skipped} installed distribution(s) with an unsupported name.");
    }

    private HashSet<string>? Running(List<WslDistribution> known)
    {
        using var budget = new CancellationTokenSource(Budget);
        try
        {
            var output = run(ListStartInfo(executable!, runningOnly: true), budget.Token);
            var running = Match(output.Bytes, known);
            if (output.Exit == 0) return running;
            // Some WSL releases end with an error and a localized message when nothing runs. A plain list that
            // still works tells that apart from a broken WSL without reading the message.
            var all = run(ListStartInfo(executable!, runningOnly: false), budget.Token);
            return all.Exit == 0 && Match(all.Bytes, known).Count > 0 ? running : null;
        }
        catch (Exception error) when (error is Win32Exception or IOException or OperationCanceledException
            or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Keeps only the output lines that are registered names, so messages are never taken for names.</summary>
    private static HashSet<string> Match(byte[] output, List<WslDistribution> known)
    {
        var lines = Decode(output).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return known.Select(distribution => distribution.Name).Where(lines.Contains)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>wsl.exe writes UTF-16LE unless WSL_UTF8 is set, and older releases ignore the variable.</summary>
    internal static string Decode(byte[] output)
    {
        if (output is [0xFF, 0xFE, ..]) return Encoding.Unicode.GetString(output, 2, output.Length - 2);
        // Every UTF-16 line ending holds a zero byte. UTF-8 text holds none.
        if (output.Contains((byte)0)) return Encoding.Unicode.GetString(output);
        return Encoding.UTF8.GetString(output).TrimStart('\uFEFF');
    }

    internal static ProcessStartInfo ListStartInfo(string executable, bool runningOnly)
    {
        var info = new ProcessStartInfo(executable)
        {
            WorkingDirectory = Path.GetDirectoryName(executable)!,
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        info.ArgumentList.Add("--list");
        if (runningOnly) info.ArgumentList.Add("--running");
        info.ArgumentList.Add("--quiet");
        info.Environment["WSL_UTF8"] = "1";
        return info;
    }

    /// <summary>The shell gives a console program its own visible window, even when the Host has none.</summary>
    internal static ProcessStartInfo OpenStartInfo(string executable, string distribution, string? folder)
    {
        var info = new ProcessStartInfo(executable)
        {
            WorkingDirectory = Path.GetDirectoryName(executable)!,
            UseShellExecute = true
        };
        foreach (string argument in new[] { "--distribution", distribution, "--cd", folder ?? "~" })
            info.ArgumentList.Add(argument);
        return info;
    }

    internal static void StartVisible(ProcessStartInfo info) => Process.Start(info)?.Dispose();

    /// <summary>Runs a query with bounded output and stops its process tree when the time is up.</summary>
    internal static WslOutput RunBounded(ProcessStartInfo info, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var process = Process.Start(info) ?? throw new IOException("The process did not start.");
        try
        {
            process.StandardInput.Close();
            var output = ReadBounded(process.StandardOutput.BaseStream, token);
            var errors = ReadBounded(process.StandardError.BaseStream, token);
            Task.WhenAll(output, errors, process.WaitForExitAsync(token)).WaitAsync(token).GetAwaiter().GetResult();
            return new(process.ExitCode, output.GetAwaiter().GetResult());
        }
        finally
        {
            if (!process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); }
                catch (Exception error) when (error is InvalidOperationException or Win32Exception or AggregateException)
                {
                    // It exited while being stopped, or a child could not be stopped.
                }
            }
        }
    }

    private static async Task<byte[]> ReadBounded(Stream input, CancellationToken token)
    {
        using var bytes = new MemoryStream();
        var buffer = new byte[4096];
        bool overflow = false;
        // Keep draining past the limit, so the process can end instead of waiting on a full pipe.
        while (await input.ReadAsync(buffer, token).ConfigureAwait(false) is int count && count != 0)
        {
            overflow |= bytes.Length + count > MaxOutput;
            if (!overflow) bytes.Write(buffer, 0, count);
        }
        return overflow ? throw new IOException("The output exceeded the limit.") : bytes.ToArray();
    }

    [SupportedOSPlatform("windows")]
    private static WslRegistry ReadRegistry()
    {
        using var root = Registry.CurrentUser.OpenSubKey(RegistryKey);
        if (root is null) return new(null, []);
        var entries = new List<WslEntry>();
        foreach (string id in root.GetSubKeyNames())
        {
            using var entry = root.OpenSubKey(id);
            if (entry is not null)
                entries.Add(new(id, entry.GetValue("DistributionName"), entry.GetValue("State"), entry.GetValue("Flags")));
        }
        return new(root.GetValue("DefaultDistribution") as string, entries);
    }

    private static DevReply Unreadable() => new("failed", Log: "WSL: could not read the registered distributions.");

    private static string Lines(params string[] lines) =>
        string.Join(Environment.NewLine, lines.Where(line => line.Length != 0));
}

internal sealed class WslListRequest(WslDistributions wsl) : IDevRequest
{
    public string Type => "wsl_list";
    public DevPermission? Permission => WslDistributions.ReadPermission;
    public int MaxReplyBytes => WslDistributions.ListReplyBytes;
    public DevReply Respond(JsonElement root, DevSession session) => wsl.List();
}

internal sealed class WslOpenRequest(WslDistributions wsl) : IDevRequest
{
    public string Type => "wsl_open";
    public DevPermission? Permission => WslDistributions.OpenPermission;

    public bool IsValid(JsonElement root, int extraFields) =>
        extraFields == 1 && root.TryGetProperty("distribution", out var name) && name.ValueKind == JsonValueKind.String &&
        WslDistributions.IsName(name.GetString()!);

    public DevReply Respond(JsonElement root, DevSession session) =>
        wsl.Open(root.GetProperty("distribution").GetString()!, session.Projects);
}
