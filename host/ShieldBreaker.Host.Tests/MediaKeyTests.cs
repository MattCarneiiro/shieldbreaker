using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ShieldBreaker.Host.Tests;

public class MediaKeyTests
{
    private static readonly HostSnapshot Snapshot = new(false, 1);
    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, name + ".json"));
    private static byte[] Request(string actionId, string feedback = "media") => JsonSerializer.SerializeToUtf8Bytes(new
    {
        version = 1, type = "execute", requestId = Guid.NewGuid(), actionId, feedback
    });

    [Theory]
    [InlineData("media.playpause", 0xB3)]
    [InlineData("media.next", 0xB0)]
    [InlineData("media.previous", 0xB1)]
    [InlineData("media.mute", 0xAD)]
    [InlineData("media.volumeup", 0xAF)]
    [InlineData("media.volumedown", 0xAE)]
    public void EachFixedIdSendsOneExtendedPressAndRelease(string id, int virtualKey)
    {
        var media = Assert.Single(MediaKeys.Catalog, action => action.Id == id);
        var calls = new List<KeyboardShortcuts.Input[]>();
        Assert.True(MediaKeys.TrySend(media.Key, _ => false, inputs =>
        {
            calls.Add(inputs);
            return (uint)inputs.Length;
        }));
        var press = Assert.Single(calls);
        Assert.All(press, input => Assert.Equal(1u, input.Type));
        Assert.All(press, input => Assert.Equal((ushort)virtualKey, input.Data.Keyboard.VirtualKey));
        Assert.Equal(new uint[] { 1, 3 }, press.Select(input => input.Data.Keyboard.Flags));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 2)]
    public void PartialInsertionReleasesTheKeyWithoutRetrying(int inserted, int expectedCalls)
    {
        var calls = new List<KeyboardShortcuts.Input[]>();
        Assert.False(MediaKeys.TrySend(MediaKey.VolumeUp, _ => false, inputs =>
        {
            calls.Add(inputs);
            return calls.Count == 1 ? (uint)inserted : (uint)inputs.Length;
        }));
        Assert.Equal(expectedCalls, calls.Count);
        if (expectedCalls == 1) return;
        var release = Assert.Single(calls[1]);
        Assert.Equal((ushort)0xAF, release.Data.Keyboard.VirtualKey);
        Assert.Equal(3u, release.Data.Keyboard.Flags);
    }

    [Fact]
    public void HeldAndUnlistedKeysSendNothing()
    {
        uint Unexpected(KeyboardShortcuts.Input[] _) => throw new InvalidOperationException("Sent input");
        Assert.False(MediaKeys.TrySend(MediaKey.Mute, key => key == 0xAD, Unexpected));
        // 0xB2 is Stop, which the Host does not offer.
        foreach (int key in new[] { 0, 0x41, 0xB2, 0xFF })
            Assert.False(MediaKeys.TrySend((MediaKey)key, _ => false, Unexpected));
    }

    [Fact]
    public void EveryMediaActionStartsBlockedAndNeedsItsOwnGrant()
    {
        var sent = new List<MediaKey>();
        var registry = ActionRegistry.CreateDemo(sendMediaKey: key =>
        {
            sent.Add(key);
            return true;
        });
        string[] ids = ["media.playpause", "media.next", "media.previous", "media.mute", "media.volumeup", "media.volumedown"];
        Assert.Equal(ids, registry.List().Where(action => MediaKeys.IsId(action.Id)).Select(action => action.Id));
        var protocol = new ProbeProtocol(registry);
        foreach (string id in ids) Check(protocol, Request(id), "denied");
        Assert.Empty(sent);

        foreach (var media in MediaKeys.Catalog)
        {
            sent.Clear();
            registry.SetAllowed(media.Id, true);
            foreach (string id in ids) Check(protocol, Request(id), id == media.Id ? "executed" : "denied");
            Assert.Equal(new[] { media.Key }, sent);
            registry.SetAllowed(media.Id, false);
        }
    }

    [Fact]
    public void RequestsMatchTheContractAndAreConsumedOnce()
    {
        bool accepted = true;
        int presses = 0;
        var registry = ActionRegistry.CreateDemo(sendMediaKey: _ =>
        {
            presses++;
            return accepted;
        });
        registry.SetAllowed("media.playpause", true);
        var protocol = new ProbeProtocol(registry);
        var request = Fixture("execute_media");
        Assert.Null(protocol.Respond(request, authenticated: true));
        Assert.Null(protocol.Respond(request, session: Snapshot));
        var reply = Check(protocol, request, "executed");
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Fixture("execute_media_ack")), JsonNode.Parse(reply.Body)));
        Assert.Equal("Tablet media.playpause: Sent Play/Pause.", reply.LogMessage);
        Check(protocol, request, "duplicate");
        Assert.Equal(1, presses);

        accepted = false;
        var failed = Check(protocol, Request("media.playpause"), "failed");
        Assert.Equal("Tablet media.playpause: Could not send Play/Pause.", failed.LogMessage);
        Assert.Equal(2, presses);
    }

    [Fact]
    public void RequestsCannotSupplyKeysLevelsOrOtherFeedback()
    {
        var registry = ActionRegistry.CreateDemo(sendMediaKey: _ => throw new InvalidOperationException("Invalid request executed"));
        foreach (var media in MediaKeys.Catalog) registry.SetAllowed(media.Id, true);
        var protocol = new ProbeProtocol(registry);
        string valid = Encoding.UTF8.GetString(Fixture("execute_media"));
        foreach (string frame in new[]
        {
            valid.Replace("media.playpause", "media.stop"),
            valid.Replace("media.playpause", "media.custom"),
            valid.Replace("\"media\"", "\"shortcut\""),
            valid.Replace("\"media\"", "\"counter\""),
            valid.Replace("media.playpause", "keyboard.find"),
            valid.Replace("{", "{\"key\":179,"),
            valid.Replace("{", "{\"volume\":100,"),
            Encoding.UTF8.GetString(Fixture("execute")).Replace("counter.increment", "media.playpause")
        })
            Assert.Null(protocol.Respond(Encoding.UTF8.GetBytes(frame), authenticated: true, session: Snapshot));
    }

    [Fact]
    public void AMacroCanUseAMediaKeyOnlyWithTheKeyGrant()
    {
        var sent = new List<MediaKey>();
        var warnings = new List<string>();
        using var finished = new ManualResetEventSlim();
        var runner = new MacroRunner(_ => Task.CompletedTask, message =>
        {
            if (message == "Macro slot 1 finished.") finished.Set();
        });
        var registry = ActionRegistry.CreateDemo(macros: [new Macro(1, [new MacroStep("media.mute")])], macroRunner: runner,
            warnings: warnings, sendMediaKey: key =>
            {
                sent.Add(key);
                return true;
            });
        Assert.Empty(warnings);
        registry.SetAllowed("macro.slot1", true);
        Assert.False(registry.TryRun("macro.slot1")!.Succeeded);
        Assert.Empty(sent);
        registry.SetAllowed("media.mute", true);
        Assert.True(registry.TryRun("macro.slot1")!.Succeeded);
        Assert.True(finished.Wait(TimeSpan.FromSeconds(5)));
        Assert.Equal(new[] { MediaKey.Mute }, sent);
    }

    private static ProbeProtocol.Reply Check(ProbeProtocol protocol, byte[] request, string expected)
    {
        var reply = protocol.Respond(request, authenticated: true, session: Snapshot);
        Assert.NotNull(reply);
        Assert.True(reply.KeepOpen);
        using var body = JsonDocument.Parse(reply.Body);
        Assert.Equal(expected, body.RootElement.GetProperty("status").GetString());
        Assert.False(body.RootElement.TryGetProperty("counterValue", out _));
        return reply;
    }
}
