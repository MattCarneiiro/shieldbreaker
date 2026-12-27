using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ShieldBreaker.Host.Tests;

public class ButtonStateTests
{
    private static readonly HostSnapshot Usb = new(false, 42);
    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, name + ".json"));

    private static string[] Allowed(ProbeProtocol.Reply? reply)
    {
        Assert.NotNull(reply);
        Assert.True(reply.KeepOpen);
        Assert.Empty(reply.LogMessage);
        Assert.InRange(reply.Body.Length, 1, ProbeProtocol.MaxBytes);
        using var body = JsonDocument.Parse(reply.Body);
        return body.RootElement.GetProperty("allowedActions").EnumerateArray().Select(id => id.GetString()!).ToArray();
    }

    [Fact]
    public void ReportsLiveGrantsOnlyWhenAsked()
    {
        var registry = ActionRegistry.CreateDemo(macros: [new Macro(1, [new MacroStep("counter.reset")])],
            macroRunner: new MacroRunner(_ => Task.CompletedTask, _ => { }));
        var protocol = new ProbeProtocol(registry);
        var request = Fixture("state_actions");
        Assert.Empty(Allowed(protocol.Respond(request, authenticated: true, session: Usb)));
        registry.SetAllowed("macro.slot1", true);
        registry.SetAllowed("counter.increment", true);
        var reply = protocol.Respond(request, authenticated: true, session: Usb);
        Assert.Equal(new[] { "counter.increment", "macro.slot1" }, Allowed(reply));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Fixture("state_actions_ack")), JsonNode.Parse(reply!.Body)));
        registry.SetAllowed("macro.slot1", false);
        Assert.Equal(new[] { "counter.increment" },
            Allowed(protocol.Respond(request, false, true, new HostSnapshot(true, 42))));

        // Clients that do not ask still get the original five fields.
        var plain = protocol.Respond(Fixture("state"), authenticated: true, session: Usb);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Fixture("state_ack")), JsonNode.Parse(plain!.Body)));
    }

    [Fact]
    public void RequiresAPairedSessionAndTheExactRequest()
    {
        var protocol = new ProbeProtocol(ActionRegistry.CreateDemo());
        var request = Fixture("state_actions");
        Assert.Null(protocol.Respond(request));
        Assert.Null(protocol.Respond(request, authenticated: true));
        Assert.Null(protocol.Respond(request, session: Usb));
        Assert.Null(new ProbeProtocol().Respond(request, authenticated: true, session: Usb));
        Assert.Null(protocol.Respond(Fixture("state_actions_ack"), authenticated: true, session: Usb));
        string json = Encoding.UTF8.GetString(request);
        foreach (string invalid in new[]
        {
            json.Replace("\"allowedActions\"", "\"actions\""), json.Replace("\"allowedActions\"", "true"),
            json.Replace("\"allowedActions\"", "[\"allowedActions\"]"), json.Replace("\"state\"", "\"heartbeat\""),
            json.Replace("{", "{\"extra\":1,"), json.Replace("{", "{\"include\":\"allowedActions\",")
        }) Assert.Null(protocol.Respond(Encoding.UTF8.GetBytes(invalid), authenticated: true, session: Usb));
    }

    [Fact]
    public void AFullCatalogFitsInOneFrameAndCarriesNoDescriptions()
    {
        var targets = Enumerable.Range(1, 4).Select(slot => new LaunchTarget(slot, @"C:\Private\Folder", TargetKind.Folder)).ToArray();
        var macros = Enumerable.Range(1, 4).Select(slot => new Macro(slot, [new MacroStep("counter.reset")])).ToArray();
        var scripts = Enumerable.Range(1, 4)
            .Select(slot => new AuthorizedScript(slot, @"C:\Private\run.ps1", new string('0', 64), ScriptKind.PowerShell)).ToArray();
        var registry = ActionRegistry.CreateDemo(_ => true, _ => true, targets, _ => true, scripts,
            _ => new ActionOutcome("x"), macros, new MacroRunner(_ => Task.CompletedTask, _ => { }), sendMediaKey: _ => true);
        foreach (var action in registry.List()) registry.SetAllowed(action.Id, true);
        var reply = new ProbeProtocol(registry).Respond(Fixture("state_actions"), authenticated: true, session: Usb);
        Assert.Equal(24, Allowed(reply).Length);
        Assert.DoesNotContain("Private", Encoding.UTF8.GetString(reply!.Body), StringComparison.Ordinal);
    }
}
