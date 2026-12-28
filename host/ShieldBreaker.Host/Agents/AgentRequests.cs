using System.Text.Json;

namespace ShieldBreaker.Host;

/// <summary>Grants that the agent requests share.</summary>
internal static class AgentPermissions
{
    internal static readonly DevPermission Read = new("agent.read", "See the configured agents, their sessions and what they write.");
    internal static readonly DevPermission Prompt = new("agent.prompt", "Start and continue agent sessions and send them prompts.");
    internal static readonly DevPermission Cancel = new("agent.cancel", "Stop the running turn of an agent and end agent sessions.");
    internal static readonly DevPermission Approve = new("agent.approve", "Allow or decline what an agent asks to do.");
}

/// <summary>Lists the configured agents for the selected project, without their paths.</summary>
internal sealed class AgentListHandler(AgentHub hub) : IDevRequest
{
    public string Type => "agents_list";
    public DevPermission? Permission => AgentPermissions.Read;

    public DevReply Respond(JsonElement root, DevSession session)
    {
        if (session.Projects.Current() is not { } project) return new("no_project");
        return new("ok", new
        {
            project = project.Name,
            agents = hub.Agents.Select(agent => new
            {
                name = agent.Name,
                kind = AgentConfiguration.Wire(agent.Kind),
                available = hub.Adapter(agent) is not null
            }).ToArray()
        });
    }
}
