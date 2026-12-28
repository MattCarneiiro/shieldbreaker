using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ShieldBreaker.Host;

/// <summary>
/// Ends a session of the selected project that does nothing and removes it from the list. The conversation that the
/// agent saved stays.
/// </summary>
internal sealed partial class AgentCloseHandler(AgentHub hub) : IDevRequest
{
    public string Type => "agent_close";
    public DevPermission? Permission => AgentPermissions.Cancel;

    [GeneratedRegex(@"\A[1-9][0-9]{0,17}\z")]
    private static partial Regex SessionNumber();

    public bool IsValid(JsonElement root, int extraFields) =>
        extraFields == 1 && root.TryGetProperty("session", out var session) &&
        session.ValueKind == JsonValueKind.String && SessionNumber().IsMatch(session.GetString()!);

    public DevReply Respond(JsonElement root, DevSession session)
    {
        if (session.Projects.Current() is not { } project) return new("no_project");
        long number = long.Parse(root.GetProperty("session").GetString()!, CultureInfo.InvariantCulture);
        // The agent's name for the console line. The session can't come back once it is gone.
        string? agent = hub.Find(number, project.Name)?.Agent.Name;
        return hub.Close(number, project.Name) switch
        {
            AgentClose.Closed => new("closed", Log: $"Tablet {Type}: {agent} in {project.Name}."),
            AgentClose.Busy => new("busy"),
            _ => new("gone")
        };
    }
}
