using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ShieldBreaker.Host.Tests;

/// <summary>The two requests of the volume, on a sound device in memory. The sound of this PC is never touched.</summary>
public sealed class AudioLevelTests
{
    private readonly List<(int? Level, bool? Muted)> asked = [];
    private AudioVolume? sound = new(30, false);

    private AudioVolume? Device(int? level, bool? muted)
    {
        asked.Add((level, muted));
        if (sound is { } now) sound = new(level ?? now.Level, muted ?? now.Muted);
        return sound;
    }

    private DevRequests Requests(bool allowed = true)
    {
        var requests = new DevRequests(new AudioStateRequest(Device), new AudioSetRequest(Device));
        if (allowed) Assert.True(requests.SetAllowed("media.level", true));
        return requests;
    }

    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "contracts", name + ".json"));

    private static byte[] Message(string type, string fields = "") => Encoding.UTF8.GetBytes(
        $$"""{"version":1,"type":"{{type}}","requestId":"{{Guid.NewGuid()}}"{{fields}}}""");

    private static ProbeProtocol.Reply? Send(DevRequests dev, byte[] request) =>
        new ProbeProtocol(ActionRegistry.CreateDemo(), dev: dev)
            .Respond(request, authenticated: true, session: new HostSnapshot(false, 1),
                projects: new ProjectSelection(WorkspaceRegistry.Empty, _ => true));

    private static JsonElement Body(ProbeProtocol.Reply reply) => JsonDocument.Parse(reply.Body).RootElement;

    [Fact]
    public void OneGrantCoversBothAndTheyStartBlocked()
    {
        var dev = Requests(allowed: false);
        var permission = Assert.Single(dev.Permissions);
        Assert.Equal("media.level", permission.Id);
        Assert.Equal("See and set the volume of the PC.", permission.Description);

        foreach (var request in new[] { Fixture("audio_state"), Fixture("audio_set") })
            Assert.Equal("blocked", Body(Send(dev, request)!).GetProperty("status").GetString());
        Assert.Empty(asked);
    }

    [Theory]
    [InlineData("audio_state")]
    [InlineData("audio_set")]
    public void TheExamplesOfTheContractAreAnswered(string type)
    {
        sound = new(42, false);
        var reply = Send(Requests(), Fixture(type))!;
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Fixture(type + "_ack")), JsonNode.Parse(reply.Body)));
    }

    [Fact]
    public void ALevelDoesNotEndTheMuteAndTheReplyShowsBothAfterTheChange()
    {
        var dev = Requests();
        Send(dev, Message("audio_set", ",\"muted\":\"true\""));
        var data = Body(Send(dev, Message("audio_set", ",\"level\":\"75\""))!).GetProperty("data");

        Assert.Equal(75, data.GetProperty("level").GetInt32());
        Assert.True(data.GetProperty("muted").GetBoolean());
        Assert.Equal([(null, true), (75, null)], asked);
    }

    [Theory]
    [InlineData("\"0\"", 0)]
    [InlineData("\"7\"", 7)]
    [InlineData("\"100\"", 100)]
    public void TakesEveryLevelFromZeroToAHundred(string level, int expected)
    {
        Send(Requests(), Message("audio_set", $",\"level\":{level}"));
        Assert.Equal([(expected, null)], asked);
    }

    [Theory]
    [InlineData("audio_set", "")]
    [InlineData("audio_set", ",\"level\":\"101\"")]
    [InlineData("audio_set", ",\"level\":\"-1\"")]
    [InlineData("audio_set", ",\"level\":\"07\"")]
    [InlineData("audio_set", ",\"level\":\"1.5\"")]
    [InlineData("audio_set", ",\"level\":\" 5\"")]
    [InlineData("audio_set", ",\"level\":50")]
    [InlineData("audio_set", ",\"muted\":true")]
    [InlineData("audio_set", ",\"muted\":\"yes\"")]
    [InlineData("audio_set", ",\"level\":\"5\",\"muted\":\"true\"")]
    [InlineData("audio_set", ",\"level\":\"5\",\"device\":\"x\"")]
    [InlineData("audio_state", ",\"level\":\"5\"")]
    public void AnythingElseEndsTheConnectionAndTouchesNothing(string type, string fields)
    {
        var reply = Send(Requests(), Message(type, fields));
        Assert.True(reply is null || !reply.KeepOpen);
        Assert.Empty(asked);
    }

    [Fact]
    public void APcWithoutASoundOutputSaysSo()
    {
        sound = null;
        var dev = Requests();
        foreach (var request in new[] { Message("audio_state"), Message("audio_set", ",\"level\":\"5\"") })
        {
            var body = Body(Send(dev, request)!);
            Assert.Equal("unavailable", body.GetProperty("status").GetString());
            Assert.False(body.TryGetProperty("data", out _));
        }
    }

    [Fact]
    public void OnlyTheMuteHasALogLine()
    {
        var dev = Requests();
        Assert.Equal("", Send(dev, Message("audio_state"))!.LogMessage ?? "");
        Assert.Equal("", Send(dev, Message("audio_set", ",\"level\":\"5\""))!.LogMessage ?? "");
        Assert.Contains("muted", Send(dev, Message("audio_set", ",\"muted\":\"true\""))!.LogMessage);
        Assert.Contains("unmuted", Send(dev, Message("audio_set", ",\"muted\":\"false\""))!.LogMessage);
    }
}
