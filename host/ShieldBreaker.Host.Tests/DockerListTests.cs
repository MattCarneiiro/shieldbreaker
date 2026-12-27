using System.IO.Pipes;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace ShieldBreaker.Host.Tests;

/// <summary>Stands in for the Docker Engine transport, so tests never need Docker.</summary>
internal sealed class FakeDocker : HttpMessageHandler
{
    internal List<string> Calls { get; } = [];
    internal Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> Answer { get; set; }

    internal FakeDocker(string containers = "[]") => Answer = (_, _) => Json(containers);

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        lock (Calls) Calls.Add($"{request.Method} {request.RequestUri!.PathAndQuery}");
        return Answer(request, token);
    }

    internal static Task<HttpResponseMessage> Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });

    /// <summary>The full ID whose first twelve characters spell the number in hex.</summary>
    internal static string Id(long number) => number.ToString("x12") + new string('0', 52);

    /// <summary>One entry with the extra fields that Docker also returns and the Host must not send.</summary>
    internal static string Container(long number, string name, string state, string image = "alpine:3") =>
        new JsonObject
        {
            ["Id"] = Id(number), ["Names"] = new JsonArray("/" + name), ["Image"] = image,
            ["State"] = state, ["Command"] = "secret-command", ["Labels"] = new JsonObject { ["secret-label"] = "1" },
            ["Mounts"] = new JsonArray("secret-mount"), ["Ports"] = new JsonArray(5432)
        }.ToJsonString();

    internal static string List(params string[] entries) => "[" + string.Join(',', entries) + "]";
}

public class DockerListTests
{
    private const string RequestId = "4c1f0c2a-6b1e-4f0e-9a7d-2f1b6a9c3d10";

