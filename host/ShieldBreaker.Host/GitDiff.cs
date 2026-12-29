using System.ComponentModel;

namespace ShieldBreaker.Host;

/// <summary>A tracked file with staged or unstaged changes. Binary files have no line counts.</summary>
internal sealed record GitChange(string Path, bool Staged, string Kind, int Added, int Removed, bool Binary);

/// <summary>Skipped means that the list leaves changes out.</summary>
internal sealed record GitChangeList(string Status, IReadOnlyList<GitChange> Changes, bool Skipped = false);

/// <summary>Truncated means that only the start of the diff is here.</summary>
internal sealed record GitText(string Status, string Text = "", bool Truncated = false);

internal interface IGitChanges
{
    GitChangeList List(Workspace workspace);
    GitText Read(Workspace workspace, GitChange change);
}

/// <summary>
/// Reads the uncommitted changes of tracked files with the same bounded, read-only Git commands as the status.
/// Conflicts, submodules, symbolic links and untracked files are left out.
/// </summary>
internal sealed class GitDiff(string? executable, TimeSpan? timeLimit = null) : IGitChanges
{
    internal const int MaxChanges = 200;

    // External programs that a repository may name for its diffs stay off.
    private static readonly string[] Options =
        ["--no-color", "--no-ext-diff", "--no-textconv", "--no-renames", "--ignore-submodules=all"];

    private readonly TimeSpan limit = timeLimit ?? GitStatus.DefaultTimeLimit;

    internal static GitDiff FromPath() =>
        new(GitStatus.FindExecutable(Environment.GetEnvironmentVariable("PATH")));

    public GitChangeList List(Workspace workspace)
    {
        if (executable is null) return new("git_unavailable", []);
        if (!Path.Exists(Path.Combine(workspace.Path, ".git"))) return new("not_repository", []);
        var changes = new List<GitChange>();
        string? failure = Run(workspace, (git, lineEndings, token) =>
        {
            foreach (bool staged in new[] { true, false })
            {
                var output = GitStatus.Run(git, workspace.Path, token,
                    [.. lineEndings, "diff", .. Scope(staged), .. Options, "--raw", "--numstat", "-z"]);
                if (output is not { Exit: 0, Cut: false } || Parse(output.Text, staged) is not { } parsed) return false;
                changes.AddRange(parsed);
            }
            return true;
        });
        return failure is not null ? new(failure, []) : new("ok", [.. changes.Take(MaxChanges)], changes.Count > MaxChanges);
    }

    public GitText Read(Workspace workspace, GitChange change)
    {
        if (executable is null) return new("git_unavailable");
        if (!Path.Exists(Path.Combine(workspace.Path, ".git"))) return new("not_repository");
        GitText result = new("failed");
        string? failure = Run(workspace, (git, lineEndings, token) =>
        {
            var output = GitStatus.Run(git, workspace.Path, token,
                [.. lineEndings, "diff", .. Scope(change.Staged), .. Options, "--unified=3", "--", change.Path]);
            if (output.Exit != 0) return false;
            string text = LogReadHandler.Clean(Hunks(output.Text)).TrimEnd('\n');
            string kept = AgentChanges.Cut(text, AgentChanges.MaxDiffBytes);
            result = new("ok", kept, output.Cut || kept.Length < text.Length);
            return true;
        });
        return failure is not null ? new(failure) : result;
    }

    private string? Run(Workspace workspace, Func<string, string[], CancellationToken, bool> read)
    {
        using var budget = new CancellationTokenSource(limit);
        try
        {
            return GitStatus.Prepare(executable!, workspace.Path, budget.Token) is { } lineEndings &&
                read(executable!, lineEndings, budget.Token) ? null : "failed";
        }
        catch (Exception error) when (error is Win32Exception or IOException or OperationCanceledException
            or InvalidOperationException)
        {
            return "failed";
        }
    }

    private static string[] Scope(bool staged) => staged ? ["--cached"] : [];

    /// <summary>Drops the headers of the file, which hold paths and modes. The hunks start with @@.</summary>
    private static string Hunks(string diff)
    {
        if (diff.StartsWith("@@", StringComparison.Ordinal)) return diff;
        int start = diff.IndexOf("\n@@", StringComparison.Ordinal);
        return start < 0 ? "" : diff[(start + 1)..];
    }

    /// <summary>
    /// Reads the raw records, ":old-mode new-mode old-id new-id kind" and the path, and then the line counts of the
    /// same paths. Returns null for anything else.
    /// </summary>
    internal static List<GitChange>? Parse(string output, bool staged)
    {
        if (output.Length == 0) return [];
        if (output[^1] != '\0') return null;
        var fields = output[..^1].Split('\0');
        var kinds = new Dictionary<string, string?>(StringComparer.Ordinal);
        var counts = new List<GitChange>();
        for (int i = 0; i < fields.Length; i++)
        {
            if (fields[i].StartsWith(':'))
            {
                var parts = fields[i][1..].Split(' ');
                if (parts.Length != 5 || ++i == fields.Length) return null;
                string? kind = parts[4] switch { "A" => "added", "M" => "modified", "D" => "deleted", _ => null };
                // A link or a submodule has no lines of its own, and a conflict has more than two sides.
                bool regular = parts.Take(2).All(mode => mode is "000000" or "100644" or "100755");
                kinds[fields[i]] = regular && kinds.GetValueOrDefault(fields[i], kind) is not null ? kind : null;
                continue;
            }
            var numbers = fields[i].Split('\t', 3);
            if (numbers.Length != 3 || !kinds.TryGetValue(numbers[2], out var known)) return null;
            bool binary = numbers[0] == "-" && numbers[1] == "-";
            int added = 0, removed = 0;
            if (!binary && (!int.TryParse(numbers[0], out added) || !int.TryParse(numbers[1], out removed))) return null;
            if (known is not null) counts.Add(new(numbers[2], staged, known, added, removed, binary));
        }
        return counts;
    }
}
