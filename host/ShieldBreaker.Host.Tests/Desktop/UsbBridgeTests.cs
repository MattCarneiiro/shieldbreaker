using ShieldBreaker.Host.Desktop;

namespace ShieldBreaker.Host.Tests.Desktop;

public class UsbBridgeTests
{
    private const string Port = "tcp:38471";
    private readonly FakeAdb adb = new();
    private readonly UsbBridge bridge;

    public UsbBridgeTests() => bridge = new UsbBridge(() => adb);

    private Task<UsbState> Check() => bridge.Check(CancellationToken.None);

    [Fact]
    public async Task MapsThePortOfOneTabletOnceAndRemovesItAtTheEnd()
    {
        Assert.Equal(UsbState.Ready, await Check());
        Assert.Equal(UsbState.Ready, await Check());

        Assert.Equal(Port, adb.Mappings("TABLET01")[Port]);
        Assert.Single(adb.Calls, call => call == $"-s TABLET01 reverse --no-rebind {Port} {Port}");

        await bridge.Remove(CancellationToken.None);
        Assert.Empty(adb.Mappings("TABLET01"));
    }

    [Fact]
    public async Task ReturnsTheMappingAfterTheCableIsPluggedInAgain()
    {
        await Check();
        adb.Unplug();
        Assert.Equal(UsbState.NoTablet, await Check());

        adb.Serial = "TABLET01";
        Assert.Equal(UsbState.Ready, await Check());

        Assert.Equal(Port, adb.Mappings("TABLET01")[Port]);
        await bridge.Remove(CancellationToken.None);
        Assert.Empty(adb.Mappings("TABLET01"));
    }

    [Fact]
    public async Task RestartsAdbWhenOnlyWindowsSeesTheTablet()
    {
        var log = new List<string>();
        var bridge = new UsbBridge(() => adb, () => true, log.Add);
        adb.Unplug();
        adb.Killed = () => adb.Serial = "TABLET01";

        Assert.Equal(UsbState.NoTablet, await bridge.Check(CancellationToken.None));
        Assert.Empty(log);
        Assert.Equal(UsbState.NoTablet, await bridge.Check(CancellationToken.None));
        Assert.Equal(UsbState.Ready, await bridge.Check(CancellationToken.None));

        Assert.Equal("USB: adb lost the tablet on the cable. Restarting adb.", Assert.Single(log));
        Assert.Single(adb.Calls, call => call == "kill-server");
    }

    [Fact]
    public async Task RestartsAdbAgainWhenItsRestartLeftTheTabletNotAllowed()
    {
        var bridge = new UsbBridge(() => adb, () => true);
        adb.Unplug();
        adb.Killed = () =>
        {
            adb.Refusal = "error: device unauthorized.";
            adb.OtherDevices = "TABLET01\tunauthorized";
            adb.Killed = () =>
            {
                adb.Refusal = null;
                adb.Serial = "TABLET01";
            };
        };

        for (int i = 0; i < 2; i++) await bridge.Check(CancellationToken.None);
        Assert.Equal(UsbState.NotAllowed, await bridge.Check(CancellationToken.None));
        await bridge.Check(CancellationToken.None);

        Assert.Equal(UsbState.Ready, await bridge.Check(CancellationToken.None));
        Assert.Equal(2, adb.Calls.Count(call => call == "kill-server"));
    }

    [Fact]
    public async Task StopsRestartingAdbAfterThreeTimesUntilTheCableWasOut()
    {
        bool cable = true;
        var bridge = new UsbBridge(() => adb, () => cable);
        adb.Unplug();
        int Restarts() => adb.Calls.Count(call => call == "kill-server");

        for (int i = 0; i < 20; i++) await bridge.Check(CancellationToken.None);
        Assert.Equal(3, Restarts());

        cable = false;
        await bridge.Check(CancellationToken.None);
        cable = true;
        for (int i = 0; i < 2; i++) await bridge.Check(CancellationToken.None);
        Assert.Equal(4, Restarts());
    }

