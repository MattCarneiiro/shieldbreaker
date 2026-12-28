using System.IO.Pipes;
using System.Net;
using System.Security.Principal;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ShieldBreaker.Host;

/// <summary>One container as Docker lists it. Name and image are safe to print and send. FullId stays on the Host.</summary>
internal sealed record DockerContainer(string FullId, string Name, string Image, string State)
{
    internal string Id => FullId[..12];
}

/// <summary>Status is ok, docker_unavailable or failed. Items are running first, then in name order.</summary>
internal sealed record DockerContainers(string Status, IReadOnlyList<DockerContainer> Items);

/// <summary>
/// Calls the local Docker Engine API over its named pipe. It never reads Docker contexts or DOCKER_HOST
/// and never opens a network connection.
/// </summary>
internal sealed class DockerEngine
{
    internal const string PipeName = "docker_engine";
    private const int MaxResponseBytes = 1024 * 1024;
    private const int MaxName = 64;
    private const int MaxImage = 96;
    // Both stay below the two seconds that a developer request may take.
    private static readonly TimeSpan ReadBudget = TimeSpan.FromMilliseconds(1500);
    private static readonly TimeSpan ConnectBudget = TimeSpan.FromMilliseconds(500);
    // Stop and restart wait for the container, so this one runs outside the request.
    private static readonly TimeSpan ControlBudget = TimeSpan.FromSeconds(60);
    private static readonly string[] States = ["created", "running", "paused", "restarting", "removing", "exited", "dead"];
    private readonly HttpClient client;
    private readonly TimeSpan readBudget;
    private readonly TimeSpan controlBudget;

    internal DockerEngine(HttpMessageHandler transport, TimeSpan? readBudget = null, TimeSpan? controlBudget = null)
    {
        client = new HttpClient(transport)
        {
            BaseAddress = new Uri("http://localhost/"),
            MaxResponseContentBufferSize = MaxResponseBytes,
            Timeout = Timeout.InfiniteTimeSpan
        };
        this.readBudget = readBudget ?? ReadBudget;
        this.controlBudget = controlBudget ?? ControlBudget;
    }

    internal static DockerEngine Local() => new(PipeTransport(PipeName));

    internal static HttpMessageHandler PipeTransport(string pipeName) => new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = false,
        // A new pipe connection per request avoids a stale one after Docker restarts.
        PooledConnectionLifetime = TimeSpan.Zero,
        ConnectCallback = async (_, token) =>
        {
            // The server may not impersonate the Host user. The Docker CLI connects the same way.
            var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous,
                TokenImpersonationLevel.Anonymous);
            try
            {
                await pipe.ConnectAsync(ConnectBudget, token);
                return pipe;
            }
            catch
            {
                await pipe.DisposeAsync();
                throw;
            }
        }
    };

    internal DockerContainers List()
    {
        using var budget = new CancellationTokenSource(readBudget);
        try
        {
            return ListAsync(budget.Token).WaitAsync(budget.Token).GetAwaiter().GetResult();
        }
        catch (HttpRequestException error) when (error.HttpRequestError == HttpRequestError.ConnectionError)
        {
            return new("docker_unavailable", []);
        }
        catch (Exception error) when (error is HttpRequestException or IOException or OperationCanceledException
            or JsonException or InvalidOperationException)
        {
            return new("failed", []);
        }
    }

    /// <summary>
    /// Starts, stops or restarts the container with this full ID. Returns a short outcome for the local console
    /// instead of throwing for engine failures.
    /// </summary>
    internal async Task<string> ControlAsync(string fullId, string operation)
    {
        using var budget = new CancellationTokenSource(controlBudget);
        try
        {
            using var response = await client.PostAsync($"containers/{fullId}/{operation}", null, budget.Token)
                .WaitAsync(budget.Token);
            return response.StatusCode switch
            {
                HttpStatusCode.NoContent => "done",
                HttpStatusCode.NotModified => "already in that state",
                HttpStatusCode.NotFound => "the container no longer exists",
                var status => $"failed with HTTP {(int)status}"
            };
        }
        catch (HttpRequestException error) when (error.HttpRequestError == HttpRequestError.ConnectionError)
        {
            return "Docker is unavailable";
        }
        catch (OperationCanceledException)
        {
            return "no answer in time, check the container in Docker";
        }
        catch (Exception error) when (error is HttpRequestException or IOException)
        {
            return "failed, check the container in Docker";
        }
    }

    private async Task<DockerContainers> ListAsync(CancellationToken token)
    {
        using var response = await client.GetAsync("containers/json?all=true", token);
        // Docker Desktop keeps its pipe open and answers with a server error while the engine is stopped.
        if (response.StatusCode is HttpStatusCode.InternalServerError or HttpStatusCode.BadGateway
            or HttpStatusCode.ServiceUnavailable) return new("docker_unavailable", []);
        if (response.StatusCode != HttpStatusCode.OK) return new("failed", []);
        return Parse(await response.Content.ReadAsByteArrayAsync(token)) is { } items
            ? new("ok", items) : new("failed", []);
    }

    /// <summary>Returns null unless every entry has the fields that the list needs. Other fields are ignored.</summary>
    internal static IReadOnlyList<DockerContainer>? Parse(ReadOnlyMemory<byte> body)
    {
        using var document = JsonDocument.Parse(body);
        if (document.RootElement.ValueKind != JsonValueKind.Array) return null;
        var containers = new List<DockerContainer>();
        foreach (var entry in document.RootElement.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object || Text(entry, "Id") is not { } id ||
                !Regex.IsMatch(id, @"\A[0-9a-f]{64}\z") || Text(entry, "Image") is not { } image ||
                Text(entry, "State") is not { } state || !entry.TryGetProperty("Names", out var names) ||
                names.ValueKind != JsonValueKind.Array) return null;
            var all = names.EnumerateArray().Where(name => name.ValueKind == JsonValueKind.String)
                .Select(name => name.GetString()!.TrimStart('/')).ToArray();
            // Legacy links add names such as "other/alias". The container's own name has no slash.
            string listed = all.FirstOrDefault(name => !name.Contains('/')) ?? all.FirstOrDefault() ?? "";
            containers.Add(new(id, Clean(listed, MaxName, id[..12]), Clean(image, MaxImage, "unknown"),
                States.Contains(state) ? state : "unknown"));
        }
        return containers.DistinctBy(container => container.Id)
            .OrderByDescending(container => container.State == "running")
            .ThenBy(container => container.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(container => container.Name, StringComparer.Ordinal)
            .ToArray();
    }

    private static string? Text(JsonElement entry, string key) =>
        entry.TryGetProperty(key, out var field) && field.ValueKind == JsonValueKind.String ? field.GetString() : null;

    private static string Clean(string value, int max, string fallback)
    {
        var characters = value.Take(max).Select(character => char.IsControl(character) ? '?' : character).ToArray();
        int length = characters.Length;
        if (length > 0 && char.IsHighSurrogate(characters[length - 1])) length--;
        var text = new string(characters, 0, length);
        return string.IsNullOrWhiteSpace(text) ? fallback : text;
    }
}
