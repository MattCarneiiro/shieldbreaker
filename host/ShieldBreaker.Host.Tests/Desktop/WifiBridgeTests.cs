using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using ShieldBreaker.Host.Desktop;

namespace ShieldBreaker.Host.Tests.Desktop;

public class WifiBridgeTests
{
    private LanAdapter[] adapters = [Lan("192.168.1.10")];
    private readonly List<FakeListener> listeners = [];
    private SocketError? refuse;
    private readonly WifiBridge bridge;

    public WifiBridgeTests() => bridge = new WifiBridge(() => adapters, address =>
    {
        if (refuse is { } error) throw new SocketException((int)error);
        var listener = new FakeListener(address);
        listeners.Add(listener);
        return listener;
    });

    private static LanAdapter Lan(string address, NetworkCategory category = NetworkCategory.Private,
        bool gateway = true, NetworkInterfaceType type = NetworkInterfaceType.Ethernet,
        string description = "Ethernet controller", bool up = true, string name = "Ethernet") =>
        new(description, type, up, gateway, category, [address], name);

    [Fact]
    public async Task ListensOnlyWhileWifiIsOn()
    {
        Assert.Equal("Off.", await bridge.Check(false));
        Assert.Empty(listeners);

        Assert.Equal("Listening on 192.168.1.10. Enter this address on the tablet.", await bridge.Check(true));
        await bridge.Check(true);
        Assert.Single(listeners);
        Assert.Equal(ConnectionState.WaitingWifi, bridge.State);

        Assert.Equal("Off.", await bridge.Check(false));
        Assert.True(listeners[0].Closed);
        Assert.Equal(ConnectionState.Off, bridge.State);
    }

    [Fact]
    public async Task ClosesOnAPublicNetworkAndSaysWhy()
    {
        await bridge.Check(true);
        adapters = [Lan("192.168.1.10", NetworkCategory.Public)];

        string text = await bridge.Check(true);

        Assert.Contains("marks this network as public", text);
        Assert.True(listeners.Single().Closed);
    }

    [Fact]
    public async Task FollowsANewAddress()
    {
        await bridge.Check(true);
        adapters = [Lan("192.168.7.22")];

        Assert.Contains("192.168.7.22", await bridge.Check(true));

        Assert.True(listeners[0].Closed);
        Assert.Equal(IPAddress.Parse("192.168.7.22"), listeners[1].Address);
        Assert.False(listeners[1].Closed);
    }

    [Fact]
    public async Task ReportsATakenPortAndTriesAgain()
    {
        refuse = SocketError.AddressAlreadyInUse;
        Assert.Contains("Another program uses port 38472", await bridge.Check(true));

        refuse = null;
        Assert.Contains("Listening on 192.168.1.10", await bridge.Check(true));
    }

    [Fact]
    public async Task StaysClosedWhenWindowsDoesNotReportItsNetworks()
    {
        var blind = new WifiBridge(() => throw new InvalidOperationException(), _ => throw new InvalidOperationException());

        Assert.Equal("Windows did not report its networks.", await blind.Check(true));
    }

    [Fact]
    public void ChoosesAGatewayFirstAndThenACable()
    {
        var wireless = Lan("10.0.0.5", type: NetworkInterfaceType.Wireless80211);
        var cable = Lan("10.0.0.9");
        var direct = Lan("10.0.0.1", gateway: false);

        Assert.Equal("10.0.0.9", WifiAddress.Choose([direct, wireless, cable]).Address?.ToString());
        Assert.Equal("10.0.0.5", WifiAddress.Choose([direct, wireless]).Address?.ToString());
        Assert.Equal("10.0.0.1", WifiAddress.Choose([direct]).Address?.ToString());
    }

    [Theory]
    [InlineData("Hyper-V Virtual Ethernet Adapter", "vEthernet (WSL)")]
    [InlineData("Hyper-V Virtual Ethernet Adapter", "vEthernet (Default Switch)")]
    [InlineData("VirtualBox Host-Only Ethernet Adapter", "Ethernet 3")]
    [InlineData("VMware Virtual Ethernet Adapter for VMnet8", "VMnet8")]
    [InlineData("Docker NAT", "docker0")]
    public void IgnoresVirtualNetworks(string description, string name) => Assert.Null(
        WifiAddress.Choose([Lan("172.20.0.1", gateway: false, description: description, name: name)]).Address);

    [Fact]
    public void CountsAVirtualAdapterThatCarriesARealNetwork() => Assert.NotNull(WifiAddress.Choose(
        [Lan("192.168.1.10", description: "Hyper-V Virtual Ethernet Adapter", name: "vEthernet (LAN)")]).Address);

    [Fact]
    public void IgnoresAddressesThatAreNotPrivateAdaptersThatAreDownAndOtherKinds()
    {
        LanAdapter[] none =
        [
            Lan("8.8.8.8"), Lan("169.254.1.2"), Lan("192.168.1.2", up: false),
            Lan("10.8.0.2", type: NetworkInterfaceType.Tunnel), Lan("127.0.0.1", type: NetworkInterfaceType.Loopback)
        ];

        var choice = WifiAddress.Choose(none);

        Assert.Null(choice.Address);
        Assert.StartsWith("No network with a private IPv4 address.", choice.Reason);
    }

    [Theory]
    [InlineData(2, "domain network")]
    [InlineData(3, "did not say")]
    public void ListensOnNoOtherKindOfNetwork(int category, string reason)
    {
        var choice = WifiAddress.Choose([Lan("192.168.1.10", (NetworkCategory)category)]);

        Assert.Null(choice.Address);
        Assert.Contains(reason, choice.Reason);
    }
}

/// <summary>Stands for a listener without opening a port.</summary>
internal sealed class FakeListener(IPAddress address) : IListener
{
    internal IPAddress Address => address;
    internal bool Closed { get; private set; }
    public ConnectionState State { get; set; } = ConnectionState.WaitingWifi;

    public ValueTask DisposeAsync()
    {
        Closed = true;
        State = ConnectionState.Off;
        return ValueTask.CompletedTask;
    }
}
