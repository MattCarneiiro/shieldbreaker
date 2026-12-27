using System.Text.Json;

namespace ShieldBreaker.Host;

/// <summary>Lists local containers for the tablet. Names and images can be private, so it needs a grant.</summary>
internal sealed class DockerListRequest(DockerEngine engine) : IDevRequest
{
    private const int MaxEntries = 24;
    private static readonly DevPermission Read = new("docker.read", "List local Docker containers and their images.");

    public string Type => "docker_list";
    public DevPermission? Permission => Read;
    public int MaxReplyBytes => 4096;

    public DevReply Respond(JsonElement root, DevSession session)
    {
        var listing = engine.List();
        if (listing.Status != "ok") return new(listing.Status, Log: $"Tablet {Type}: {listing.Status}.");
        int total = listing.Items.Count;
        var kept = DevRequests.Fit(Type, listing.Items.Take(MaxEntries).ToArray(), MaxReplyBytes,
            part => Reply(part, total));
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
