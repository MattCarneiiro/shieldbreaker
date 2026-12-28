using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ShieldBreaker.Host;

/// <summary>Lists the files that one session changed in the selected project, newest first, without their diffs.</summary>
internal sealed partial class AgentChangesHandler(AgentHub hub) : IDevRequest
{
    internal const int ReplyBytes = 8 * 1024;
    internal const int ListedPathChars = 120;

    public string Type => "agent_changes";
    public DevPermission? Permission => AgentPermissions.Read;
    public int MaxReplyBytes => ReplyBytes;

    [GeneratedRegex(@"\A[1-9][0-9]{0,17}\z")]
    private static partial Regex SessionNumber();

    public bool IsValid(JsonElement root, int extraFields) =>
        extraFields == 1 && root.TryGetProperty("session", out var session) &&
        session.ValueKind == JsonValueKind.String && SessionNumber().IsMatch(session.GetString()!);

    public DevReply Respond(JsonElement root, DevSession session)
    {
        if (session.Projects.Current() is not { } project) return new("no_project");
        long number = long.Parse(root.GetProperty("session").GetString()!, CultureInfo.InvariantCulture);
        if (hub.Find(number, project.Name) is not { } target) return new("gone");
        var (changes, skipped) = target.Changes.List();

        DevReply Build(RecordedChange[] kept) => new("ok", new
        {
            agent = target.Agent.Name,
            changes = kept.Select(change => new
            {
                id = change.Id,
                path = AgentChanges.Middle(change.Path, ListedPathChars),
                kind = Name(change.Kind),
                added = change.Added,
                removed = change.Removed,
                truncated = change.Truncated
            }).ToArray(),
            skipped = skipped || kept.Length < changes.Length
        });

        return Build(DevRequests.Fit(Type, changes, ReplyBytes, Build));
    }

    internal static string Name(AgentChangeKind kind) => kind.ToString().ToLowerInvariant();
}

/// <summary>
/// Sends the diff of one change, one part per request. The tablet keeps the position, and the Host keeps nothing per
/// connection. The path and the diff never reach the console.
/// </summary>
internal sealed partial class AgentChangeHandler(AgentHub hub) : IDevRequest
{
    internal const int ReplyBytes = 16 * 1024;

    // Room for the names, the numbers and the envelope of the reply.
    internal const int EnvelopeBytes = 256;

    public string Type => "agent_change";
    public DevPermission? Permission => AgentPermissions.Read;
    public int MaxReplyBytes => ReplyBytes;

    // Session, change and position in the text.
    [GeneratedRegex(@"\A([1-9][0-9]{0,17}):([1-9][0-9]{0,17}):(0|[1-9][0-9]{0,17})\z")]
    private static partial Regex Change();

    public bool IsValid(JsonElement root, int extraFields) =>
        extraFields == 1 && root.TryGetProperty("change", out var change) && change.ValueKind == JsonValueKind.String &&
        Change().IsMatch(change.GetString()!);

    public DevReply Respond(JsonElement root, DevSession session)
    {
        if (session.Projects.Current() is not { } project) return new("no_project");
        long[] numbers = [.. root.GetProperty("change").GetString()!.Split(':')
            .Select(part => long.Parse(part, CultureInfo.InvariantCulture))];
        if (hub.Find(numbers[0], project.Name) is not { } target ||
            target.Changes.Find(numbers[1]) is not { } change || numbers[2] > change.Text.Length) return new("gone");
        int start = (int)numbers[2];
        int end = PartEnd(change.Text, start, ReplyBytes - EnvelopeBytes - Bytes(change.Path));
        return new("ok", new
        {
            path = change.Path,
            kind = AgentChangesHandler.Name(change.Kind),
            text = change.Text[start..end],
            next = end < change.Text.Length ? end : (int?)null,
            truncated = change.Truncated
        }, start == 0 ? $"Tablet {Type}: showing a change of {target.Agent.Name} in {project.Name}." : "");
    }

    /// <summary>The length of a text as JSON, without its quotes. Some characters need up to six bytes.</summary>
    internal static int Bytes(string text) =>
        JsonSerializer.SerializeToUtf8Bytes(text, ProbeProtocol.DisplayReplyOptions).Length - 2;

    /// <summary>
    /// A part holds as many whole lines as fit. Only a line that is longer than a part by itself is divided, never
    /// between the two halves of a character.
    /// </summary>
    internal static int PartEnd(string text, int start, int budget)
    {
        int end = start, used = 0, first = 0;
        while (end < text.Length)
        {
            int newline = text.IndexOf('\n', end);
            int next = newline < 0 ? text.Length : newline + 1;
            if (first == 0) first = next - start;
            used += Bytes(text[end..next]);
            if (used > budget) break;
            end = next;
        }
        if (end > start || start >= text.Length) return end;
        for (int length = Math.Min(first, budget); ; length /= 2)
        {
            if (length < first && char.IsHighSurrogate(text[start + length - 1])) length--;
            if (Bytes(text.Substring(start, length)) <= budget) return start + length;
        }
    }
}
