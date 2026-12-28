using System.Text.Json;

namespace ShieldBreaker.Host;

/// <summary>
/// Writes everything that an approval of Codex would allow. A request with anything that the Host can't show is
/// refused.
/// </summary>
internal static class CodexApproval
{
    private const string Unknown = "It asks for something that the Host can't show.";
    private const string Reason = "Agent's reason (text of the agent, not a part of the ";

    // Every field that the Host knows. Another one with a value could allow more than the tablet shows. The proposed
    // amendments are never accepted.
    private static readonly string[] CommandFields =
    [
        "additionalPermissions", "approvalId", "availableDecisions", "command", "commandActions", "cwd",
        "environmentId", "itemId", "kind", "networkApprovalContext", "proposedExecpolicyAmendment",
        "proposedNetworkPolicyAmendments", "reason", "startedAtMs", "threadId", "turnId"
    ];

    private static readonly string[] FileFields =
        ["grantRoot", "itemId", "reason", "startedAtMs", "threadId", "turnId"];

    /// <summary>The detail is empty when the request names neither a command nor a network host.</summary>
    internal static (string Detail, string? Refusal) Command(JsonElement parameters, string folder)
    {
        if (!Only(parameters, CommandFields) || !Texts(parameters, "command", "cwd", "environmentId", "kind", "reason"))
            return ("", Unknown);
        // Input for a running terminal and other kinds are not commands that the Host can show.
        if (CodexWire.Text(parameters, "kind") is { } kind && kind != "command") return ("", Unknown);
        if (Value(parameters, "availableDecisions") is { } offered && (offered.ValueKind != JsonValueKind.Array ||
            !offered.EnumerateArray().Any(item => item.ValueKind == JsonValueKind.String && item.ValueEquals("accept"))))
            return ("", Unknown);

        string? network = null;
        if (Value(parameters, "networkApprovalContext") is { } context)
        {
            if (!Only(context, "host", "protocol") || CodexWire.Text(context, "host") is not { } host ||
                CodexWire.Text(context, "protocol") is not { } protocol) return ("", Unknown);
            network = $"host {host}\nprotocol {protocol}";
        }
        var extra = Value(parameters, "additionalPermissions");
        if (extra is { ValueKind: not JsonValueKind.Object }) return ("", Unknown);

        string? command = CodexWire.Text(parameters, "command");
        if (command is null && network is null) return ("", null);
        string? cwd = CodexWire.Text(parameters, "cwd");
        string? environment = CodexWire.Text(parameters, "environmentId");
        string? reason = CodexWire.Text(parameters, "reason");
        return (AgentApprovalText.Join(
            command is null ? null : AgentApprovalText.Block("Command", command),
            cwd is null || Same(cwd, folder) ? null : AgentApprovalText.Block("Folder", cwd),
            environment is null ? null : AgentApprovalText.Block("Environment", environment),
            network is null ? null : AgentApprovalText.Block("Network access", network),
            // Shown as Codex describes them, so that no part of them is left out.
            extra is { } permissions ? AgentApprovalText.Json("Extra permissions", permissions) : null,
            reason is null ? null : AgentApprovalText.Block(Reason + "command)", reason)), null);
    }

    /// <summary>A file request names no files itself. The change is what <see cref="Changes"/> wrote for its item.</summary>
    internal static (string Detail, string? Refusal) Files(JsonElement parameters, string? change)
    {
        if (!Only(parameters, FileFields) || !Texts(parameters, "grantRoot", "reason")) return ("", Unknown);
        if (change is null) return ("", "The Host doesn't know which files would change.");
        // It would allow more than this one change.
        if (CodexWire.Text(parameters, "grantRoot") is not null)
            return ("", "It also asks to write in a folder until the session ends.");
        string? reason = CodexWire.Text(parameters, "reason");
        return (AgentApprovalText.Join(change,
            reason is null ? null : AgentApprovalText.Block(Reason + "change)", reason)), null);
    }

    /// <summary>The paths and diffs of a file change, or null when a part of it can't be shown.</summary>
    internal static string? Changes(JsonElement changes, string folder)
    {
        if (changes.ValueKind != JsonValueKind.Array || changes.GetArrayLength() == 0) return null;
        var shown = new List<string>();
        foreach (var change in changes.EnumerateArray())
        {
            if (!Only(change, "diff", "kind", "path") || CodexWire.Text(change, "path") is not { } path ||
                CodexWire.Field(change, "diff") is not { ValueKind: JsonValueKind.String } diff ||
                CodexWire.Field(change, "kind") is not { } kind || !Only(kind, "type", "move_path") ||
                !Texts(kind, "move_path")) return null;
            string? label = CodexWire.Text(kind, "type") switch
            {
                "add" => "Add file",
                "delete" => "Delete file",
                "update" => "Change file",
                _ => null
            };
            if (label is null) return null;
            shown.Add(AgentApprovalText.Block(label, AgentApprovalText.ShortPath(folder, path)));
            if (CodexWire.Text(kind, "move_path") is { } moved)
                shown.Add(AgentApprovalText.Block("Move it to", AgentApprovalText.ShortPath(folder, moved)));
            shown.Add(AgentApprovalText.FileText("Diff", diff.GetString()!));
        }
        return AgentApprovalText.Join(shown);
    }

    /// <summary>A field that is there and not null.</summary>
    private static JsonElement? Value(JsonElement element, string name) =>
        CodexWire.Field(element, name) is { ValueKind: not JsonValueKind.Null } value ? value : null;

    private static bool Only(JsonElement element, params string[] known) =>
        element.ValueKind == JsonValueKind.Object && element.EnumerateObject()
            .All(field => field.Value.ValueKind == JsonValueKind.Null || known.Contains(field.Name));

    private static bool Texts(JsonElement element, params string[] names) =>
        names.All(name => Value(element, name) is null or { ValueKind: JsonValueKind.String });

    private static bool Same(string folder, string other)
    {
        static string Plain(string path) => Path.TrimEndingDirectorySeparator(path.Replace('/', '\\'));
        return string.Equals(Plain(folder), Plain(other), StringComparison.OrdinalIgnoreCase);
    }
}
