using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ShieldBreaker.Host;

/// <summary>
/// Sends one prompt to an agent in the selected project. Session 0 starts a new session first. The prompt is never
/// printed or stored outside the session's memory.
/// </summary>
internal sealed partial class AgentPromptHandler(AgentHub hub) : IDevRequest
{
    internal const int MaxTextChars = 500;

    public string Type => "agent_prompt";
    public DevPermission? Permission => AgentPermissions.Prompt;

    [GeneratedRegex(@"\A(0|[1-9][0-9]{0,17})\z")]
    private static partial Regex SessionNumber();

    public bool IsValid(JsonElement root, int extraFields) =>
        extraFields == 3 && Text(root, "agent") is { } agent && WorkspaceRegistry.IsName(agent) &&
        Text(root, "session") is { } session && SessionNumber().IsMatch(session) &&
        Text(root, "text") is { } text && IsPrompt(text);

    /// <summary>
    /// Up to 500 characters that are not only spaces, without control characters except line feeds. An unpaired
    /// surrogate already fails when the JSON string is read.
    /// </summary>
    internal static bool IsPrompt(string text) =>
        text.Length <= MaxTextChars && !string.IsNullOrWhiteSpace(text) &&
        !text.Any(c => c != '\n' && char.IsControl(c));

    public DevReply Respond(JsonElement root, DevSession session)
    {
        if (session.Projects.Current() is not { } project) return new("no_project");
        if (hub.FindAgent(Text(root, "agent")!) is not { } agent) return new("not_found");
        long number = long.Parse(Text(root, "session")!, CultureInfo.InvariantCulture);
        AgentSession? target;
        if (number == 0)
        {
            switch (hub.Start(agent, project, savedId: null, out target))
            {
                case AgentStart.Busy: return new("busy");
                case AgentStart.Limit: return new("limit");
                case AgentStart.Failed: return new("failed");
            }
        }
        else if ((target = hub.Find(number, project.Name)) is null || target.Agent != agent)
        {
            return new("gone");
        }
        return target!.Prompt(Text(root, "text")!) switch
        {
            AgentPrompt.Accepted => new("accepted", new { session = target.Id },
                $"Tablet {Type}: {agent.Name} in {project.Name}."),
            AgentPrompt.Busy => new("busy"),
            // A new session can end before it takes its first prompt.
            _ => new(number == 0 ? "failed" : "gone")
        };
    }

    private static string? Text(JsonElement root, string name) =>
        root.TryGetProperty(name, out var field) && field.ValueKind == JsonValueKind.String ? field.GetString() : null;
}
