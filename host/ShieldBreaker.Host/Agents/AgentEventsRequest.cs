using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ShieldBreaker.Host;

/// <summary>
/// Sends the events of one session that follow a position, one part per request. The tablet keeps the position, and
/// the Host keeps nothing per connection. The events never reach the console.
/// </summary>
internal sealed partial class AgentEventsHandler(AgentHub hub) : IDevRequest
{
    internal const int ReplyBytes = 8 * 1024;

    // More short events than this don't fit a frame.
    private const int PartEvents = 128;

    public string Type => "agent_events";
    public DevPermission? Permission => AgentPermissions.Read;
    public int MaxReplyBytes => ReplyBytes;

    [GeneratedRegex(@"\A(0|[1-9][0-9]{0,17}):(0|[1-9][0-9]{0,17})\z")]
    private static partial Regex Cursor();

    public bool IsValid(JsonElement root, int extraFields) =>
        extraFields == 1 && root.TryGetProperty("cursor", out var cursor) && cursor.ValueKind == JsonValueKind.String &&
        Cursor().IsMatch(cursor.GetString()!);

    public DevReply Respond(JsonElement root, DevSession session)
    {
        if (session.Projects.Current() is not { } project) return new("no_project");
        var cursor = root.GetProperty("cursor").GetString()!.Split(':');
        long number = long.Parse(cursor[0], CultureInfo.InvariantCulture);
        long position = long.Parse(cursor[1], CultureInfo.InvariantCulture);
        if (hub.Find(number, project.Name) is not { } target) return new("gone");
        target.CheckApprovals();
        // Read the state first. A state that has stopped then comes with all the events that led to it.
        var snapshot = target.Snapshot;
        var part = target.Read(position, PartEvents);
        long first = part.Next - part.Events.Count;
        string log = position == 0 ? $"Tablet {Type}: reading {target.Agent.Name} in {project.Name}." : "";

        DevReply Build(AgentEvent[] kept) => new("ok", new
        {
            agent = target.Agent.Name,
            session = AgentSessionView.Describe(snapshot),
            cursor = string.Create(CultureInfo.InvariantCulture, $"{target.Id}:{first + kept.Length}"),
            events = kept.Select(item => new { kind = item.Kind.ToString().ToLowerInvariant(), text = item.Text })
                .ToArray(),
            skipped = part.Skipped,
            more = part.More || kept.Length < part.Events.Count
        }, log);

        // Events with more characters in total than the frame has bytes can't all fit.
        int characters = 0;
        var candidates = part.Events.TakeWhile(item => (characters += item.Text.Length) <= ReplyBytes).ToArray();
        return Build(DevRequests.Fit(Type, candidates, ReplyBytes, Build));
    }
}
