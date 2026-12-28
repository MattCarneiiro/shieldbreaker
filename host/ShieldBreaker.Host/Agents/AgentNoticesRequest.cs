using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ShieldBreaker.Host;

/// <summary>
/// Sends the notices that follow a position. The tablet asks all the time, so the request has no grant of its own,
/// which would print a line for each refusal. It answers off without the grant to read agents, and prints nothing.
/// </summary>
internal sealed partial class AgentNoticesHandler(AgentHub hub, Func<bool> allowed) : IDevRequest
{
    internal const int ReplyBytes = 4096;

    public string Type => "agent_notices";
    public int MaxReplyBytes => ReplyBytes;

    [GeneratedRegex(@"\A(new|[0-9a-f]{8}:(0|[1-9][0-9]{0,17}))\z")]
    private static partial Regex Cursor();

    public bool IsValid(JsonElement root, int extraFields) =>
        extraFields == 1 && root.TryGetProperty("cursor", out var cursor) && cursor.ValueKind == JsonValueKind.String &&
        Cursor().IsMatch(cursor.GetString()!);

    public DevReply Respond(JsonElement root, DevSession session)
    {
        if (!allowed()) return new("off");
        var notices = hub.Notices;
        string cursor = root.GetProperty("cursor").GetString()!;
        if (cursor == "new") return Reply(notices.Position, [], skipped: false);
        var parts = cursor.Split(':');
        // The positions of another Host run say nothing about this one.
        long? position = parts[0] == notices.Instance ? long.Parse(parts[1], CultureInfo.InvariantCulture) : null;
        var part = notices.Read(position);
        long end = part.First + part.Notices.Count;
        // A session that left the list can't be opened anymore.
        var items = part.Notices.Select((notice, index) => (Notice: notice, Position: part.First + index))
            .Where(item => hub.Find(item.Notice.Session, item.Notice.Workspace) is not null).ToArray();
        DevReply Build((AgentNotice Notice, long Position)[] kept) => Reply(
            kept.Length == items.Length ? end : kept.Length == 0 ? items[0].Position : kept[^1].Position + 1,
            [.. kept.Select(item => item.Notice)], part.Skipped);
        return Build(DevRequests.Fit(Type, items, ReplyBytes, Build));
    }

    private DevReply Reply(long next, AgentNotice[] notices, bool skipped) => new("ok", new
    {
        cursor = string.Create(CultureInfo.InvariantCulture, $"{hub.Notices.Instance}:{next}"),
        notices = notices.Select(notice => new
        {
            kind = notice.Kind.ToString().ToLowerInvariant(),
            agent = notice.Agent,
            project = notice.Workspace,
            session = notice.Session
        }).ToArray(),
        skipped
    });
}
