using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace ShieldBreaker.Host.Tests;

public class DockerControlTests
{
    private const long Web = 0x3f2a9c1b7d4e;
    private const string WebId = "3f2a9c1b7d4e";

    /// <summary>One Host with both Docker requests granted. Each ProjectSelection stands for one socket.</summary>
    private sealed class Host
    {
        internal string State = "running";
        internal FakeDocker Docker { get; } = new();
        internal StringWriter Console { get; } = new();
        internal DockerControlRequest Control { get; }
        internal DevRequests Dev { get; }
        internal ProjectSelection Socket { get; } = NewSocket();
        internal Func<CancellationToken, Task<HttpResponseMessage>> Post = _ => FakeDocker.Json("", HttpStatusCode.NoContent);
        private readonly ProbeProtocol protocol;

        internal Host(TimeSpan? controlBudget = null)
        {
            Docker.Answer = (request, token) => request.Method == HttpMethod.Post ? Post(token)
                : FakeDocker.Json(FakeDocker.List(FakeDocker.Container(Web, "web", State)));
            var engine = new DockerEngine(Docker, controlBudget: controlBudget);
            var listed = new DockerListed();
            Control = new DockerControlRequest(engine, listed, TextWriter.Synchronized(Console));
            Dev = new DevRequests(new DockerListRequest(engine, listed), Control);
            Dev.SetAllowed("docker.read", true);
            Dev.SetAllowed("docker.control", true);
            protocol = new ProbeProtocol(dev: Dev);
        }

        internal static ProjectSelection NewSocket() => new(WorkspaceRegistry.Empty, _ => true);

        internal ProbeProtocol.Reply? Respond(byte[] message, ProjectSelection? socket = null) => protocol.Respond(message,
            authenticated: true, session: new HostSnapshot(false, 1), projects: socket ?? Socket);

        internal void List(ProjectSelection? socket = null) => Assert.NotNull(Respond(Fixture("docker_list"), socket));

        internal string Send(string operation = "stop", string container = WebId, ProjectSelection? socket = null)
        {
            var reply = Respond(Encoding.UTF8.GetBytes(Request(operation, container)), socket);
            Assert.NotNull(reply);
            var root = JsonNode.Parse(reply.Body)!.AsObject();
            Assert.Equal(4, root.Count);
            return root["status"]!.GetValue<string>();
        }

        internal int Posts => Docker.Calls.Count(call => call.StartsWith("POST ", StringComparison.Ordinal));
    }

    private static string Request(string operation, string container) =>
        "{\"version\":1,\"type\":\"docker_control\",\"requestId\":\"9e4b7a21-3c5d-4f8a-b1e6-7d0c2a9f4b53\"," +
        $"\"container\":\"{container}\",\"operation\":\"{operation}\"}}";

