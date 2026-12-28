using System.Text;

namespace ShieldBreaker.Host;

/// <summary>A change that the Host kept. Added and Removed count the lines of the whole diff, also of a cut one.</summary>
internal sealed record RecordedChange(long Id, string Path, AgentChangeKind Kind, string Text, int Added,
    int Removed, bool Truncated);

/// <summary>
/// The latest file changes of one session, as the agent reported them. They stay in memory only and never reach the
/// console.
/// </summary>
internal sealed class AgentChanges
{
    internal const int MaxChanges = 50;
    internal const int MaxTotalBytes = 512 * 1024;
    internal const int MaxDiffBytes = 64 * 1024;
    internal const int MaxPathChars = 1000;

    private readonly Lock gate = new();
    private readonly Queue<(RecordedChange Change, int Bytes)> changes = new();
    private long recorded;
    private int totalBytes;

    internal void Add(AgentChange change)
    {
        string path = Middle(LogReadHandler.Clean(new string([.. change.Path.Where(c => !char.IsControl(c))])),
            MaxPathChars);
        if (path.Length == 0) return;
        string text = LogReadHandler.Clean(change.Diff).TrimEnd('\n');
        var (added, removed) = Count(text);
        string kept = Cut(text, MaxDiffBytes);
        int bytes = Encoding.UTF8.GetByteCount(kept);
        lock (gate)
        {
            changes.Enqueue((new(++recorded, path, change.Kind, kept, added, removed, kept.Length < text.Length), bytes));
            totalBytes += bytes;
            while (changes.Count > MaxChanges || totalBytes > MaxTotalBytes) totalBytes -= changes.Dequeue().Bytes;
        }
    }

    /// <summary>The kept changes, newest first. Skipped means that older ones are gone.</summary>
    internal (RecordedChange[] NewestFirst, bool Skipped) List()
    {
        lock (gate) return ([.. changes.Reverse().Select(entry => entry.Change)], recorded > changes.Count);
    }

    internal RecordedChange? Find(long id)
    {
        lock (gate) return changes.FirstOrDefault(entry => entry.Change.Id == id).Change;
    }

    /// <summary>Shortens in the middle, so that the file name at the end of a path stays.</summary>
    internal static string Middle(string text, int limit)
    {
        if (text.Length <= limit) return text;
        int head = (limit - 1) / 3, tail = limit - 1 - head;
        // A part never ends between the two halves of a character.
        if (char.IsHighSurrogate(text[head - 1])) head--;
        if (char.IsLowSurrogate(text[^tail])) tail--;
        return string.Concat(text.AsSpan(0, head), "…", text.AsSpan(text.Length - tail));
    }

    private static (int Added, int Removed) Count(string text)
    {
        int added = 0, removed = 0;
        for (int start = 0; start < text.Length;)
        {
            if (text[start] == '+') added++;
            else if (text[start] == '-') removed++;
            int end = text.IndexOf('\n', start);
            start = end < 0 ? text.Length : end + 1;
        }
        return (added, removed);
    }

    /// <summary>Keeps the whole lines from the start that fit.</summary>
    internal static string Cut(string text, int maxBytes)
    {
        if (Encoding.UTF8.GetByteCount(text) <= maxBytes) return text;
        int bytes = 0, end = 0;
        while (end < text.Length)
        {
            int newline = text.IndexOf('\n', end);
            int next = newline < 0 ? text.Length : newline + 1;
            bytes += Encoding.UTF8.GetByteCount(text.AsSpan(end, next - end));
            if (bytes > maxBytes) break;
            end = next;
        }
        return text[..end].TrimEnd('\n');
    }
}
