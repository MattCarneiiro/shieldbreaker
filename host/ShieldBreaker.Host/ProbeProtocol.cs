using System.Text.Json;
using System.Text.Encodings.Web;

namespace ShieldBreaker.Host;

internal readonly record struct HostSnapshot(bool Wifi, long UptimeSeconds);

internal sealed class ProbeProtocol(ActionRegistry? actions = null, Func<string?>? activeProfile = null,
    Func<Workspace, GitResult>? gitStatus = null, DevRequests? dev = null)
{
    internal const int MaxBytes = 1024;
    private const int MaxDevices = 64;
    // Not thread safe. One session at a time uses it, or the sequential loop of the unpaired diagnostic. No
    // persistent trust state.
    private readonly Dictionary<Guid, int> devices = new();
    internal const int MaxActionRequests = 4096;
    private readonly HashSet<Guid> requests = new();
    // The same IDs, oldest first.
    private readonly Queue<Guid> requestOrder = new();
    internal sealed record Reply(byte[] Body, string LogMessage, bool KeepOpen = false);
    private static readonly JsonDocumentOptions Options = new()
    {
        AllowDuplicateProperties = false,
        MaxDepth = 1
    };
    // Project labels are validated text in a binary-framed stream. UTF-8 keeps eight Unicode labels within one frame.
    internal static readonly JsonSerializerOptions DisplayReplyOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    internal Reply? Respond(ReadOnlyMemory<byte> message, bool allowIdentify = true,
        bool authenticated = false, HostSnapshot? session = null, ProjectSelection? projects = null)
    {
        if (message.Length is < 1 or > MaxBytes) return null;
        try
        {
            using var document = JsonDocument.Parse(message, Options);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("version", out var version) ||
                version.ValueKind != JsonValueKind.Number || version.GetRawText() != "1" ||
                !root.TryGetProperty("type", out var type) ||
                type.ValueKind != JsonValueKind.String ||
                !TryReadId(root, "requestId", out var requestId))
            {
                return null;
            }

            int fields = root.EnumerateObject().Count();
            if (authenticated && fields == 3 && type.ValueEquals("heartbeat"))
            {
                return new Reply(
                    JsonSerializer.SerializeToUtf8Bytes(new { version = 1, type = "heartbeat_ack", requestId }),
                    session.HasValue ? string.Empty : "Paired session opened.", KeepOpen: true);
            }
            if (session is { } snapshot)
            {
                if (!authenticated) return null;
                if (type.ValueEquals("git_status"))
                {
                    if (fields != 3 || projects is null || gitStatus is null) return null;
                    var project = projects.Current();
                    var result = project is null ? new GitResult("no_project") : gitStatus(project);
                    byte[] response = result.Status == "ok" && project is not null && result.Summary is { } summary
                        ? JsonSerializer.SerializeToUtf8Bytes(new
                        {
                            version = 1, type = "git_status_ack", requestId, status = result.Status,
                            project = project.Name, branch = summary.Branch, initial = summary.Initial,
                            staged = summary.Staged, modified = summary.Modified,
                            untracked = summary.Untracked, conflicts = summary.Conflicts
                        }, DisplayReplyOptions)
                        : JsonSerializer.SerializeToUtf8Bytes(new { version = 1, type = "git_status_ack", requestId, status = result.Status });
                    // The tablet drops the session for a longer frame, so an unusually long name is a failure.
                    if (response.Length > MaxBytes)
                        response = JsonSerializer.SerializeToUtf8Bytes(new { version = 1, type = "git_status_ack", requestId, status = "failed" });
                    return new Reply(response, string.Empty, KeepOpen: true);
                }
                if (type.ValueEquals("projects"))
                {
                    if (projects is null) return null;
                    bool change = root.TryGetProperty("project", out var project);
                    if (fields != (change ? 4 : 3)) return null;
                    string? name = null;
                    if (change && project.ValueKind != JsonValueKind.Null)
                    {
                        if (project.ValueKind != JsonValueKind.String || project.GetString() is not { } requested ||
                            !WorkspaceRegistry.IsName(requested)) return null;
                        name = requested;
                    }
                    var selection = projects.Describe(change, name);
                    return new Reply(JsonSerializer.SerializeToUtf8Bytes(new
                    {
                        version = 1, type = "projects_ack", requestId, projects = selection.Names,
                        selected = selection.Selected, status = selection.Status
                    }, DisplayReplyOptions), string.Empty, KeepOpen: true);
                }
                if (dev is not null && projects is not null && type.GetString() is { } devType && dev.Handles(devType))
                    return dev.Respond(devType, root, fields, requestId, new DevSession(projects, snapshot.Wifi));
                if (type.ValueEquals("execute") && actions is not null &&
                    root.TryGetProperty("actionId", out var action) && action.ValueKind == JsonValueKind.String &&
                    action.GetString() is string actionId)
                {
                    bool hasFeedback = root.TryGetProperty("feedback", out var feedback);
                    if (fields != (hasFeedback ? 5 : 4)) return null;
                    string? feedbackKind = actionId switch
                    {
                        "counter.increment" or "counter.reset" => "counter",
                        KeyboardShortcuts.SelectAllId or KeyboardShortcuts.FindId => "shortcut",
                        ApplicationLaunch.NotepadId or ApplicationLaunch.CalculatorId => "launch",
                        _ when TargetLaunch.IsId(actionId) => "launch",
                        _ when ScriptLaunch.IsId(actionId) => "script",
                        _ when MacroLaunch.IsId(actionId) => "macro",
                        _ when MediaKeys.IsId(actionId) => "media",
                        _ when PcKeys.IsId(actionId) => "pc",
                        _ => null
                    };
                    if (feedbackKind is null) return null;
                    bool isCounter = feedbackKind == "counter";
                    if (hasFeedback
                        ? feedback.ValueKind != JsonValueKind.String || !feedback.ValueEquals(feedbackKind)
                        : !isCounter) return null;
                    return Execute(actions, requestId, actionId, isCounter && hasFeedback);
                }
                if (!type.ValueEquals("state")) return null;
                bool wantsActions = root.TryGetProperty("include", out var include);
                if (fields != (wantsActions ? 4 : 3)) return null;
                if (wantsActions)
                {
                    if (actions is null || include.ValueKind != JsonValueKind.String) return null;
                    if (include.ValueEquals("allowedActionsAndProfile"))
                    {
                        return new Reply(JsonSerializer.SerializeToUtf8Bytes(new
                        {
                            version = 1,
                            type = "state_ack",
                            requestId,
                            transport = snapshot.Wifi ? "wifi" : "usb",
                            uptimeSeconds = snapshot.UptimeSeconds,
                            allowedActions = actions.AllowedIds(),
                            profile = activeProfile?.Invoke()
                        }), string.Empty, KeepOpen: true);
                    }
                    if (!include.ValueEquals("allowedActions")) return null;
                    // Grants only. Descriptions can hold local paths and stay on the Host.
                    return new Reply(JsonSerializer.SerializeToUtf8Bytes(new
                    {
                        version = 1,
                        type = "state_ack",
                        requestId,
                        transport = snapshot.Wifi ? "wifi" : "usb",
                        uptimeSeconds = snapshot.UptimeSeconds,
                        allowedActions = actions.AllowedIds()
                    }), string.Empty, KeepOpen: true);
                }
                return new Reply(JsonSerializer.SerializeToUtf8Bytes(new
                {
                    version = 1,
                    type = "state_ack",
                    requestId,
                    transport = snapshot.Wifi ? "wifi" : "usb",
                    uptimeSeconds = snapshot.UptimeSeconds
                }), string.Empty, KeepOpen: true);
            }
            if (fields == 3 && type.ValueEquals("hello"))
            {
                return new Reply(
                    JsonSerializer.SerializeToUtf8Bytes(new { version = 1, type = "hello_ack", requestId }),
                    "Protocol v1 hello acknowledged.");
            }

            if (!allowIdentify || fields != 4 || !type.ValueEquals("identify") ||
                !TryReadId(root, "installationId", out var installationId) || installationId == requestId)
            {
                return null;
            }

            bool known = devices.TryGetValue(installationId, out int deviceNumber);
            if (!known)
            {
                if (devices.Count >= MaxDevices) return null;
                deviceNumber = devices.Count + 1;
                devices.Add(installationId, deviceNumber);
            }
            return new Reply(
                JsonSerializer.SerializeToUtf8Bytes(new { version = 1, type = "identify_ack", requestId, deviceNumber }),
                known ? $"Device {deviceNumber} seen again." : $"Device {deviceNumber} first seen.");
        }
        catch (JsonException)
        {
            return null;
        }
        catch (InvalidOperationException)
        {
            // Decoding a JSON string can fail on invalid UTF-8 or unpaired surrogates.
            return null;
        }
    }

    private Reply Execute(ActionRegistry registry, Guid requestId, string actionId, bool wantsCounter)
    {
        // The set lives across reconnects and transports. A Host runs for days, so it forgets the oldest ID and
        // still refuses the latest ones. The app never sends an old action again.
        string status;
        ActionOutcome? result = null;
        if (requests.Contains(requestId)) status = "duplicate";
        else
        {
            if (requestOrder.Count == MaxActionRequests) requests.Remove(requestOrder.Dequeue());
            requests.Add(requestId);
            requestOrder.Enqueue(requestId);
            result = registry.TryRun(actionId);
            status = result is null ? "denied" : result.Succeeded ? "executed" : "failed";
        }
        // Older clients reject extra fields. Console output stays on the Host.
        byte[] body = wantsCounter && result?.CounterValue is long counterValue
            ? JsonSerializer.SerializeToUtf8Bytes(new { version = 1, type = "execute_ack", requestId, actionId, status, counterValue })
            : JsonSerializer.SerializeToUtf8Bytes(new { version = 1, type = "execute_ack", requestId, actionId, status });
        return new Reply(body, $"Tablet {actionId}: {result?.Message ?? status}", KeepOpen: true);
    }

    private static bool TryReadId(JsonElement root, string key, out Guid id)
    {
        id = default;
        if (!root.TryGetProperty(key, out var field) || field.ValueKind != JsonValueKind.String) return false;
        var text = field.GetString();
        return text is not null && Guid.TryParseExact(text, "D", out id) &&
            id.ToString("D") == text && id.Version == 4 && text[19] is '8' or '9' or 'a' or 'b';
    }
}
