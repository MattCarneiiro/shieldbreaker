using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ShieldBreaker.Host;

/// <summary>
/// The containers in the latest list sent on each paired socket, keyed by that socket's project selection.
/// A new connection starts with none.
/// </summary>
internal sealed class DockerListed
{
    private readonly ConditionalWeakTable<ProjectSelection, Dictionary<string, string>> sockets = new();

    internal void Replace(DevSession session, IEnumerable<DockerContainer> containers) => sockets.AddOrUpdate(
        session.Projects, containers.ToDictionary(container => container.Id, container => container.FullId,
            StringComparer.Ordinal));

    internal string? FullId(DevSession session, string id) =>
        sockets.TryGetValue(session.Projects, out var listed) ? listed.GetValueOrDefault(id) : null;
}

/// <summary>Lists local containers for the tablet. Names and images can be private, so it needs a grant.</summary>
internal sealed class DockerListRequest(DockerEngine engine, DockerListed listed) : IDevRequest
{
    private const int MaxEntries = 24;
    private static readonly DevPermission Read = new("docker.read", "List local Docker containers and their images.");

    public string Type => "docker_list";
    public DevPermission? Permission => Read;
    public int MaxReplyBytes => 4096;

    public DevReply Respond(JsonElement root, DevSession session)
    {
        var listing = engine.List();
        if (listing.Status != "ok")
        {
            listed.Replace(session, []);
            return new(listing.Status, Log: $"Tablet {Type}: {listing.Status}.");
        }
        int total = listing.Items.Count;
        var kept = DevRequests.Fit(Type, listing.Items.Take(MaxEntries).ToArray(), MaxReplyBytes,
            part => Reply(part, total));
        listed.Replace(session, kept);
        return Reply(kept, total) with { Log = $"Tablet {Type}: sent {kept.Length} of {total} containers." };
    }

    private static DevReply Reply(DockerContainer[] containers, int total) => new("ok", new
    {
        containers = containers.Select(container => new
        {
            id = container.Id, name = container.Name, image = container.Image, state = container.State
        }).ToArray(),
        truncated = containers.Length < total
    });
}

/// <summary>
/// Starts, stops or restarts one container that the socket's latest list contained. The engine can take longer
/// than a request may, so the operation runs in the background and its outcome goes to the local console.
/// </summary>
internal sealed class DockerControlRequest(DockerEngine engine, DockerListed listed, TextWriter console) : IDevRequest
{
    private static readonly DevPermission Control = new("docker.control", "Start, stop and restart local Docker containers.");
    // Shared by all connections, so a reconnect cannot run a second operation on the same container.
    private readonly ConcurrentDictionary<string, Task> running = new(StringComparer.Ordinal);

    public string Type => "docker_control";
    public DevPermission? Permission => Control;

    public bool IsValid(JsonElement root, int extraFields) =>
        extraFields == 2 && Text(root, "container") is { } container && Regex.IsMatch(container, @"\A[0-9a-f]{12}\z") &&
        Text(root, "operation") is "start" or "stop" or "restart";

    public DevReply Respond(JsonElement root, DevSession session)
    {
        string id = Text(root, "container")!, operation = Text(root, "operation")!;
        if (listed.FullId(session, id) is not { } fullId) return Refuse("not_found", id);
        if (running.ContainsKey(fullId)) return Refuse("busy", id);
        // The list on the tablet can be old, so read the current state before acting.
        var listing = engine.List();
        if (listing.Status != "ok") return Refuse(listing.Status, id);
        var container = listing.Items.FirstOrDefault(item => item.FullId == fullId);
        if (container is null) return Refuse("not_found", id);
        bool applicable = operation == "start" ? container.State is "created" or "exited" : container.State == "running";
        if (!applicable) return Refuse("not_applicable", container.Name);

        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!running.TryAdd(fullId, finished.Task)) return Refuse("busy", container.Name);
        _ = Task.Run(async () =>
        {
            try
            {
                string outcome = await engine.ControlAsync(fullId, operation);
                running.TryRemove(fullId, out _);
                console.WriteLine($"Docker {operation} {container.Name}: {outcome}.");
            }
            finally
            {
                running.TryRemove(fullId, out _);
                finished.SetResult();
            }
        });
        return new("requested", Log: $"Tablet {Type}: {operation} requested for {container.Name}.");

        DevReply Refuse(string status, string target) => new(status, Log: $"Tablet {Type}: {operation} {target}: {status}.");
    }

    /// <summary>Completes when the operations now running have logged their outcome.</summary>
    internal Task WhenIdle() => Task.WhenAll(running.Values);

    private static string? Text(JsonElement root, string key) =>
        root.TryGetProperty(key, out var field) && field.ValueKind == JsonValueKind.String ? field.GetString() : null;
}
