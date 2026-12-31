using System.Text.Json;
using System.Text.RegularExpressions;

namespace ShieldBreaker.Host;

/// <summary>A console grant that one or more developer requests need. Every grant starts blocked.</summary>
internal sealed record DevPermission(string Id, string Description);

/// <summary>What a handler may use from the paired socket that sent the request.</summary>
internal sealed record DevSession(ProjectSelection Projects, bool Wifi);

/// <summary>Status and optional data of one reply. Log is printed on the local console only.</summary>
internal sealed record DevReply(string Status, object? Data = null, string Log = "");

/// <summary>
/// One developer request type. Requests are flat JSON objects. A handler must finish within two seconds,
/// because the client waits three seconds and the listener serves one request at a time.
/// </summary>
internal interface IDevRequest
{
    string Type { get; }

    /// <summary>The grant this request needs, or null when the owner's configuration is the opt-in.</summary>
    DevPermission? Permission => null;

    /// <summary>The tablet repeats this request by itself, so only its first refusal is logged.</summary>
    bool Repeats => false;

    /// <summary>Largest reply frame. The client request must allow the same size.</summary>
    int MaxReplyBytes => ProbeProtocol.MaxBytes;

    /// <summary>Checks the fields after version, type and requestId without acting. False closes the connection.</summary>
    bool IsValid(JsonElement root, int extraFields) => extraFields == 0;

    DevReply Respond(JsonElement root, DevSession session);
}

/// <summary>Routes developer requests from an established paired session and holds their grants.</summary>
internal sealed class DevRequests
{
    internal const int ReplyLimit = 16 * 1024;

    private readonly Dictionary<string, IDevRequest> handlers = new(StringComparer.Ordinal);
    private readonly SortedDictionary<string, DevPermission> permissions = new(StringComparer.Ordinal);
    private readonly HashSet<string> allowed = new(StringComparer.Ordinal);
    // Requests that repeat and were refused since the last change of a grant.
    private readonly HashSet<string> refused = new(StringComparer.Ordinal);
    private readonly Lock gate = new();

    internal DevRequests(params IDevRequest[] requests)
    {
        foreach (var request in requests)
        {
            if (!Regex.IsMatch(request.Type, @"\A[a-z][a-z0-9_]{1,31}\z") || request.Type.EndsWith("_ack", StringComparison.Ordinal) ||
                request.MaxReplyBytes is < ProbeProtocol.MaxBytes or > ReplyLimit)
                throw new ArgumentException($"Invalid developer request: {request.Type}", nameof(requests));
            handlers.Add(request.Type, request);
            if (request.Permission is not { } permission) continue;
            if (!Regex.IsMatch(permission.Id, @"\A[a-z][a-z0-9]*\.[a-z][a-z0-9]*\z") ||
                permissions.TryGetValue(permission.Id, out var known) && known != permission)
                throw new ArgumentException($"Invalid developer permission: {permission.Id}", nameof(requests));
            permissions[permission.Id] = permission;
        }
    }

    internal IReadOnlyCollection<DevPermission> Permissions => permissions.Values;

    /// <summary>Every registered request type with the grant it needs.</summary>
    internal IReadOnlyDictionary<string, DevPermission?> Types =>
        handlers.ToDictionary(entry => entry.Key, entry => entry.Value.Permission, StringComparer.Ordinal);

    internal bool IsAllowed(string id)
    {
        lock (gate) return allowed.Contains(id);
    }

    internal bool SetAllowed(string id, bool enabled)
    {
        if (!permissions.ContainsKey(id)) return false;
        lock (gate)
        {
            _ = enabled ? allowed.Add(id) : allowed.Remove(id);
            refused.Clear();
        }
        return true;
    }

    internal bool Handles(string type) => handlers.ContainsKey(type);

    /// <summary>Returns null for a malformed request. The caller has already checked the version and request ID.</summary>
    internal ProbeProtocol.Reply? Respond(string type, JsonElement root, int fields, Guid requestId, DevSession session)
    {
        if (!handlers.TryGetValue(type, out var handler) || !handler.IsValid(root, fields - 3)) return null;
        DevReply reply;
        // Order revocation and execution together, as the action registry does.
        lock (gate)
            reply = handler.Permission is { } permission && !allowed.Contains(permission.Id)
                ? new DevReply("blocked", Log: handler.Repeats && !refused.Add(type) ? ""
                    : $"Tablet {type}: blocked. Needs dev.allow {permission.Id}.")
                : handler.Respond(root, session);
        byte[] body = Serialize(type, requestId, reply);
        return body.Length <= handler.MaxReplyBytes ? new ProbeProtocol.Reply(body, reply.Log, KeepOpen: true)
            : throw new InvalidOperationException($"The {type} reply exceeds its frame limit.");
    }

    /// <summary>Keeps the longest prefix whose reply fits the frame. The handler reports a shorter list as truncated.</summary>
    internal static T[] Fit<T>(string type, IReadOnlyList<T> items, int maxBytes, Func<T[], DevReply> build)
    {
        for (int count = items.Count; count > 0; count--)
        {
            var kept = items.Take(count).ToArray();
            if (Serialize(type, Guid.Empty, build(kept)).Length <= maxBytes) return kept;
        }
        return [];
    }

    private static byte[] Serialize(string type, Guid requestId, DevReply reply) => reply.Data is null
        ? JsonSerializer.SerializeToUtf8Bytes(new { version = 1, type = type + "_ack", requestId, status = reply.Status },
            ProbeProtocol.DisplayReplyOptions)
        : JsonSerializer.SerializeToUtf8Bytes(new { version = 1, type = type + "_ack", requestId, status = reply.Status, data = reply.Data },
            ProbeProtocol.DisplayReplyOptions);
}
