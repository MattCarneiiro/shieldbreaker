using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace ShieldBreaker.Host;

/// <summary>A development server on this PC that the owner registered by name. There is no host field.</summary>
internal sealed record LocalServer(string Name, int Port, string? Health);

internal enum ServerState { Up, Down, Unhealthy }

/// <summary>One observation. LatencyMs is null only when nothing accepted a connection.</summary>
internal sealed record ServerCheck(ServerState State, int? LatencyMs);

internal sealed record LocalServerConfiguration(LocalServers Servers, IReadOnlyList<string> Warnings);

/// <summary>Holds the servers loaded at startup and checks them. Every connection goes to loopback.</summary>
internal sealed class LocalServers
{
    internal const int MaxServers = 8;
    internal const int MaxHealthLength = 128;
    internal const int MaxConfigurationBytes = 16 * 1024;
    internal const string FileName = "local-servers.json";

    /// <summary>Time for all checks together. The client waits three seconds for a reply.</summary>
    internal static readonly TimeSpan Budget = TimeSpan.FromMilliseconds(1200);

    // Windows takes about two seconds to report a refused loopback port. Without a limit for each address,
    // a server that listens only on ::1 would never be reached within the budget.
    private static readonly TimeSpan ConnectLimit = TimeSpan.FromMilliseconds(400);

    private static readonly JsonDocumentOptions Options = new() { AllowDuplicateProperties = false, MaxDepth = 3 };

    internal static readonly LocalServers Empty = new([]);

    private readonly IReadOnlyList<LocalServer> servers;

    internal LocalServers(IReadOnlyList<LocalServer> servers) => this.servers = servers;

    /// <summary>Servers in the order of the configuration file.</summary>
    internal IReadOnlyList<LocalServer> All => servers;

    internal static string DefaultPath() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ShieldBreaker", FileName);

