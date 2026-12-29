using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace ShieldBreaker.Host;

internal sealed record GitSummary(string? Branch, bool Initial, int Staged, int Modified, int Untracked, int Conflicts);
internal sealed record GitResult(string Status, GitSummary? Summary = null);

/// <summary>What one Git command printed. Cut means that it printed more than was read.</summary>
internal sealed record GitOutput(int Exit, string Text, bool Cut);

internal sealed class GitStatus(string? executable, TimeSpan? timeLimit = null)
{
    private const int MaxOutput = 512 * 1024;
    // The session waits for the answer, so a slow Git fails instead of holding it.
    internal static readonly TimeSpan DefaultTimeLimit = TimeSpan.FromSeconds(2);
    private readonly TimeSpan limit = timeLimit ?? DefaultTimeLimit;

    internal static GitStatus FromPath() => new(FindExecutable(Environment.GetEnvironmentVariable("PATH")));

    internal static string? FindExecutable(string? path)
    {
        foreach (string entry in (path ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string directory = entry.Trim().Trim('"');
            if (!Path.IsPathFullyQualified(directory) || !Path.Exists(directory)) continue;
            string candidate = Path.Combine(directory, OperatingSystem.IsWindows() ? "git.exe" : "git");
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    internal GitResult Read(Workspace workspace)
    {
        if (executable is null) return new("git_unavailable");
        string gitDirectory = Path.Combine(workspace.Path, ".git");
        if (!Path.Exists(gitDirectory)) return new("not_repository");
        using var budget = new CancellationTokenSource(limit);
        try
        {
            if (Prepare(executable, workspace.Path, budget.Token) is not { } lineEndings) return new("failed");
            var status = Run(executable, workspace.Path, budget.Token, [.. lineEndings, "status", "--porcelain=v2",
                "--branch", "-z", "--untracked-files=normal", "--ignore-submodules=all", "--no-ahead-behind"]);
            return status is { Exit: 0, Cut: false } && Parse(status.Text) is { } summary
                ? new("ok", summary) : new("failed");
        }
        catch (Exception error) when (error is Win32Exception or IOException or OperationCanceledException or InvalidOperationException)
        {
            return new("failed");
        }
    }

    internal static GitSummary? Parse(string output)
    {
        if (!output.EndsWith('\0')) return null;
        string? head = null;
        bool initial = false, oid = false;
        int staged = 0, modified = 0, untracked = 0, conflicts = 0;
        var fields = output.Split('\0');
        for (int i = 0; i < fields.Length - 1; i++)
        {
            string entry = fields[i];
            if (entry.StartsWith("# branch.head ", StringComparison.Ordinal)) head = entry[14..];
            else if (entry.StartsWith("# branch.oid ", StringComparison.Ordinal))
            {
                oid = true;
                initial = entry == "# branch.oid (initial)";
            }
            else if (entry.StartsWith("? ", StringComparison.Ordinal)) untracked++;
            else if (entry.StartsWith("u ", StringComparison.Ordinal)) conflicts++;
            else if (entry is [var kind, ' ', var x, var y, ' ', ..] && kind is '1' or '2')
            {
                if (x != '.') staged++;
                if (y != '.') modified++;
                if (kind == '2' && ++i >= fields.Length - 1) return null;
            }
            else if (!entry.StartsWith("# ", StringComparison.Ordinal)) return null;
        }
        if (!oid || head is null || head.Length is < 1 or > 128 || head.Any(char.IsControl)) return null;
        // Git allows direction marks in a branch name. The escapes are longer, so keep the tablet's limit.
        head = LogReadHandler.Clean(head);
        if (head.Length > 128) head = AgentChanges.Middle(head, 128);
        return new(head == "(detached)" ? null : head, initial, staged, modified, untracked, conflicts);
    }

    /// <summary>
    /// Returns the options that every reading command needs, or null when the repository must not be read: a clean or
    /// process filter from its settings would start an external command.
    /// </summary>
    internal static string[]? Prepare(string git, string workspace, CancellationToken token)
    {
        var filters = Run(git, workspace, token,
            "config", "--includes", "--name-only", "--get-regexp", @"^filter\..*\.(clean|process)$");
        if (filters.Exit != 1 || filters.Text.Length != 0) return null;
        // The only setting taken from the owner's own Git. Without it, each line of a file that Git checked out with
        // Windows line endings counts as changed.
        var info = StartInfo(git, workspace, ["config", "--get", "core.autocrlf"]);
        info.Environment.Remove("GIT_CONFIG_NOSYSTEM");
        info.Environment.Remove("GIT_CONFIG_GLOBAL");
        string value = Run(info, token).Text.Trim().ToLowerInvariant();
        return value is "true" or "input" ? ["-c", $"core.autocrlf={value}"] : [];
    }

    internal static ProcessStartInfo StartInfo(string git, string workspace, string[] command)
    {
        var info = new ProcessStartInfo(git)
        {
            WorkingDirectory = Path.GetDirectoryName(git)!,
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var key in info.Environment.Keys.Where(key => key.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase)).ToArray())
            info.Environment.Remove(key);
        info.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        info.Environment["GIT_TERMINAL_PROMPT"] = "0";
        info.Environment["GIT_NO_LAZY_FETCH"] = "1";
        info.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        info.Environment["GIT_CONFIG_GLOBAL"] = OperatingSystem.IsWindows() ? "NUL" : "/dev/null";
        foreach (var argument in new[]
        {
            "--no-pager", "--literal-pathspecs", "-C", workspace, $"--git-dir={Path.Combine(workspace, ".git")}", $"--work-tree={workspace}",
            "-c", "core.fsmonitor=false", "-c", "core.untrackedCache=false", "-c",
            OperatingSystem.IsWindows() ? "core.hooksPath=NUL" : "core.hooksPath=/dev/null"
        }.Concat(command)) info.ArgumentList.Add(argument);
        return info;
    }

    internal static GitOutput Run(string git, string workspace, CancellationToken token, params string[] command) =>
        Run(StartInfo(git, workspace, command), token);

    private static GitOutput Run(ProcessStartInfo info, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var process = Process.Start(info) ?? throw new IOException("Git did not start.");
        process.StandardInput.Close();
        try
        {
            var stderr = ReadBounded(process.StandardError, token);
            var (text, cut) = ReadBounded(process.StandardOutput, token).WaitAsync(token).GetAwaiter().GetResult();
            // The rest of a longer output is not needed, so Git is stopped below.
            if (cut) return new(0, text, true);
            Task.WhenAll(stderr, process.WaitForExitAsync(token)).WaitAsync(token).GetAwaiter().GetResult();
            return new(process.ExitCode, text, false);
        }
        finally
        {
            if (!process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) { /* Git exited while being stopped. */ }
            }
        }
    }

    private static async Task<(string Text, bool Cut)> ReadBounded(StreamReader input, CancellationToken token)
    {
        var text = new StringBuilder();
        var buffer = new char[4096];
        while (await input.ReadAsync(buffer, token).ConfigureAwait(false) is int count && count != 0)
        {
            text.Append(buffer, 0, Math.Min(count, MaxOutput - text.Length));
            if (text.Length == MaxOutput) return (text.ToString(), true);
        }
        return (text.ToString(), false);
    }
}
