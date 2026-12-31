using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ShieldBreaker.Host.Commands;

namespace ShieldBreaker.Host.Tests;

public class DevRequestsTests
{
    private sealed class Echo(DevPermission? permission = null, int size = 1) : IDevRequest
    {
        internal int Runs;
        public string Type { get; init; } = "echo";
        public bool Repeats { get; init; }
        public DevPermission? Permission => permission;
        public bool IsValid(JsonElement root, int extraFields) =>
            extraFields == 1 && root.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String;
        public DevReply Respond(JsonElement root, DevSession session)
        {
            Runs++;
            return new("ok", new { text = new string('x', size), wifi = session.Wifi }, "Echoed.");
        }
    }

    private static readonly DevPermission Grant = new("echo.run", "Echo text.");
    private static ProjectSelection Projects() => new(WorkspaceRegistry.Empty, _ => true);
    private static byte[] Request(string extra = ",\"text\":\"hi\"") => Encoding.UTF8.GetBytes(
        "{\"version\":1,\"type\":\"echo\",\"requestId\":\"2bf9f0aa-6f3e-4d1c-9a55-0c6a8b0a4a11\"" + extra + "}");

    [Fact]
    public void OnlyEstablishedAuthenticatedSessionsReachAHandler()
    {
        var echo = new Echo();
        var protocol = new ProbeProtocol(dev: new DevRequests(echo));
        Assert.Null(protocol.Respond(Request(), projects: Projects()));
        Assert.Null(protocol.Respond(Request(), authenticated: true, projects: Projects()));
        Assert.Null(protocol.Respond(Request(), session: new HostSnapshot(false, 1), projects: Projects()));
        Assert.Equal(0, echo.Runs);
        var reply = protocol.Respond(Request(), authenticated: true, session: new HostSnapshot(true, 1), projects: Projects());
        Assert.NotNull(reply);
        Assert.True(reply.KeepOpen);
        Assert.Equal("Echoed.", reply.LogMessage);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(reply.Body), JsonNode.Parse(
            """{"version":1,"type":"echo_ack","requestId":"2bf9f0aa-6f3e-4d1c-9a55-0c6a8b0a4a11","status":"ok","data":{"text":"x","wifi":true}}""")));
    }

    [Fact]
    public void ARequestThatTheTabletRepeatsLogsItsRefusalOnceUntilAGrantChanges()
    {
        var dev = new DevRequests(new Echo(Grant), new Echo(Grant) { Type = "again", Repeats = true });
        const string id = "2bf9f0aa-6f3e-4d1c-9a55-0c6a8b0a4a11";
        Assert.NotEqual("", Log("echo"));
        Assert.NotEqual("", Log("echo"));
        Assert.Equal("Tablet again: blocked. Needs dev.allow echo.run.", Log("again"));
        Assert.Equal("", Log("again"));
        dev.SetAllowed("echo.run", true);
        dev.SetAllowed("echo.run", false);
        Assert.NotEqual("", Log("again"));

        string Log(string type)
        {
            using var body = JsonDocument.Parse($$"""{"version":1,"type":"{{type}}","requestId":"{{id}}","text":"hi"}""");
            var reply = dev.Respond(type, body.RootElement, 4, Guid.Parse(id), new(Projects(), false))!;
            Assert.Contains("\"status\":\"blocked\"", Encoding.UTF8.GetString(reply.Body));
            return reply.LogMessage;
        }
    }

    [Fact]
    public void AGrantStartsBlockedAndFollowsTheConsole()
    {
        var echo = new Echo(Grant);
        var dev = new DevRequests(echo);
        var protocol = new ProbeProtocol(dev: dev);
        var console = new CommandDispatcher(new DevCommands(dev));
        Assert.Contains("\"status\":\"blocked\"", Send());
        Assert.Equal(0, echo.Runs);
        Assert.Equal("echo.run [blocked] Echo text.", console.Dispatch("dev.list").Message);
        console.Dispatch("dev.allow echo.run");
        Assert.Contains("\"status\":\"ok\"", Send());
        console.Dispatch("dev.revoke echo.run");
        Assert.Contains("\"status\":\"blocked\"", Send());
        Assert.Equal(1, echo.Runs);
        Assert.False(dev.SetAllowed("other.run", true));

        string Send() => Encoding.UTF8.GetString(protocol.Respond(Request(), authenticated: true,
            session: new HostSnapshot(false, 1), projects: Projects())!.Body);
    }

    [Fact]
    public void MalformedRequestsAndOversizedRepliesCloseTheConnection()
    {
        var echo = new Echo();
        var protocol = new ProbeProtocol(dev: new DevRequests(echo));
        foreach (string extra in new[] { "", ",\"text\":1", ",\"text\":\"a\",\"more\":1", ",\"text\":\"a\",\"text\":\"b\"" })
            Assert.Null(protocol.Respond(Request(extra), authenticated: true, session: new HostSnapshot(false, 1), projects: Projects()));
        Assert.Equal(0, echo.Runs);
        Assert.Null(new ProbeProtocol(dev: new DevRequests(new Echo(size: 2000))).Respond(Request(), authenticated: true,
            session: new HostSnapshot(false, 1), projects: Projects()));
    }

    [Fact]
    public void FitKeepsTheLongestPrefixWithinTheFrame()
    {
        var items = Enumerable.Repeat(new string('漢', 30), 40).ToArray();
        var kept = DevRequests.Fit("echo", items, 1024, part => new DevReply("ok", new { items = part }));
        Assert.InRange(kept.Length, 8, 10);
        Assert.Empty(DevRequests.Fit("echo", [new string('x', 2000)], 1024, part => new DevReply("ok", new { items = part })));
    }
}