    [Fact]
    public async Task AcceptsTheContractAndRunsItInTheBackground()
    {
        var host = new Host();
        var release = new TaskCompletionSource<HttpResponseMessage>();
        host.Post = _ => release.Task;
        host.List();

        var reply = host.Respond(Fixture("docker_control"))!;

        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Fixture("docker_control_ack")), JsonNode.Parse(reply.Body)));
        Assert.Equal("Tablet docker_control: stop requested for web.", reply.LogMessage);
        Assert.Empty(host.Console.ToString());
        var idle = host.Control.WhenIdle();
        Assert.False(idle.IsCompleted);
        // One operation at a time per container, also for a new connection.
        Assert.Equal("busy", host.Send("restart"));
        var other = Host.NewSocket();
        host.List(other);
        Assert.Equal("busy", host.Send("stop", socket: other));

        release.SetResult(new HttpResponseMessage(HttpStatusCode.NoContent));
        await idle.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal("Docker stop web: done." + Environment.NewLine, host.Console.ToString());
        Assert.Equal($"POST /containers/{FakeDocker.Id(Web)}/stop", Assert.Single(host.Docker.Calls, call => call.StartsWith('P')));
        host.Post = _ => FakeDocker.Json("", HttpStatusCode.NoContent);
        Assert.Equal("requested", host.Send("restart"));
        await host.Control.WhenIdle().WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Theory]
    [InlineData("start", "created", "requested")]
    [InlineData("start", "exited", "requested")]
    [InlineData("start", "running", "not_applicable")]
    [InlineData("start", "paused", "not_applicable")]
    [InlineData("stop", "running", "requested")]
    [InlineData("stop", "exited", "not_applicable")]
    [InlineData("stop", "paused", "not_applicable")]
    [InlineData("restart", "running", "requested")]
    [InlineData("restart", "created", "not_applicable")]
    [InlineData("restart", "restarting", "not_applicable")]
    public async Task ActsOnlyWhenTheCurrentStateAllowsIt(string operation, string state, string expected)
    {
        var host = new Host();
        host.List();
        // The state is read again, so the list on the tablet does not decide.
        host.State = state;

        Assert.Equal(expected, host.Send(operation));
        await host.Control.WhenIdle().WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(expected == "requested" ? 1 : 0, host.Posts);
    }

    [Fact]
    public void AcceptsOnlyContainersFromThisSocketsLatestList()
    {
        var host = new Host();
        Assert.Equal("not_found", host.Send());
        Assert.Empty(host.Docker.Calls);
        host.List();
        Assert.Equal("not_found", host.Send(container: "a1b2c3d4e5f6"));
        Assert.Equal("not_found", host.Send(socket: Host.NewSocket()));

        // A later list that fails or no longer has the container replaces the earlier one.
        var answer = host.Docker.Answer;
        host.Docker.Answer = (_, _) => throw new HttpRequestException(HttpRequestError.ConnectionError);
        host.List();
        host.Docker.Answer = answer;
        Assert.Equal("not_found", host.Send());
        host.List();
        host.Docker.Answer = (_, _) => FakeDocker.Json("[]");
        host.List();
        host.Docker.Answer = answer;
        Assert.Equal("not_found", host.Send());
        Assert.Equal(0, host.Posts);
    }

    [Fact]
    public void ResolvesTheContainerAgainBeforeActing()
    {
        var host = new Host();
        host.List();
        host.Docker.Answer = (_, _) => FakeDocker.Json("[]");
        Assert.Equal("not_found", host.Send());
        // Another container whose ID only shares the short prefix is not the one that was listed.
        host.Docker.Answer = (_, _) => FakeDocker.Json(FakeDocker.List(FakeDocker.Container(Web, "web", "running")
            .Replace(FakeDocker.Id(Web), WebId + new string('1', 52))));
        Assert.Equal("not_found", host.Send());
        host.Docker.Answer = (_, _) => throw new HttpRequestException(HttpRequestError.ConnectionError);
        Assert.Equal("docker_unavailable", host.Send());
        host.Docker.Answer = (_, _) => FakeDocker.Json("{}");
        Assert.Equal("failed", host.Send());
        Assert.Equal(0, host.Posts);
    }

    [Fact]
    public void ControlHasItsOwnGrant()
    {
        var host = new Host();
        Assert.Equal(["docker.control", "docker.read"], host.Dev.Permissions.Select(permission => permission.Id));
        host.List();
        host.Dev.SetAllowed("docker.control", false);
        int calls = host.Docker.Calls.Count;

        Assert.Equal("blocked", host.Send());

        Assert.Equal(calls, host.Docker.Calls.Count);
    }

    [Fact]
    public void MalformedRequestsCloseTheConnectionWithoutCallingDocker()
    {
        var host = new Host();
        host.List();
        int calls = host.Docker.Calls.Count;
        string valid = Request("stop", WebId);
        foreach (string message in new[]
        {
            Request("kill", WebId), Request("remove", WebId), Request("Stop", WebId), Request("", WebId),
            Request("stop", "web"), Request("stop", "3F2A9C1B7D4E"), Request("stop", WebId + "0"),
            Request("stop", "../../images"), Request("stop", FakeDocker.Id(Web)),
            valid.Replace("\"stop\"", "1"), valid.Replace($"\"{WebId}\"", "null"),
            valid.Replace(",\"operation\":\"stop\"", ""), valid.Replace("\"operation\"", "\"signal\""),
            valid.Replace("}", ",\"force\":\"true\"}"), valid.Replace("}", ",\"operation\":\"start\"}")
        }) Assert.Null(host.Respond(Encoding.UTF8.GetBytes(message)));
        Assert.Equal(calls, host.Docker.Calls.Count);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotModified, "already in that state")]
    [InlineData(HttpStatusCode.NotFound, "the container no longer exists")]
    [InlineData(HttpStatusCode.InternalServerError, "failed with HTTP 500")]
    public async Task LogsTheOutcomeOnTheConsole(HttpStatusCode status, string outcome)
    {
        var host = new Host();
        host.Post = _ => FakeDocker.Json("{\"message\":\"private engine text\"}", status);
        host.List();

        Assert.Equal("requested", host.Send());
        await host.Control.WhenIdle().WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal($"Docker stop web: {outcome}." + Environment.NewLine, host.Console.ToString());
    }

    [Fact]
    public async Task EngineFailuresAndTheTimeLimitEndTheOperation()
    {
        var host = new Host(TimeSpan.FromMilliseconds(100));
        var silent = new TaskCompletionSource<HttpResponseMessage>();
        host.List();
        foreach (var (post, outcome) in new (Func<CancellationToken, Task<HttpResponseMessage>>, string)[]
        {
            (_ => silent.Task, "no answer in time, check the container in Docker"),
            (_ => throw new HttpRequestException(HttpRequestError.ConnectionError), "Docker is unavailable"),
            (_ => throw new HttpRequestException(HttpRequestError.ResponseEnded), "failed, check the container in Docker")
        })
        {
            host.Post = post;
            host.Console.GetStringBuilder().Clear();
            Assert.Equal("requested", host.Send());
            await host.Control.WhenIdle().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal($"Docker stop web: {outcome}." + Environment.NewLine, host.Console.ToString());
        }
        Assert.Equal(3, host.Posts);
    }

    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, name + ".json"));
}
