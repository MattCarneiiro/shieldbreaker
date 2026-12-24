using System.Net;

namespace ShieldBreaker.Host.Tests;

public class WifiTests
{
    [Theory]
    [InlineData("10.1.2.3", true)]
    [InlineData("172.16.0.1", true)]
    [InlineData("172.31.255.1", true)]
    [InlineData("192.168.0.2", true)]
    [InlineData("172.32.0.1", false)]
    [InlineData("0.0.0.0", false)]
    [InlineData("127.0.0.1", false)]
    [InlineData("10.1", false)]
    [InlineData("10.01.2.3", false)]
    [InlineData("::ffff:192.168.1.1", false)]
    [InlineData("example.org", false)]
    [InlineData("8.8.8.8", false)]
    public void AcceptsOnlyCanonicalPrivateIpv4(string input, bool valid) =>
        Assert.Equal(valid, ProbeServer.IsPrivateAddress(input));

    [Fact]
    public void NeverBindsWifiWithoutPairing() =>
        Assert.Throws<ArgumentException>(() => new ProbeServer(TextWriter.Null,
            wifiAddress: IPAddress.Parse("192.168.0.1")));

    [Fact]
    public void OnlyHelloIsAllowedOnWifi()
    {
        var protocol = new ProbeProtocol();
        byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, name + ".json"));
        Assert.Null(protocol.Respond(Fixture("identify"), allowIdentify: false));
        Assert.NotNull(protocol.Respond(Fixture("hello"), allowIdentify: false));
        Assert.NotNull(protocol.Respond(Fixture("identify")));
    }
}
