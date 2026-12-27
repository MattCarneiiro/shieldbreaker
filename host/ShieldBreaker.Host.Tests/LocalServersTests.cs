using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ShieldBreaker.Host.Commands;

namespace ShieldBreaker.Host.Tests;

public sealed class LocalServersTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "sb-servers-" + Guid.NewGuid().ToString("N"));

    public LocalServersTests() => Directory.CreateDirectory(root);

    public void Dispose() => Directory.Delete(root, recursive: true);

    private const string Ok = "HTTP/1.1 200 OK\r\nContent-Length: 0\r\n\r\n";

    /// <summary>A loopback listener on an ephemeral port that reads one request head and writes a fixed reply.</summary>
    private sealed class TestServer : IDisposable
    {
        private readonly TcpListener listener;
        private readonly CancellationTokenSource stop = new();
        private readonly ConcurrentBag<TcpClient> clients = [];
        private readonly Task loop;
        private int accepted;

        internal TestServer(string? reply = Ok, IPAddress? address = null, bool close = false)
        {
            listener = new TcpListener(address ?? IPAddress.Loopback, 0);
            listener.Start();
            Port = ((IPEndPoint)listener.LocalEndpoint).Port;
            loop = Task.Run(() => Serve(reply, close));
        }

        internal int Port { get; }
        internal int Accepted => Volatile.Read(ref accepted);
        internal ConcurrentQueue<string> Requests { get; } = new();

        private async Task Serve(string? reply, bool close)
        {
            try
            {
                while (true)
                {
                    var client = await listener.AcceptTcpClientAsync(stop.Token);
                    clients.Add(client);
                    Interlocked.Increment(ref accepted);
                    var stream = client.GetStream();
                    var head = new StringBuilder();
                    var buffer = new byte[1024];
                    int count;
                    while (!head.ToString().Contains("\r\n\r\n") && (count = await stream.ReadAsync(buffer, stop.Token)) > 0)
                        head.Append(Encoding.ASCII.GetString(buffer, 0, count));
                    if (head.Length == 0) continue;
                    Requests.Enqueue(head.ToString());
                    if (reply is not null) await stream.WriteAsync(Encoding.ASCII.GetBytes(reply), stop.Token);
                    if (close) client.Close();
                }
            }
            catch (Exception error) when (error is OperationCanceledException or IOException or SocketException)
            {
                // The test ended or the checker closed the connection first.
            }
        }

        public void Dispose()
        {
            stop.Cancel();
            loop.Wait(TimeSpan.FromSeconds(5));
            listener.Stop();
            foreach (var client in clients) client.Dispose();
            stop.Dispose();
        }
    }

    private static int ClosedPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static async Task<ServerCheck> Check(int port, string? health, int seconds = 20)
    {
        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        return await LocalServers.CheckAsync(new("Server", port, health), budget.Token);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/health")]
    [InlineData("/api/v1/health?full=1&name=a%20b")]
    [InlineData("/-._~!$&'()*+,;=:@")]
    public void AcceptsSimpleHealthPaths(string path) => Assert.True(LocalServers.IsHealthPath(path));

    [Theory]
    [InlineData("")]
    [InlineData("health")]
    [InlineData("//host/health")]
    [InlineData("http://example.com/")]
    [InlineData("/a b")]
    [InlineData("/a#fragment")]
    [InlineData("/a\\b")]
    [InlineData("/a\r\nHost: example.com")]
    [InlineData("/a\tb")]
    [InlineData("/a\u001b[31m")]
    [InlineData("/saúde")]
    [InlineData("/a%")]
    [InlineData("/a%2")]
    [InlineData("/a%zz")]
    [InlineData("/<a>")]
    public void RefusesOtherHealthPaths(string path) => Assert.False(LocalServers.IsHealthPath(path));

    [Fact]
    public void LimitsTheHealthPathLength()
    {
        Assert.True(LocalServers.IsHealthPath("/" + new string('a', 127)));
        Assert.False(LocalServers.IsHealthPath("/" + new string('a', 128)));
    }

    [Fact]
    public void LoadsServersInOrderAndExplainsSkippedEntries()
    {
        var loaded = Load(new
        {
            version = 1,
            servers = new object[]
            {
                new { name = "Web", port = 5173 },
                new { name = "bad/name", port = 1 },
                new { name = "web", port = 2 },
                new { name = "Zero", port = 0 },
                new { name = "Big", port = 65536 },
                new { name = "Fraction", port = 80.5 },
                new { name = "Text", port = "80" },
                new { name = "Remote", port = 80, host = "example.com" },
                new { name = "Path", port = 80, health = "health" },
                new { name = "Null", port = 80, health = (string?)null },
                new { name = "NoPort" },
                "text",
                new { name = "API", port = 65535, health = "/health?ready=1" },
                new { name = "Same port", port = 5173 }
            }
        });
        Assert.Equal(
            [new LocalServer("Web", 5173, null), new LocalServer("API", 65535, "/health?ready=1"),
                new LocalServer("Same port", 5173, null)],
            loaded.Servers.All);
        Assert.Equal(11, loaded.Warnings.Count);
        Assert.StartsWith("Skipped server 2: use a name", loaded.Warnings[0]);
        Assert.Contains("web is listed more than once", loaded.Warnings[1]);
        Assert.Equal("Skipped server Zero: use a port from 1 to 65535.", loaded.Warnings[2]);
        Assert.StartsWith("Skipped server Big: use a port", loaded.Warnings[3]);
        Assert.StartsWith("Skipped server Fraction: use a port", loaded.Warnings[4]);
        Assert.StartsWith("Skipped server 7: each entry needs", loaded.Warnings[5]);
        Assert.StartsWith("Skipped server 8: each entry needs", loaded.Warnings[6]);
        Assert.StartsWith("Skipped server Path: use a health path", loaded.Warnings[7]);
        Assert.StartsWith("Skipped server 10: each entry needs", loaded.Warnings[8]);
    }

    [Fact]
    public void LoadsAtMostEightServers()
    {
        var loaded = Load(new
        {
            version = 1,
            servers = Enumerable.Range(1, 10).Select(i => new { name = $"S{i}", port = i }).ToArray()
        });
        Assert.Equal(8, loaded.Servers.All.Count);
        Assert.Equal(2, loaded.Warnings.Count);
        Assert.StartsWith("Skipped server 9: at most 8", loaded.Warnings[0]);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("""{"version":2,"servers":[]}""")]
    [InlineData("""{"version":1.0,"servers":[]}""")]
    [InlineData("""{"version":1}""")]
    [InlineData("""{"version":1,"servers":{}}""")]
    [InlineData("""{"version":1,"servers":[],"host":"example.com"}""")]
    [InlineData("""{"version":1,"servers":[{"name":"A","port":1,"port":2}]}""")]
    [InlineData("""{"version":1,"servers":[{"name":"A","port":1,"health":{"path":{}}}]}""")]
    public void IgnoresAFileItCannotTrust(string json)
    {
        string file = Path.Combine(root, LocalServers.FileName);
        File.WriteAllText(file, json);
        var loaded = LocalServers.Load(file);
        Assert.Empty(loaded.Servers.All);
        Assert.Single(loaded.Warnings);
        Assert.StartsWith("Local servers ignored:", loaded.Warnings[0]);
    }

    [Fact]
    public void ReadsAByteOrderMarkAndLimitsTheFileSize()
    {
        string file = Path.Combine(root, LocalServers.FileName);
        Assert.Empty(LocalServers.Load(file).Warnings);
        File.WriteAllText(file, """{"version":1,"servers":[{"name":"A","port":1}]}""", new UTF8Encoding(true));
        Assert.Single(LocalServers.Load(file).Servers.All);
        File.WriteAllText(file, """{"version":1,"servers":[]}""" + new string(' ', LocalServers.MaxConfigurationBytes));
        Assert.Equal("Local servers ignored: the file is larger than 16 KB.", Assert.Single(LocalServers.Load(file).Warnings));
    }

    [Fact]
    public async Task AListeningPortIsUpAndAClosedPortIsDown()
    {
        using var server = new TestServer();
        var up = await Check(server.Port, null);
        Assert.Equal(ServerState.Up, up.State);
        Assert.True(up.LatencyMs >= 0);
        Assert.Equal(new ServerCheck(ServerState.Down, null), await Check(ClosedPort(), null));
        Assert.Equal(new ServerCheck(ServerState.Down, null), await Check(ClosedPort(), "/health"));
        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task FindsAServerThatListensOnlyOnTheIpv6Loopback()
    {
        using var server = new TestServer(address: IPAddress.IPv6Loopback);
        Assert.Equal(ServerState.Up, (await Check(server.Port, null)).State);
        Assert.Equal(ServerState.Up, (await Check(server.Port, "/health")).State);
        Assert.StartsWith("GET /health HTTP/1.1\r\n", Assert.Single(server.Requests));
        Assert.Contains($"\r\nHost: localhost:{server.Port}\r\n", server.Requests.First());
    }

    [Fact]
    public async Task SendsOnePlainGetWithTheConfiguredPath()
    {
        using var server = new TestServer();
        Assert.Equal(ServerState.Up, (await Check(server.Port, "/a/../b/%2e?q=%20&r=/")).State);
        string request = Assert.Single(server.Requests);
        Assert.StartsWith("GET /a/../b/%2e?q=%20&r=/ HTTP/1.1\r\n", request);
        Assert.Contains($"\r\nHost: localhost:{server.Port}\r\n", request);
        foreach (string header in new[] { "Cookie", "Authorization", "Proxy-", "traceparent" })
            Assert.DoesNotContain("\r\n" + header, request, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("HTTP/1.1 204 No Content\r\n\r\n", "up")]
    [InlineData("HTTP/1.0 200 OK\r\n\r\n", "up")]
    [InlineData("HTTP/1.1 304 Not Modified\r\n\r\n", "up")]
    [InlineData("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\n\r\n", "unhealthy")]
    [InlineData("HTTP/1.1 401 Unauthorized\r\nWWW-Authenticate: Basic\r\nContent-Length: 0\r\n\r\n", "unhealthy")]
    [InlineData("HTTP/1.1 503 Unavailable\r\nContent-Length: 0\r\n\r\n", "unhealthy")]
    [InlineData("HTTP/1.1 101 Switching Protocols\r\nConnection: Upgrade\r\nUpgrade: x\r\n\r\n", "unhealthy")]
    [InlineData("SSH-2.0-test\r\n\r\n", "unhealthy")]
    public async Task ReadsOnlyTheStatus(string reply, string expected)
    {
        using var server = new TestServer(reply);
        var result = await Check(server.Port, "/health");
        Assert.Equal(expected, ServersStatusRequest.Describe(result.State));
        Assert.NotNull(result.LatencyMs);
        Assert.Single(server.Requests);
    }

    [Fact]
    public async Task DoesNotFollowRedirectsOrReadTheBody()
    {
        using var target = new TestServer();
        using var redirect = new TestServer(
            $"HTTP/1.1 302 Found\r\nLocation: http://127.0.0.1:{target.Port}/\r\nContent-Length: 0\r\n\r\n");
        Assert.Equal(ServerState.Up, (await Check(redirect.Port, "/")).State);
        Assert.Equal(0, target.Accepted);
        // The promised body never arrives, so a check that read it would run out of time.
        using var slowBody = new TestServer("HTTP/1.1 200 OK\r\nContent-Length: 1000\r\n\r\n");
        Assert.Equal(ServerState.Up, (await Check(slowBody.Port, "/")).State);
    }

    [Fact]
    public async Task AnAcceptedConnectionWithoutAValidReplyIsUnhealthy()
    {
        using var closes = new TestServer("", close: true);
        Assert.Equal(ServerState.Unhealthy, (await Check(closes.Port, "/")).State);
        using var silent = new TestServer(reply: null);
        var result = await Check(silent.Port, "/", seconds: 2);
        Assert.Equal(ServerState.Unhealthy, result.State);
        Assert.NotNull(result.LatencyMs);
    }

    [Fact]
    public void ChecksRunInParallelAndKeepTheOrderOfTheFile()
    {
        var list = new LocalServers([.. Enumerable.Range(1, 8).Select(i => new LocalServer($"S{i}", i, null))]);
        var gates = list.All.Select(_ => new TaskCompletionSource<ServerCheck>()).ToArray();
        int started = 0;
        var results = list.CheckAll((server, token) =>
        {
            // Nothing finishes until every check has started. Then they finish in reverse order.
            if (Interlocked.Increment(ref started) == gates.Length)
                for (int i = gates.Length - 1; i >= 0; i--) gates[i].SetResult(new(ServerState.Up, i));
            return gates[server.Port - 1].Task.WaitAsync(token);
        }, TimeSpan.FromSeconds(30));
        Assert.Equal(Enumerable.Range(0, 8).Select(i => (int?)i), results.Select(result => result.LatencyMs));
    }

    [Fact]
    public void TheBudgetCancelsEveryCheck()
    {
        Assert.InRange(LocalServers.Budget, TimeSpan.FromSeconds(1), TimeSpan.FromMilliseconds(1499));
        var list = new LocalServers([new("A", 1, null), new("B", 2, null)]);
        var results = list.CheckAll(async (_, token) =>
        {
            try { await Task.Delay(Timeout.Infinite, token); }
            catch (OperationCanceledException) { }
            return new(ServerState.Unhealthy, 1);
        }, TimeSpan.FromMilliseconds(50));
        Assert.Equal(2, results.Length);
    }

    private static readonly LocalServers Sample = new(
        [new("Web app", 5173, null), new("API", 8080, "/health"), new("Database", 5432, null)]);

    private static Task<ServerCheck> SampleCheck(LocalServer server, CancellationToken token) =>
        Task.FromResult(server.Name switch
        {
            "Web app" => new ServerCheck(ServerState.Up, 3),
            "API" => new ServerCheck(ServerState.Unhealthy, 41),
            _ => new ServerCheck(ServerState.Down, null)
        });

    private static ProbeProtocol.Reply? Send(IDevRequest handler, byte[] request) =>
        new ProbeProtocol(dev: new DevRequests(handler)).Respond(request, authenticated: true,
            session: new HostSnapshot(false, 1), projects: new ProjectSelection(WorkspaceRegistry.Empty, _ => true));

    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, name + ".json"));

    [Fact]
    public void RepliesWithTheContractAndKeepsPortsAndPathsOnThePc()
    {
        var reply = Send(new ServersStatusRequest(Sample, SampleCheck), Fixture("servers_status"));
        Assert.NotNull(reply);
        Assert.True(reply.KeepOpen);
        Assert.Empty(reply.LogMessage);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Fixture("servers_status_ack")), JsonNode.Parse(reply.Body)));
        Assert.Null(((IDevRequest)new ServersStatusRequest(Sample)).Permission);
    }

    [Fact]
    public void AnEmptyListIsOkAndAFailedCheckCarriesNoData()
    {
        var empty = Send(new ServersStatusRequest(LocalServers.Empty), Fixture("servers_status"))!;
        var data = JsonNode.Parse(empty.Body)!;
        Assert.Equal("ok", data["status"]!.GetValue<string>());
        Assert.Empty(data["data"]!["servers"]!.AsArray());

        var failed = Send(new ServersStatusRequest(Sample,
            (_, _) => throw new InvalidOperationException("private detail")), Fixture("servers_status"))!;
        Assert.True(failed.KeepOpen);
        Assert.Equal("""{"version":1,"type":"servers_status_ack","requestId":"5c0d2f6e-8a1b-4f3a-9d27-3b6e1c4a7f90","status":"failed"}""",
            Encoding.UTF8.GetString(failed.Body));
        Assert.DoesNotContain("private detail", failed.LogMessage);
    }

    [Fact]
    public void ARequestWithAnyOtherFieldClosesTheConnectionWithoutChecking()
    {
        int checks = 0;
        var handler = new ServersStatusRequest(Sample, (server, token) =>
        {
            Interlocked.Increment(ref checks);
            return SampleCheck(server, token);
        });
        string request = Encoding.UTF8.GetString(Fixture("servers_status")).TrimEnd();
        foreach (string extra in new[] { "\"port\":80", "\"host\":\"example.com\"", "\"name\":\"API\"" })
            Assert.Null(Send(handler, Encoding.UTF8.GetBytes(request[..^1] + "," + extra + "}")));
        Assert.Equal(0, checks);
    }

    [Fact]
    public void EightNamesOfTheLongestUnicodeFitTheReplyFrame()
    {
        // No letter or digit that a name allows takes more than three bytes in a reply.
        var allowed = new string([.. Enumerable.Range(0, char.MaxValue + 1).Select(i => (char)i).Where(char.IsLetterOrDigit)]);
        foreach (char c in allowed)
        {
            // Two quotes around at most three bytes.
            Assert.True(JsonSerializer.SerializeToUtf8Bytes(c.ToString(), ProbeProtocol.DisplayReplyOptions).Length <= 5,
                $"U+{(int)c:X4}");
        }
        var names = Enumerable.Range(0, 8).Select(i => (char)('一' + i) + new string('漢', 31)).ToArray();
        Assert.All(names, name => Assert.True(WorkspaceRegistry.IsName(name) && name.Length == 32));
        var list = new LocalServers([.. names.Select((name, i) => new LocalServer(name, i + 1, null))]);
        var reply = Send(new ServersStatusRequest(list,
            (_, _) => Task.FromResult(new ServerCheck(ServerState.Unhealthy, int.MaxValue))), Fixture("servers_status"));
        Assert.InRange(reply!.Body.Length, ProbeProtocol.MaxBytes + 1, ServersStatusRequest.ReplyBytes);
    }

    [Fact]
    public void TheConsoleListsNamesPortsPathsAndState()
    {
        var console = new CommandDispatcher(new ServerCommands(Sample, SampleCheck));
        Assert.Equal(string.Join(Environment.NewLine,
            "Web app: port 5173, no health path, up (3 ms)",
            "API: port 8080, health /health, unhealthy (41 ms)",
            "Database: port 5432, no health path, down"), console.Dispatch("server.list").Message);
        Assert.StartsWith("No local servers registered.",
            new CommandDispatcher(new ServerCommands(LocalServers.Empty)).Dispatch("server.list").Message);
        Assert.StartsWith("Unknown command.", console.Dispatch("server.list API").Message);
    }

    private LocalServerConfiguration Load(object configuration)
    {
        string file = Path.Combine(root, LocalServers.FileName);
        File.WriteAllText(file, JsonSerializer.Serialize(configuration));
        return LocalServers.Load(file);
    }
}
