using System.Text.Json;

namespace ShieldBreaker.Host;

/// <summary>
/// The edits that Claude Code asked for and whose results have not arrived. An edit becomes a change only when its
/// tool succeeds. The diff comes from the input of the tool, so it has no line numbers. The disk is never read.
/// </summary>
internal sealed class ClaudeEdits(Func<string, string> relative)
{
    internal const int MaxWaiting = 32;
    internal const int MaxDiffChars = 256 * 1024;

    private readonly Lock gate = new();
    private readonly OrderedDictionary<string, AgentChange> waiting = new(StringComparer.Ordinal);

    /// <summary>Keeps the change of an edit tool until its result. Other tools are ignored.</summary>
    internal void Asked(JsonElement toolUse)
    {
        if (Text(toolUse, "id") is not { } id ||
            Change(Text(toolUse, "name"), Field(toolUse, "input")) is not { } change) return;
        lock (gate)
        {
            waiting[id] = change;
            if (waiting.Count > MaxWaiting) waiting.RemoveAt(0);
        }
    }

    /// <summary>The changes of the tool results in a user message that did not fail.</summary>
    internal IReadOnlyList<AgentChange> Returned(JsonElement message)
    {
        var applied = new List<AgentChange>();
        var content = Field(Field(message, "message"), "content");
        if (content.ValueKind != JsonValueKind.Array) return applied;
        lock (gate)
            foreach (var block in content.EnumerateArray())
                if (Text(block, "type") == "tool_result" && Text(block, "tool_use_id") is { } id &&
                    waiting.Remove(id, out var change) && Field(block, "is_error").ValueKind != JsonValueKind.True)
                    applied.Add(change);
        return applied;
    }

    internal void Clear()
    {
        lock (gate) waiting.Clear();
    }

    private AgentChange? Change(string? tool, JsonElement input)
    {
        if (Text(input, "file_path") is not { Length: > 0 } path) return null;
        string? diff = tool switch
        {
            "Edit" => Replaced(input),
            "MultiEdit" => Replaced(Field(input, "edits"), Replaced),
            // Whether the file existed is not known, so it counts as modified.
            "Write" => Text(input, "content") is { } content ? AgentDiff.Lines(content, '+') : null,
            _ => null
        };
        if (diff is null) return null;
        // Far longer than the Host keeps, so the Host still cuts after a whole line and marks the change as cut.
        if (diff.Length > MaxDiffChars) diff = diff[..MaxDiffChars];
        return new(relative(path), AgentChangeKind.Modified, diff);
    }

    private static string? Replaced(JsonElement edit)
    {
        if (Text(edit, "old_string") is not { } before || Text(edit, "new_string") is not { } after) return null;
        string header = Field(edit, "replace_all").ValueKind == JsonValueKind.True ? "@@ every occurrence @@" : "@@";
        return $"{header}\n{AgentDiff.Replacement(before, after)}";
    }

    private static string? Replaced(JsonElement edits, Func<JsonElement, string?> replaced)
    {
        if (edits.ValueKind != JsonValueKind.Array) return null;
        var parts = edits.EnumerateArray().Select(replaced).OfType<string>().ToArray();
        return parts.Length == 0 ? null : string.Join('\n', parts);
    }

    private static JsonElement Field(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var field) ? field : default;

    private static string? Text(JsonElement element, string name) =>
        Field(element, name) is { ValueKind: JsonValueKind.String } field ? field.GetString() : null;
}
