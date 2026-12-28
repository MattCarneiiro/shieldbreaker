using System.Text.Json;

namespace ShieldBreaker.Host;

/// <summary>
/// Lists the sessions of every project, the one used latest first. A title quotes a prompt, so it goes to the tablet
/// only.
/// </summary>
internal sealed class AgentSessionsHandler(AgentHub hub) : IDevRequest
{
    internal const int ReplyBytes = 4096;

    public string Type => "agent_sessions";
    public DevPermission? Permission => AgentPermissions.Read;
    public int MaxReplyBytes => ReplyBytes;

    public DevReply Respond(JsonElement root, DevSession session)
    {
        // A request that lost its grant or its time must not show as waiting.
        foreach (var item in hub.Sessions()) item.CheckApprovals();
        var listed = hub.Recent().Select(item => (Session: item, Snapshot: item.Snapshot)).ToArray();
        int running = listed.Count(item => item.Snapshot.State != AgentState.Ended);
        var items = listed.Select(item => new
        {
            project = item.Snapshot.Workspace,
            agent = item.Snapshot.Agent,
            title = item.Session.Title,
            session = AgentSessionView.Describe(item.Snapshot)
        }).ToArray();
        DevReply Reply<T>(T[] kept) => new("ok",
            new { sessions = kept, running, limit = AgentHub.MaxRunning, truncated = kept.Length < items.Length });
        return Reply(DevRequests.Fit(Type, items, ReplyBytes, Reply));
    }
}
