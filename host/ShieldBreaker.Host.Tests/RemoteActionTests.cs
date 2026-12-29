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
        Assert.Equal(2L, registry.TryRun("counter.increment")?.CounterValue);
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
        Assert.Equal(1L, registry.TryRun("counter.increment")?.CounterValue);
    }

    [Fact]
    public void FeedbackIsTheResultOfThisRequestEvenIfTheConsoleRunsNext()
    {
        var protocol = new ProbeProtocol(registry);
        registry.SetAllowed("counter.increment", true);
        registry.SetAllowed("counter.reset", true);
        registry.TryRun("counter.increment");
        var request = Fixture("execute_feedback");
        var reply = Send(protocol, request, "executed");
        registry.TryRun("counter.increment");
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Fixture("execute_feedback_ack")), JsonNode.Parse(reply.Body)));
        var duplicate = Send(protocol, request, "duplicate");
        Assert.Null(JsonNode.Parse(duplicate.Body)!["counterValue"]);
        var reset = JsonSerializer.SerializeToUtf8Bytes(new
        {
            version = 1, type = "execute", requestId = Guid.NewGuid(), actionId = "counter.reset", feedback = "counter"
        });
        var cleared = Send(protocol, reset, "executed", wifi: true);
        Assert.Equal(0L, JsonNode.Parse(cleared.Body)!["counterValue"]!.GetValue<long>());
    }

    [Fact]
    public void FeedbackCannotDiscloseOutputOrBypassTheGrant()
    {
        var request = Fixture("execute_feedback");
        var protocol = new ProbeProtocol(registry);
        var denied = Send(protocol, request, "denied");
        Assert.Null(JsonNode.Parse(denied.Body)!["counterValue"]);
        var custom = new ActionRegistry(new ActionDefinition("counter.increment", "Test.",
            () => new ActionOutcome("console-only", 42)));
        custom.SetAllowed("counter.increment", true);
        var reply = Send(new ProbeProtocol(custom), request, "executed");
        Assert.DoesNotContain("console-only", System.Text.Encoding.UTF8.GetString(reply.Body));
        Assert.Equal(42L, JsonNode.Parse(reply.Body)!["counterValue"]!.GetValue<long>());
    }

    [Theory]
    [InlineData("\"output\"")]
    [InlineData("true")]
    [InlineData("null")]
    [InlineData("\"counter\",\"counterValue\":1")]
    public void InvalidFeedbackIsRejectedBeforeExecution(string value)
    {
        var protocol = new ProbeProtocol(registry);
        registry.SetAllowed("counter.increment", true);
        var input = System.Text.Encoding.UTF8.GetString(Fixture("execute_feedback")).Replace("\"counter\"", value);
        Assert.Null(protocol.Respond(System.Text.Encoding.UTF8.GetBytes(input), authenticated: true,
            session: new HostSnapshot(false, 1)));
        var reply = Send(protocol, Fixture("execute_feedback"), "executed");
        Assert.Equal(1L, JsonNode.Parse(reply.Body)!["counterValue"]!.GetValue<long>());
    }

    [Fact]
    public void FullHistoryForgetsTheOldestRequestAndStillRefusesTheLatest()
    {
        var protocol = new ProbeProtocol(registry);
        var oldest = Request(Guid.NewGuid());
        var second = Request(Guid.NewGuid());
        Send(protocol, oldest, "denied");
        Send(protocol, second, "denied");
        for (int i = 2; i < ProbeProtocol.MaxActionRequests; i++)
            Send(protocol, Request(Guid.NewGuid()), "denied");
        registry.SetAllowed("counter.increment", true);
        Send(protocol, oldest, "duplicate");

        // One more than the history holds still runs, and pushes out only the oldest ID.
        var latest = Request(Guid.NewGuid());
        Send(protocol, latest, "executed");

        Send(protocol, second, "duplicate");
        Send(protocol, latest, "duplicate");
        Send(protocol, oldest, "executed");
        Assert.Equal(3L, registry.TryRun("counter.increment")?.CounterValue);
    }

    [Fact]
    public void FixedShortcutsRequireTheirOwnGrantAndNeverReplay()
    {
        var sent = new List<KeyboardShortcut>();
        var registry = ActionRegistry.CreateDemo(shortcut =>
        {
            sent.Add(shortcut);
            return shortcut == KeyboardShortcut.SelectAll;
        });
        var protocol = new ProbeProtocol(registry);
        var selectAll = Fixture("execute_shortcut");
        Assert.Null(protocol.Respond(selectAll, authenticated: true));
        Assert.Null(protocol.Respond(selectAll, session: new HostSnapshot(false, 5)));
        registry.SetAllowed("counter.increment", true);
        Send(protocol, Shortcut("keyboard.selectall"), "denied");
        Assert.Empty(sent);

        Assert.True(registry.SetAllowed("keyboard.selectall", true));
        Send(protocol, Shortcut("keyboard.find"), "denied");
        var reply = Send(protocol, selectAll, "executed");
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Fixture("execute_shortcut_ack")), JsonNode.Parse(reply.Body)));
        Send(protocol, selectAll, "duplicate", wifi: true);
        var invalid = System.Text.Encoding.UTF8.GetString(selectAll);
        Assert.Null(protocol.Respond(Request(Guid.NewGuid(), "keyboard.selectall"), authenticated: true,
            session: new HostSnapshot(false, 5)));
        foreach (var frame in new[]
        {
            invalid.Replace("\"shortcut\"", "\"counter\""),
            invalid.Replace("keyboard.selectall", "keyboard.custom"),
            invalid.Replace("{", "{\"keys\":[\"Ctrl\",\"A\"],")
        })
            Assert.Null(protocol.Respond(System.Text.Encoding.UTF8.GetBytes(frame), authenticated: true,
                session: new HostSnapshot(false, 5)));
        Assert.Equal(new[] { KeyboardShortcut.SelectAll }, sent);

        Assert.True(registry.SetAllowed("keyboard.find", true));
        var find = Shortcut("keyboard.find");
        var failed = Send(protocol, find, "failed");
        Assert.Null(JsonNode.Parse(failed.Body)!["counterValue"]);
        Send(protocol, find, "duplicate");
        Assert.True(registry.SetAllowed("keyboard.selectall", false));
        Send(protocol, Shortcut("keyboard.selectall"), "denied");
        Assert.Equal(new[] { KeyboardShortcut.SelectAll, KeyboardShortcut.Find }, sent);

        static byte[] Shortcut(string actionId) => JsonSerializer.SerializeToUtf8Bytes(new
        {
            version = 1, type = "execute", requestId = Guid.NewGuid(), actionId, feedback = "shortcut"
        });
    }
}
