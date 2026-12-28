using System.Text.RegularExpressions;

namespace ShieldBreaker.Host;

/// <summary>
/// Writes the diff of a change from what an agent reports. An added line starts with +, a removed one with -, an
/// unchanged one with a space and the start of a part with @@.
/// </summary>
internal static partial class AgentDiff
{
    /// <summary>Every line of a file's content, with the same sign.</summary>
    internal static string Lines(string content, char sign) => Join(Split(content).Select(line => sign + line));

    /// <summary>
    /// The change of one text into another. Lines that both texts start or end with stay as unchanged ones.
    /// </summary>
    internal static string Replacement(string before, string after)
    {
        string[] old = Split(before), now = Split(after);
        int head = 0;
        while (head < old.Length && head < now.Length && old[head] == now[head]) head++;
        int tail = 0;
        while (tail < old.Length - head && tail < now.Length - head && old[^(tail + 1)] == now[^(tail + 1)]) tail++;
        return Join(old[..head].Select(line => ' ' + line)
            .Concat(old[head..^tail].Select(line => '-' + line))
            .Concat(now[head..^tail].Select(line => '+' + line))
            .Concat(old[^tail..].Select(line => ' ' + line)));
    }

    /// <summary>
    /// Codex sends a unified diff for an updated file, with the new path at the end when it moved. For an added or
    /// deleted file it sends the content alone, which then gets its signs here.
    /// </summary>
    internal static string FromCodex(AgentChangeKind kind, string diff, string? movedTo)
    {
        if (movedTo is not null && diff.LastIndexOf("\n\nMoved to: ", StringComparison.Ordinal) is var end and >= 0)
            diff = diff[..end];
        string unified = WithoutFileNames(diff);
        return kind switch
        {
            AgentChangeKind.Added => AddedFile().IsMatch(unified) ? unified : Lines(diff, '+'),
            AgentChangeKind.Deleted => DeletedFile().IsMatch(unified) ? unified : Lines(diff, '-'),
            _ => unified
        };
    }

    // Only the header of a whole file counts, so that content which looks like a diff keeps its signs.
    [GeneratedRegex(@"\A@@ -0,0 \+[0-9]+(,[0-9]+)? @@")]
    private static partial Regex AddedFile();

    [GeneratedRegex(@"\A@@ -[0-9]+(,[0-9]+)? \+0,0 @@")]
    private static partial Regex DeletedFile();

    /// <summary>Drops the lines that name the files before the first part. They can hold full paths.</summary>
    private static string WithoutFileNames(string diff)
    {
        if (!diff.StartsWith("--- ", StringComparison.Ordinal) &&
            !diff.StartsWith("diff --git ", StringComparison.Ordinal)) return diff;
        int first = diff.IndexOf("\n@@", StringComparison.Ordinal);
        return first < 0 ? diff : diff[(first + 1)..];
    }

    private static string[] Split(string text) =>
        text.Length == 0 ? [] : (text.EndsWith('\n') ? text[..^1] : text).Split('\n');

    private static string Join(IEnumerable<string> lines) => string.Join('\n', lines);
}
