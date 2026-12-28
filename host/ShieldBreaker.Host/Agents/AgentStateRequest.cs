using System.Text.Json;

namespace ShieldBreaker.Host;

/// <summary>The session object that the replies to the tablet share.</summary>
internal static class AgentSessionView
{
    internal static object Describe(AgentSnapshot session) => new
    {
        id = session.Id,
        state = session.State.ToString().ToLowerInvariant(),
        lastTurn = session.LastTurn?.ToString().ToLowerInvariant(),
        seconds = session.Seconds
    };
}

/// <summary>Tells the tablet which session an agent has in the selected project, and what it is doing.</summary>
internal sealed class AgentStateHandler(AgentHub hub) : IDevRequest
{
    public string Type => "agent_state";
    public DevPermission? Permission => AgentPermissions.Read;

    public bool IsValid(JsonElement root, int extraFields) =>
        extraFields == 1 && root.TryGetProperty("agent", out var agent) && agent.ValueKind == JsonValueKind.String &&
        WorkspaceRegistry.IsName(agent.GetString()!);

    public DevReply Respond(JsonElement root, DevSession session)
    {
        if (session.Projects.Current() is not { } project) return new("no_project");
        if (hub.FindAgent(root.GetProperty("agent").GetString()!) is not { } agent) return new("not_found");
        // The latest used one, and an ended one only when every session ended.
        var current = hub.Recent(project.Name).Where(item => item.Agent == agent)
            .OrderBy(item => item.Snapshot.State == AgentState.Ended).FirstOrDefault();
        // A request that lost its grant or its time must not show as waiting.
        current?.CheckApprovals();
        return new("ok", new
        {
            project = project.Name,
            agent = agent.Name,
            session = current is null ? null : AgentSessionView.Describe(current.Snapshot)
        });
    }
}