    [Fact]
    public void RepliesWithTheContractAndKeepsOtherDetailsOnTheHost()
    {
        var docker = new FakeDocker(FakeDocker.List(
            FakeDocker.Container(0xa1b2c3d4e5f6, "database", "exited", "postgres:17"),
            FakeDocker.Container(0x3f2a9c1b7d4e, "web", "running", "nginx:alpine")));
        var reply = Send(docker, Fixture("docker_list"), out string log);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Fixture("docker_list_ack")), reply));
        Assert.DoesNotContain("secret", reply.ToJsonString());
        Assert.Equal("Tablet docker_list: sent 2 of 2 containers.", log);
        Assert.Equal(["GET /containers/json?all=true"], docker.Calls);
    }

    [Fact]
    public void BlockedOrMalformedRequestsNeverReachDocker()
    {
        var docker = new FakeDocker();
        var dev = new DevRequests(new DockerListRequest(new DockerEngine(docker), new DockerListed()));
        var protocol = new ProbeProtocol(dev: dev);
        Assert.Equal("docker.read", Assert.Single(dev.Permissions).Id);
        Assert.Contains("\"status\":\"blocked\"", Encoding.UTF8.GetString(Respond(Fixture("docker_list"))!.Body));
        dev.SetAllowed("docker.read", true);
        foreach (string extra in new[] { "\"all\":\"true\",", "\"host\":\"tcp://example.invalid\",", "\"type\":\"docker_list\"," })
            Assert.Null(Respond(Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(Fixture("docker_list")).Replace("{", "{" + extra))));
        Assert.Empty(docker.Calls);

        ProbeProtocol.Reply? Respond(byte[] message) => protocol.Respond(message, authenticated: true,
            session: new HostSnapshot(false, 1), projects: new ProjectSelection(WorkspaceRegistry.Empty, _ => true));
    }

    [Fact]
    public void CleansNamesAndImagesAndMapsUnknownStates()
    {
        var items = DockerEngine.Parse(Encoding.UTF8.GetBytes(FakeDocker.List(
            FakeDocker.Container(1, "a\u001b[31m\nb", "Running", "i\u009fmage"),
            FakeDocker.Container(2, new string('n', 80), "healthy", new string('i', 200)),
            FakeDocker.Container(3, "", "dead", ""),
            FakeDocker.Container(4, new string('x', 63) + "😀", "paused"),
            $$"""{"Id":"{{FakeDocker.Id(5)}}","Names":["/other/alias","/linked"],"Image":"a","State":"created"}""",
            $$"""{"Id":"{{FakeDocker.Id(6)}}","Names":[],"Image":"a","State":"removing"}""")))!;
        var byId = items.ToDictionary(item => item.Id[^1]);
        Assert.Equal(("a?[31m?b", "i?mage", "unknown"), (byId['1'].Name, byId['1'].Image, byId['1'].State));
        Assert.Equal((new string('n', 64), new string('i', 96), "unknown"), (byId['2'].Name, byId['2'].Image, byId['2'].State));
        Assert.Equal(("000000000003", "unknown", "dead"), (byId['3'].Name, byId['3'].Image, byId['3'].State));
        Assert.Equal(new string('x', 63), byId['4'].Name);
        Assert.Equal("linked", byId['5'].Name);
        Assert.Equal("000000000006", byId['6'].Name);
    }

    [Fact]
    public void SortsRunningFirstThenByNameAndCapsTheList()
    {
        var entries = Enumerable.Range(0, 30)
            .Select(i => FakeDocker.Container(i, $"c{i:00}", i == 29 ? "running" : "exited")).ToArray();
        var reply = Send(new FakeDocker(FakeDocker.List(entries)), Fixture("docker_list"), out _);
        var containers = reply["data"]!["containers"]!.AsArray();
        Assert.Equal(24, containers.Count);
        Assert.True(reply["data"]!["truncated"]!.GetValue<bool>());
        Assert.Equal(["c29", "c00", "c01"], containers.Take(3).Select(item => item!["name"]!.GetValue<string>()));
    }

    [Fact]
    public void ShortensTheListToFitItsFrame()
    {
        var entries = Enumerable.Range(0, 24)
            .Select(i => FakeDocker.Container(i, new string('n', 64), "running", new string('i', 96))).ToArray();
        var engine = new DockerEngine(new FakeDocker(FakeDocker.List(entries)));
        var dev = new DevRequests(new DockerListRequest(engine, new DockerListed()));
        dev.SetAllowed("docker.read", true);
        var reply = new ProbeProtocol(dev: dev).Respond(Fixture("docker_list"), authenticated: true,
            session: new HostSnapshot(false, 1), projects: new ProjectSelection(WorkspaceRegistry.Empty, _ => true))!;
        Assert.InRange(reply.Body.Length, 3500, 4096);
        var data = JsonNode.Parse(reply.Body)!["data"]!;
        Assert.InRange(data["containers"]!.AsArray().Count, 10, 23);
        Assert.True(data["truncated"]!.GetValue<bool>());
    }

    [Fact]
    public void AnEmptyEngineIsAnEmptyList()
    {
        var data = Send(new FakeDocker(), Fixture("docker_list"), out _)["data"]!;
        Assert.Empty(data["containers"]!.AsArray());
        Assert.False(data["truncated"]!.GetValue<bool>());
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[1]")]
    [InlineData("[")]
    [InlineData("""[{"Id":"abc","Names":["/a"],"Image":"a","State":"running"}]""")]
    [InlineData("""[{"Id":"../../../../../../../../../../../../../../../../../../../../../x","Names":["/a"],"Image":"a","State":"running"}]""")]
    [InlineData("""[{"Names":["/a"],"Image":"a","State":"running"}]""")]
    public void MalformedEngineRepliesFail(string body)
    {
        var reply = Send(new FakeDocker(body), Fixture("docker_list"), out string log);
        Assert.Equal("failed", reply["status"]!.GetValue<string>());
        Assert.Null(reply["data"]);
        Assert.Equal("Tablet docker_list: failed.", log);
    }

    [Fact]
    public void BoundsTheResponseAndReportsEngineFailures()
    {
        var docker = new FakeDocker("[" + new string(' ', 1024 * 1024) + "]");
        var engine = new DockerEngine(docker);
        Assert.Equal("failed", engine.List().Status);
        docker.Answer = (_, _) => FakeDocker.Json("[]", HttpStatusCode.NotFound);
        Assert.Equal("failed", engine.List().Status);
        foreach (var status in new[] { HttpStatusCode.InternalServerError, HttpStatusCode.BadGateway, HttpStatusCode.ServiceUnavailable })
        {
            docker.Answer = (_, _) => FakeDocker.Json("{}", status);
            Assert.Equal("docker_unavailable", engine.List().Status);
        }
        docker.Answer = (_, _) => throw new HttpRequestException(HttpRequestError.ConnectionError);
        Assert.Equal("docker_unavailable", engine.List().Status);
        docker.Answer = (_, _) => throw new HttpRequestException(HttpRequestError.ResponseEnded);
        Assert.Equal("failed", engine.List().Status);
    }

    [Fact]
    public void GivesUpWithinItsTimeBudget()
    {
        var silent = new TaskCompletionSource<HttpResponseMessage>();
        var docker = new FakeDocker { Answer = (_, _) => silent.Task };
        Assert.Equal("failed", new DockerEngine(docker, TimeSpan.FromMilliseconds(100)).List().Status);
    }

    [Fact]
    public async Task ReadsTheEngineThroughANamedPipe()
    {
        // A private pipe name. The test never touches the real Docker pipe.
        string name = "shieldbreaker-test-" + Guid.NewGuid().ToString("N");
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous);
        var serving = Task.Run(async () =>
        {
            await pipe.WaitForConnectionAsync(limit.Token);
            var buffer = new byte[4096];
            var request = new StringBuilder();
            while (!request.ToString().Contains("\r\n\r\n"))
            {
                int read = await pipe.ReadAsync(buffer, limit.Token);
                if (read == 0) break;
                request.Append(Encoding.ASCII.GetString(buffer, 0, read));
            }
            string body = FakeDocker.List(FakeDocker.Container(13, "pipe-test", "running"));
            await pipe.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\n" +
                $"Content-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}"), limit.Token);
            await pipe.FlushAsync(limit.Token);
            return request.ToString();
        });

        var result = new DockerEngine(DockerEngine.PipeTransport(name), TimeSpan.FromSeconds(5)).List();

        Assert.StartsWith("GET /containers/json?all=true HTTP/1.1\r\n", await serving);
        Assert.Equal("ok", result.Status);
        Assert.Equal("pipe-test", Assert.Single(result.Items).Name);
    }

    [Fact]
    public void AMissingPipeMeansDockerIsUnavailable()
    {
        var engine = new DockerEngine(DockerEngine.PipeTransport("shieldbreaker-test-missing-" + Guid.NewGuid().ToString("N")),
            TimeSpan.FromSeconds(5));
        Assert.Equal("docker_unavailable", engine.List().Status);
    }

    private static JsonNode Send(FakeDocker docker, byte[] message, out string log)
    {
        var dev = new DevRequests(new DockerListRequest(new DockerEngine(docker), new DockerListed()));
        dev.SetAllowed("docker.read", true);
        var reply = new ProbeProtocol(dev: dev).Respond(message, authenticated: true,
            session: new HostSnapshot(false, 1), projects: new ProjectSelection(WorkspaceRegistry.Empty, _ => true));
        Assert.NotNull(reply);
        Assert.True(reply.KeepOpen);
        Assert.Contains(RequestId, Encoding.UTF8.GetString(reply.Body));
        log = reply.LogMessage;
        return JsonNode.Parse(reply.Body)!;
    }

    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, name + ".json"));
}
