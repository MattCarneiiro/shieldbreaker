using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ShieldBreaker.Host.Tests;

public class IdentityTests
{
    private readonly ProbeProtocol protocol = new();
    private static string Fixture(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, name + ".json"));

    private static byte[] Identify(Guid installationId) =>
        JsonSerializer.SerializeToUtf8Bytes(new { version = 1, type = "identify", requestId = Guid.NewGuid(), installationId });

    private static int Number(ProbeProtocol.Reply? reply) =>
        JsonNode.Parse(Assert.IsType<ProbeProtocol.Reply>(reply).Body)!["deviceNumber"]!.GetValue<int>();

    [Fact]
    public void MatchesSharedExamplesWithoutEchoingOrLoggingTheInstallationId()
    {
        var request = Fixture("identify");
        var id = JsonNode.Parse(request)!["installationId"]!.GetValue<string>();
        var reply = protocol.Respond(Encoding.UTF8.GetBytes(request));
        Assert.NotNull(reply);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Fixture("identify_ack")), JsonNode.Parse(reply.Body)));
        Assert.DoesNotContain(id, reply.LogMessage);
        Assert.DoesNotContain(id, Encoding.UTF8.GetString(reply.Body));
    }

    [Fact]
    public void ReusesNumbersForFreshRequestsUntilHostRestart()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        Assert.Equal(1, Number(protocol.Respond(Identify(a))));
        Assert.Equal(2, Number(protocol.Respond(Identify(b))));
        var repeat = protocol.Respond(Identify(a));
        Assert.Equal(1, Number(repeat));
        Assert.Equal("Device 1 seen again.", repeat!.LogMessage);
        Assert.Equal(1, Number(new ProbeProtocol().Respond(Identify(b))));
    }

    [Fact]
    public void RejectsInvalidClaimsBeforeAllocatingNumbers()
    {
        var request = Fixture("identify").Trim();
        var fields = JsonNode.Parse(request)!;
        var id = fields["installationId"]!.GetValue<string>();
        string[] invalid = [
            request.Replace("identify", "hello"), request.Replace("identify", "identify_ack"),
            request.Replace(id, fields["requestId"]!.GetValue<string>()),
            request.Replace(id, id.ToUpperInvariant()), request.Replace(id, "serial"),
            request.Replace("-421f-", "-121f-"), request.Replace("-a8bb-", "-c8bb-"),
            request.Replace("installationId", "deviceNumber"), request.Replace("1,", "2,"),
            Fixture("hello").Replace("hello", "identify"),
            """{"extra":true,""" + request[1..],
            $$"""{"installationId":"{{id}}",""" + request[1..]
        ];
        foreach (var message in invalid) Assert.Null(protocol.Respond(Encoding.UTF8.GetBytes(message)));
        Assert.Equal(1, Number(protocol.Respond(Identify(Guid.NewGuid()))));
    }

    [Fact]
    public void BoundsSessionMemoryAndRetainsExistingNumbers()
    {
        var first = Guid.NewGuid();
        Assert.Equal(1, Number(protocol.Respond(Identify(first))));
        for (int i = 2; i <= 64; i++) Assert.Equal(i, Number(protocol.Respond(Identify(Guid.NewGuid()))));
        Assert.Null(protocol.Respond(Identify(Guid.NewGuid())));
        Assert.Equal(1, Number(protocol.Respond(Identify(first))));
    }
}
