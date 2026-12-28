using System.Text.Json;

namespace ShieldBreaker.Host;

/// <summary>
/// Writes everything that a tool of Claude Code would do. The editing tools show their path and texts as lines. Every
/// other tool, and an editing tool with anything unexpected, shows its whole input.
/// </summary>
internal static class ClaudeApproval
{
    /// <summary>Empty when the input is not an object, so the request is refused.</summary>
    internal static string Detail(string tool, JsonElement input, string? target, string folder)
    {
        if (input.ValueKind != JsonValueKind.Object) return "";
        if (Change(tool, input, folder) is { } change) return change;
        string? reason = tool is "Bash" or "PowerShell" ? Text(input, "description") : null;
        return AgentApprovalText.Join(
            AgentApprovalText.Block("Tool", tool),
            target is null ? null : AgentApprovalText.Block("Target", target),
            AgentApprovalText.Json("Input", input),
            string.IsNullOrEmpty(reason) ? null
                : AgentApprovalText.Block("Agent's reason (text of the agent, not a part of the command)", reason));
    }

    private static string? Change(string tool, JsonElement input, string folder)
    {
        if (Text(input, "file_path") is not { Length: > 0 } path) return null;
        string? body = null;
        switch (tool)
        {
            case "Write" when Only(input, "file_path", "content") && Text(input, "content") is { } content:
                body = AgentApprovalText.FileText("New content of the whole file", content, "+ ");
                break;
            case "Edit" when Only(input, "file_path", "old_string", "new_string", "replace_all"):
                body = Replacement(input);
                break;
            case "MultiEdit" when Only(input, "file_path", "edits") &&
                input.TryGetProperty("edits", out var edits) && edits.ValueKind == JsonValueKind.Array &&
                edits.GetArrayLength() > 0:
                var parts = edits.EnumerateArray()
                    .Select(edit => Only(edit, "old_string", "new_string", "replace_all") ? Replacement(edit) : null)
                    .ToArray();
                if (parts.All(part => part is not null))
                    body = AgentApprovalText.Join(parts.Select((part, index) =>
                        $"Change {index + 1} of {parts.Length}:\n{part}"));
                break;
        }
        return body is null ? null : AgentApprovalText.Join(AgentApprovalText.Block("Tool", tool),
            AgentApprovalText.Block("File", AgentApprovalText.ShortPath(folder, path)), body);
    }

    private static string? Replacement(JsonElement edit)
    {
        if (Text(edit, "old_string") is not { } old || Text(edit, "new_string") is not { } replacement) return null;
        bool every = false;
        if (edit.TryGetProperty("replace_all", out var all))
        {
            if (all.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return null;
            every = all.ValueKind == JsonValueKind.True;
        }
        return AgentApprovalText.Join(
            every ? "Every occurrence is replaced." : null,
            AgentApprovalText.FileText("Old text", old, "- "),
            AgentApprovalText.FileText("New text", replacement, "+ "));
    }

    /// <summary>An object with no other field and none twice.</summary>
    private static bool Only(JsonElement element, params string[] known)
    {
        if (element.ValueKind != JsonValueKind.Object) return false;
        var names = element.EnumerateObject().Select(field => field.Name).ToArray();
        return names.All(known.Contains) && names.Distinct(StringComparer.Ordinal).Count() == names.Length;
    }

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var field) &&
        field.ValueKind == JsonValueKind.String ? field.GetString() : null;
}
