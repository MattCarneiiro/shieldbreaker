using System.Text.Json;
using System.Text.RegularExpressions;

namespace ShieldBreaker.Host;

/// <summary>
/// The saved conversations that the tablet asked for, per project and agent. A search runs in the background,
/// because an agent can take longer than the tablet waits. The developer requests run one at a time, so this needs
/// no lock.
/// </summary>
internal sealed partial class AgentSavedSessions(AgentHub hub, TimeSpan? limit = null)
{
    internal const int MaxSessions = 10;
    internal const int TitleChars = 80;

    private readonly TimeSpan searchLimit = limit ?? TimeSpan.FromSeconds(10);
    private readonly Dictionary<(string Project, string Agent), Task<IReadOnlyList<SavedAgentSession>>> searches = [];
    // The IDs of the latest list that the tablet received. Only these can be continued.
    private readonly Dictionary<(string Project, string Agent), HashSet<string>> delivered = [];

    internal AgentHub Hub => hub;

    [GeneratedRegex(@"\A[A-Za-z0-9_-]{1,64}\z")]
    internal static partial Regex Id();

    /// <summary>The running or finished search, or a new one. Null when the agent can't be started.</summary>
    internal Task<IReadOnlyList<SavedAgentSession>>? Search(AgentDefinition agent, Workspace project, out bool started)
    {
        started = false;
        var key = (project.Name, agent.Name);
        if (searches.TryGetValue(key, out var search)) return search;
        if (hub.Adapter(agent) is not { } adapter) return null;
        started = true;
        return searches[key] = Task.Run(async () =>
        {
            using var stop = new CancellationTokenSource(searchLimit);
            return await adapter.ListSaved(agent, project.Path, stop.Token).WaitAsync(stop.Token).ConfigureAwait(false);
        });
    }

    /// <summary>Forgets a finished search, so that the next request searches again.</summary>
    internal void Finish(AgentDefinition agent, string project) => searches.Remove((project, agent.Name));

    internal void Delivered(AgentDefinition agent, string project, IEnumerable<string> ids) =>
        delivered[(project, agent.Name)] = new(ids, StringComparer.Ordinal);

    internal bool WasDelivered(AgentDefinition agent, string project, string id) =>
        delivered.TryGetValue((project, agent.Name), out var ids) && ids.Contains(id);

    /// <summary>One line of at most 80 characters.</summary>
    internal static string Title(string text)
    {
        string line = LogReadHandler.Clean(string.Join(' ',
            text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))).Trim();
        if (line.Length == 0) return "Untitled";
        if (line.Length <= TitleChars) return line;
        int length = char.IsHighSurrogate(line[TitleChars - 2]) ? TitleChars - 2 : TitleChars - 1;
        return line[..length] + "…";
    }
}

/// <summary>Lists the saved conversations of one agent in the selected project.</summary>
internal sealed class AgentSavedHandler(AgentSavedSessions saved) : IDevRequest
{
    internal const int ReplyBytes = 4096;

    public string Type => "agent_saved";
    public DevPermission? Permission => AgentPermissions.Read;
    public int MaxReplyBytes => ReplyBytes;

    public bool IsValid(JsonElement root, int extraFields) =>
        extraFields == 1 && root.TryGetProperty("agent", out var agent) && agent.ValueKind == JsonValueKind.String &&
        WorkspaceRegistry.IsName(agent.GetString()!);

    public DevReply Respond(JsonElement root, DevSession session)
    {
        if (session.Projects.Current() is not { } project) return new("no_project");
        if (saved.Hub.FindAgent(root.GetProperty("agent").GetString()!) is not { } agent) return new("not_found");
        if (saved.Search(agent, project, out bool started) is not { } search) return new("failed");
        string log = started ? $"Tablet {Type}: searching {agent.Name} sessions in {project.Name}." : "";
        if (!search.IsCompleted) return new("loading", Log: log);
        saved.Finish(agent, project.Name);
        // The reason can hold private text, so neither the tablet nor the console receives it.
        if (!search.IsCompletedSuccessfully)
            return new("failed", Log: $"Tablet {Type}: could not list {agent.Name} sessions in {project.Name}.");
        var sessions = search.Result
            .Where(item => AgentSavedSessions.Id().IsMatch(item.Id))
            .DistinctBy(item => item.Id)
            .Take(AgentSavedSessions.MaxSessions)
            .Select(item => new
            {
                id = item.Id,
                title = AgentSavedSessions.Title(item.Title),
                updated = Math.Max(0, item.Updated.ToUnixTimeSeconds())
            })
            .ToArray();
        DevReply Reply<T>(T[] items) => new("ok",
            new { project = project.Name, agent = agent.Name, sessions = items }, log);
        var kept = DevRequests.Fit(Type, sessions, ReplyBytes, Reply);
        saved.Delivered(agent, project.Name, kept.Select(item => item.id));
        return Reply(kept);
    }
}

/// <summary>Continues one conversation of the latest list in a new session, or in the one that already has it.</summary>
internal sealed class AgentResumeHandler(AgentSavedSessions saved) : IDevRequest
{
    public string Type => "agent_resume";
    public DevPermission? Permission => AgentPermissions.Prompt;

    public bool IsValid(JsonElement root, int extraFields) =>
        extraFields == 2 && root.TryGetProperty("agent", out var agent) && agent.ValueKind == JsonValueKind.String &&
        WorkspaceRegistry.IsName(agent.GetString()!) &&
        root.TryGetProperty("saved", out var id) && id.ValueKind == JsonValueKind.String &&
        AgentSavedSessions.Id().IsMatch(id.GetString()!);

    public DevReply Respond(JsonElement root, DevSession session)
    {
        if (session.Projects.Current() is not { } project) return new("no_project");
        string name = root.GetProperty("agent").GetString()!;
        string id = root.GetProperty("saved").GetString()!;
        if (saved.Hub.FindAgent(name) is not { } agent || !saved.WasDelivered(agent, project.Name, id))
            return new("not_found");
        string label = $"{agent.Name} in {project.Name}";
        return saved.Hub.Start(agent, project, id, out var started) switch
        {
            AgentStart.Started => new("resumed", new { session = started!.Id }, $"Tablet {Type}: continued {label}."),
            AgentStart.Open => new("resumed", new { session = started!.Id }, $"Tablet {Type}: {label} is already open."),
            AgentStart.Limit => new("limit", Log: $"Tablet {Type}: too many agents run, did not start {label}."),
            _ => new("failed", Log: $"Tablet {Type}: could not start {label}.")
        };
    }
}