    /// <summary>Reads the owner's list once at startup. Problems skip entries but never stop the Host.</summary>
    internal static LocalServerConfiguration Load(string file)
    {
        var warnings = new List<string>();
        var loaded = new List<LocalServer>();
        try
        {
            if (!File.Exists(file)) return new(Empty, warnings);
            if (new FileInfo(file).Length > MaxConfigurationBytes)
                return new(Empty, ["Local servers ignored: the file is larger than 16 KB."]);
            using var document = JsonDocument.Parse(TargetLaunch.ReadJson(file), Options);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Count() != 2 ||
                !root.TryGetProperty("version", out var version) || version.GetRawText() != "1" ||
                !root.TryGetProperty("servers", out var list) || list.ValueKind != JsonValueKind.Array)
            {
                return new(Empty, ["Local servers ignored: expected version 1 and a servers list."]);
            }
            int position = 0;
            foreach (var entry in list.EnumerateArray())
            {
                position++;
                if (loaded.Count == MaxServers)
                {
                    warnings.Add($"Skipped server {position}: at most {MaxServers} servers are allowed.");
                    continue;
                }
                JsonElement healthField = default;
                bool hasHealth = entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty("health", out healthField);
                if (entry.ValueKind != JsonValueKind.Object || entry.EnumerateObject().Count() != (hasHealth ? 3 : 2) ||
                    !entry.TryGetProperty("name", out var nameField) || nameField.ValueKind != JsonValueKind.String ||
                    !entry.TryGetProperty("port", out var portField) || portField.ValueKind != JsonValueKind.Number ||
                    hasHealth && healthField.ValueKind != JsonValueKind.String)
                {
                    warnings.Add($"Skipped server {position}: each entry needs a name, a port and an optional health path.");
                    continue;
                }
                string name = nameField.GetString()!;
                if (!WorkspaceRegistry.IsName(name))
                {
                    warnings.Add($"Skipped server {position}: use a name of 1 to {WorkspaceRegistry.MaxNameLength} " +
                        "letters, digits, single spaces, dots, hyphens or underscores that starts with a letter or digit.");
                    continue;
                }
                if (loaded.Any(server => string.Equals(server.Name, name, StringComparison.OrdinalIgnoreCase)))
                {
                    warnings.Add($"Skipped server {position}: the name {name} is listed more than once.");
                    continue;
                }
                if (!portField.TryGetInt32(out int port) || port is < 1 or > 65535)
                {
                    warnings.Add($"Skipped server {name}: use a port from 1 to 65535.");
                    continue;
                }
                string? health = hasHealth ? healthField.GetString() : null;
                if (health is not null && !IsHealthPath(health))
                {
                    warnings.Add($"Skipped server {name}: use a health path that starts with one /, has at most " +
                        $"{MaxHealthLength} URL characters and has no fragment or backslash.");
                    continue;
                }
                loaded.Add(new LocalServer(name, port, health));
            }
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException
            or InvalidOperationException)
        {
            loaded.Clear();
            warnings.Add("Local servers ignored: the file could not be read as JSON.");
        }
        return new(new LocalServers(loaded), warnings);
    }

    /// <summary>Accepts an absolute path with an optional query, made of unreserved, reserved and escaped characters.</summary>
    internal static bool IsHealthPath(string path)
    {
        if (path.Length is < 1 or > MaxHealthLength || path[0] != '/' || path.StartsWith("//", StringComparison.Ordinal))
            return false;
        for (int i = 0; i < path.Length; i++)
        {
            char c = path[i];
            if (c == '%')
            {
                if (i + 2 >= path.Length || !char.IsAsciiHexDigit(path[i + 1]) || !char.IsAsciiHexDigit(path[i + 2]))
                    return false;
                i += 2;
            }
            else if (!char.IsAsciiLetterOrDigit(c) && !"-._~!$&'()*+,;=:@/?".Contains(c))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>Checks every server in parallel within one budget. The results follow the order of the list.</summary>
    internal ServerCheck[] CheckAll(Func<LocalServer, CancellationToken, Task<ServerCheck>>? check = null,
        TimeSpan? budget = null)
    {
        using var deadline = new CancellationTokenSource(budget ?? Budget);
        var probe = check ?? CheckAsync;
        return Task.WhenAll(servers.Select(server => Task.Run(() => probe(server, deadline.Token))))
            .GetAwaiter().GetResult();
    }

    /// <summary>
    /// Connects to 127.0.0.1, then ::1. A server without a health path is up when either accepts. With one,
    /// the accepted connection carries a single GET and only the response headers are used.
    /// </summary>
    internal static async Task<ServerCheck> CheckAsync(LocalServer server, CancellationToken budget)
    {
        foreach (var address in new[] { IPAddress.Loopback, IPAddress.IPv6Loopback })
        {
            Socket? socket = null;
            try
            {
                var clock = Stopwatch.StartNew();
                try
                {
                    socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
                    using var limit = CancellationTokenSource.CreateLinkedTokenSource(budget);
                    limit.CancelAfter(ConnectLimit);
                    await socket.ConnectAsync(new IPEndPoint(address, server.Port), limit.Token).ConfigureAwait(false);
                }
                catch (Exception error) when (error is SocketException or OperationCanceledException)
                {
                    continue;
                }
                var state = server.Health is null || await IsHealthyAsync(socket, address, server, budget).ConfigureAwait(false)
                    ? ServerState.Up
                    : ServerState.Unhealthy;
                return new ServerCheck(state, (int)clock.ElapsedMilliseconds);
            }
            finally
            {
                socket?.Dispose();
            }
        }
        return new ServerCheck(ServerState.Down, null);
    }

    private static async Task<bool> IsHealthyAsync(Socket socket, IPAddress address, LocalServer server,
        CancellationToken budget)
    {
        // The handler gets the socket that is already connected, so it can't resolve or contact another address.
        // The stream must own the socket: the handler cancels a silent server by disposing the stream.
        using var handler = new SocketsHttpHandler
        {
            UseProxy = false,
            AllowAutoRedirect = false,
            UseCookies = false,
            ActivityHeadersPropagator = null,
            MaxResponseDrainSize = 0,
            MaxResponseHeadersLength = 16,
            ConnectCallback = (_, _) => ValueTask.FromResult<Stream>(new NetworkStream(socket, ownsSocket: true))
        };
        using var client = new HttpMessageInvoker(handler);
        string host = address.AddressFamily == AddressFamily.InterNetworkV6 ? $"[{address}]" : address.ToString();
        // Send the configured path as written, without collapsing dot segments or changing escapes.
        var uri = new Uri($"http://{host}:{server.Port}{server.Health}",
            new UriCreationOptions { DangerousDisablePathAndQueryCanonicalization = true });
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.Host = $"localhost:{server.Port}";
        try
        {
            using var response = await client.SendAsync(request, budget).ConfigureAwait(false);
            return (int)response.StatusCode is >= 200 and < 400;
        }
        catch (Exception error) when (error is HttpRequestException or IOException or OperationCanceledException)
        {
            return false;
        }
    }
}

/// <summary>
/// Reports the registered servers to the paired tablet. The owner's file is the opt-in, so it needs no grant.
/// Ports and health paths stay on the PC.
/// </summary>
internal sealed class ServersStatusRequest(LocalServers servers,
    Func<LocalServer, CancellationToken, Task<ServerCheck>>? check = null) : IDevRequest
{
    // Eight names of 32 three-byte characters don't fit the default frame.
    internal const int ReplyBytes = 2 * 1024;

    public string Type => "servers_status";
    public int MaxReplyBytes => ReplyBytes;

    public DevReply Respond(JsonElement root, DevSession session)
    {
        try
        {
            var results = servers.CheckAll(check);
            return new DevReply("ok", new
            {
                servers = servers.All.Zip(results, (server, result) => new
                {
                    name = server.Name,
                    state = Describe(result.State),
                    latencyMs = result.LatencyMs
                }).ToArray()
            });
        }
        catch (Exception error)
        {
            // A failed check is reported to the tablet. It must not end the paired session.
            return new DevReply("failed", Log: $"Tablet servers_status failed: {error.GetType().Name}.");
        }
    }

    internal static string Describe(ServerState state) => state switch
    {
        ServerState.Up => "up",
        ServerState.Down => "down",
        ServerState.Unhealthy => "unhealthy",
        _ => throw new ArgumentOutOfRangeException(nameof(state))
    };
}
