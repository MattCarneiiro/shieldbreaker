using System.Text.Json;
using System.Text.Json.Nodes;

namespace ShieldBreaker.Host.Tests;

public class RemoteActionTests
{
    private readonly ActionRegistry registry = ActionRegistry.CreateDemo();
    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, name + ".json"));
    private static byte[] Request(Guid id, string actionId = "counter.increment") =>
        JsonSerializer.SerializeToUtf8Bytes(new { version = 1, type = "execute", requestId = id, actionId });

    private static ProbeProtocol.Reply Send(ProbeProtocol protocol, byte[] request, string expected, bool wifi = false)
    {
        var reply = protocol.Respond(request, !wifi, true, new HostSnapshot(wifi, 5));
        Assert.NotNull(reply);
        Assert.True(reply.KeepOpen);
        using var body = JsonDocument.Parse(reply.Body);
        Assert.Equal(expected, body.RootElement.GetProperty("status").GetString());
        return reply;
    }

    [Fact]
    public void OnlyAnOpenPairedSessionCanExecuteAndDuplicateIdsNeverRunTwice()
    {
        var protocol = new ProbeProtocol(registry);
        var request = Fixture("execute");
        registry.SetAllowed("counter.increment", true);
        registry.SetAllowed("counter.reset", true);
        Assert.Null(protocol.Respond(request));
        Assert.Null(protocol.Respond(request, authenticated: true));
        Assert.Null(protocol.Respond(request, session: new HostSnapshot(false, 1)));
        var reply = Send(protocol, request, "executed");
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Fixture("execute_ack")), JsonNode.Parse(reply.Body)));
        Assert.Contains("Counter: 1", reply.LogMessage);
        Send(protocol, request, "duplicate");
        var id = JsonNode.Parse(request)!["requestId"]!.GetValue<Guid>();
        Send(protocol, Request(id, "counter.reset"), "duplicate");
        Assert.Equal("Counter: 2", registry.TryRun("counter.increment"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LiveGrantsAreIndependentAndDeniedIdsStayConsumed(bool wifi)
    {
        var protocol = new ProbeProtocol(registry);
        var request = Request(Guid.NewGuid());
        Send(protocol, request, "denied", wifi);
        registry.SetAllowed("counter.increment", true);
        Send(protocol, request, "duplicate", wifi);
        Assert.Contains("Counter: 1", Send(protocol, Request(Guid.NewGuid()), "executed", wifi).LogMessage);
        Send(protocol, Request(Guid.NewGuid(), "counter.reset"), "denied", wifi);
        registry.SetAllowed("counter.increment", false);
        Send(protocol, Request(Guid.NewGuid()), "denied", wifi);
        registry.SetAllowed("counter.reset", true);
        Assert.Contains("Counter: 0", Send(protocol, Request(Guid.NewGuid(), "counter.reset"), "executed", wifi).LogMessage);
    }

    [Fact]
    public void InvalidFramesCannotReachTheRegistry()
    {
        var protocol = new ProbeProtocol(registry);
        registry.SetAllowed("counter.increment", true);
        var valid = System.Text.Encoding.UTF8.GetString(Fixture("execute"));
        foreach (var invalid in new[]
        {
            valid.Replace("counter.increment", "host.exit"), valid.Replace("counter.increment", "Counter.increment"),
            valid.Replace("counter.increment", "action.allow counter.increment"),
            valid.Replace("counter.increment", "local.triangle"), valid.Replace("execute", "execute_ack"),
            valid.Replace("{", "{\"args\":[],"),
            valid.Replace("{", "{\"actionId\":\"counter.increment\","),
            valid.Replace("abbbf18d", "bad")
        })
            Assert.Null(protocol.Respond(System.Text.Encoding.UTF8.GetBytes(invalid), authenticated: true,
                session: new HostSnapshot(false, 3)));
        Assert.Equal("Counter: 1", registry.TryRun("counter.increment"));
    }

    [Fact]
    public void FullHistoryRefusesNewWorkWithoutEvictingEarlyRequests()
    {
        var protocol = new ProbeProtocol(registry);
        var first = Request(Guid.NewGuid());
        Send(protocol, first, "denied");
        for (int i = 1; i < ProbeProtocol.MaxActionRequests; i++)
            Send(protocol, Request(Guid.NewGuid()), "denied");
        registry.SetAllowed("counter.increment", true);
        Send(protocol, first, "duplicate");
        Send(protocol, Request(Guid.NewGuid()), "limit");
        Assert.Equal("Counter: 1", registry.TryRun("counter.increment"));
    }
}