    [Theory]
    [InlineData(false, "", null)]
    [InlineData(true, "emulator-5554\tdevice\r\n", null)]
    [InlineData(true, "TABLET01\tunauthorized\r\n", "error: device unauthorized.")]
    public async Task LeavesAdbAloneWithoutACableOrWithAnotherDevice(bool cable, string others, string? error)
    {
        var bridge = new UsbBridge(() => adb, () => cable);
        adb.Unplug();
        adb.OtherDevices = others;
        adb.Refusal = error;

        for (int i = 0; i < 6; i++) await bridge.Check(CancellationToken.None);

        Assert.DoesNotContain("kill-server", adb.Calls);
    }

    [Fact]
    public void ANoteOfAdbIsNoDevice()
    {
        Assert.Equal(0, UsbBridge.Devices("* daemon started successfully\r\nList of devices attached\r\n\r\n"));
        Assert.Equal(1, UsbBridge.Devices("List of devices attached\r\nTABLET01\tunauthorized\r\n"));
    }

    [Fact]
    public async Task NeverRemovesAMappingThatItDidNotMake()
    {
        adb.Mappings("TABLET01")[Port] = Port;

        Assert.Equal(UsbState.Ready, await Check());
        await bridge.Remove(CancellationToken.None);

        Assert.Equal(Port, adb.Mappings("TABLET01")[Port]);
        Assert.DoesNotContain(adb.Calls, call => call.Contains("--remove") || call.Contains("--no-rebind"));
    }

    [Fact]
    public async Task NeitherReplacesNorRemovesTheMappingOfAnotherProgram()
    {
        adb.Mappings("TABLET01")[Port] = "tcp:9999";

        Assert.Equal(UsbState.PortTakenOnTablet, await Check());
        await bridge.Remove(CancellationToken.None);

        Assert.Equal("tcp:9999", adb.Mappings("TABLET01")[Port]);
        Assert.DoesNotContain(adb.Calls, call => call.Contains("--remove") || call.Contains("--no-rebind"));
    }

    [Fact]
    public async Task ForgetsItsMappingWhenAnotherProgramTakesThePort()
    {
        await Check();
        adb.Mappings("TABLET01")[Port] = "tcp:9999";

        Assert.Equal(UsbState.PortTakenOnTablet, await Check());
        adb.Mappings("TABLET01")[Port] = Port;
        Assert.Equal(UsbState.Ready, await Check());
        await bridge.Remove(CancellationToken.None);

        Assert.Equal(Port, adb.Mappings("TABLET01")[Port]);
    }

    [Fact]
    public async Task AnotherTabletWithItsOwnMappingKeepsIt()
    {
        await Check();
        adb.Serial = "TABLET02";
        adb.Mappings("TABLET02")[Port] = Port;

        Assert.Equal(UsbState.Ready, await Check());
        await bridge.Remove(CancellationToken.None);

        Assert.Equal(Port, adb.Mappings("TABLET02")[Port]);
    }

    [Theory]
    [InlineData("error: no devices/emulators found", "NoTablet")]
    [InlineData("error: device offline", "NoTablet")]
    [InlineData("error: device unauthorized.", "NotAllowed")]
    [InlineData("error: device still authorizing", "NotAllowed")]
    [InlineData("error: more than one device/emulator", "SeveralDevices")]
    [InlineData("error: protocol fault", "Failed")]
    public async Task SaysWhyTheCableIsNotReady(string error, string expected)
    {
        adb.Error = error;

        Assert.Equal(expected, (await Check()).ToString());
        Assert.DoesNotContain(adb.Calls, call => call.Contains("reverse"));
    }

    [Fact]
    public async Task WorksWithoutAdbOnlyToSayThatItIsMissing()
    {
        var missing = new UsbBridge(() => null);

        Assert.Equal(UsbState.AdbMissing, await missing.Check(CancellationToken.None));
        await missing.Remove(CancellationToken.None);
    }

    [Theory]
    [InlineData("UsbFfs tcp:38471 tcp:38471\n", "tcp:38471")]
    [InlineData("(reverse) tcp:38471 tcp:5000\r\n", "tcp:5000")]
    [InlineData("UsbFfs tcp:1 tcp:38471\n", null)]
    [InlineData("", null)]
    public void ReadsTheMappingOfTheDevicePort(string list, string? target) =>
        Assert.Equal(target, UsbBridge.Target(list));
}
