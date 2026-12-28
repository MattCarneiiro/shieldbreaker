using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ShieldBreaker.Host;

/// <summary>Asks an agent in the selected project to stop its turn. The session stays for the next prompt.</summary>
internal sealed partial class AgentCancelHandler(AgentHub hub) : IDevRequest
{
    public string Type => "agent_cancel";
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
        if (hub.Find(number, project.Name) is not { } target || target.Snapshot.State == AgentState.Ended)
            return new("gone");
        bool repeated = target.Stopping;
        if (!target.Interrupt()) return new("idle");
        return new("requested", Log: repeated ? "" : $"Tablet {Type}: {target.Agent.Name} in {project.Name}.");
    }
}
