using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ShieldBreaker.Host;

/// <summary>The numbers that the approval requests of the tablet carry.</summary>
internal static partial class AgentApprovalWire
{
    [GeneratedRegex(@"\A[1-9][0-9]{0,17}\z")]
    private static partial Regex Digits();

    internal static bool IsNumber(JsonElement root, string name) =>
        root.TryGetProperty(name, out var field) && field.ValueKind == JsonValueKind.String &&
        Digits().IsMatch(field.GetString()!);

    internal static long Number(JsonElement root, string name) =>
        long.Parse(root.GetProperty(name).GetString()!, CultureInfo.InvariantCulture);
}

/// <summary>
/// Sends the oldest request that a session waits for, always whole. Its text never reaches the console.
/// </summary>
internal sealed class AgentApprovalHandler(AgentHub hub) : IDevRequest
{
    public string Type => "agent_approval";
    public DevPermission? Permission => AgentPermissions.Read;
    public int MaxReplyBytes => DevRequests.ReplyLimit;

    public bool IsValid(JsonElement root, int extraFields) =>
        extraFields == 1 && AgentApprovalWire.IsNumber(root, "session");

    public DevReply Respond(JsonElement root, DevSession session)
    {
        if (session.Projects.Current() is not { } project) return new("no_project");
        if (hub.Find(AgentApprovalWire.Number(root, "session"), project.Name) is not { } target ||
            target.Snapshot.State == AgentState.Ended) return new("gone");
        var (oldest, waiting) = target.OldestApproval();
        return new("ok", new
        {
            agent = target.Agent.Name,
            approval = oldest is null ? null : new
            {
                id = oldest.Number,
                title = oldest.Title,
                detail = oldest.Detail,
                seconds = oldest.Seconds
            },
            waiting
        });
    }
}

/// <summary>Allows or declines one request, by its number. It never allows anything beyond that request.</summary>
internal sealed class AgentAnswerHandler(AgentHub hub) : IDevRequest
{
    public string Type => "agent_answer";
    public DevPermission? Permission => AgentPermissions.Approve;

    public bool IsValid(JsonElement root, int extraFields) =>
        extraFields == 3 && AgentApprovalWire.IsNumber(root, "session") &&
        AgentApprovalWire.IsNumber(root, "approval") &&
        root.TryGetProperty("decision", out var decision) && decision.ValueKind == JsonValueKind.String &&
        decision.GetString() is "allow" or "decline";

    public DevReply Respond(JsonElement root, DevSession session)
    {
        if (session.Projects.Current() is not { } project) return new("no_project");
        bool allow = root.GetProperty("decision").GetString() == "allow";
        if (hub.Find(AgentApprovalWire.Number(root, "session"), project.Name) is not { } target ||
            !target.AnswerApproval(AgentApprovalWire.Number(root, "approval"), allow)) return new("gone");
        return new("answered",
            Log: $"Tablet {Type}: {target.Agent.Name} in {project.Name}, {(allow ? "allowed" : "declined")}.");
    }
}
