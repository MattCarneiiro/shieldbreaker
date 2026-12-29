using System.Security.Cryptography;
using ShieldBreaker.Host.Desktop;

namespace ShieldBreaker.Host.Tests.Desktop;

/// <summary>The pin exchange against a fake tablet. The PC side is a field, as PairingStore has its own tests.</summary>
public sealed class TabletPairingTests
{
    private const string ClientFile = "no_backup/sb-client.pin";
    private const string HostFile = "no_backup/sb-host.pin";
    private static readonly string TabletPin = new('A', 64);
    private static readonly string PcPin = new('B', 64);
    private readonly FakeAdb adb = new();
    private string? trusted;

    public TabletPairingTests() => adb.AppFiles[ClientFile] = TabletPin;

    private Task<string> Pair(Func<string, string>? enroll = null) =>
        new TabletPairing(adb, () => trusted is not null, enroll ?? (pin =>
        {
            if (trusted is not null && trusted != pin) throw new InvalidDataException("Another device.");
            trusted = pin;
            return PcPin;
        })).Run(CancellationToken.None);

    [Fact]
    public async Task BothSidesHoldThePinOfTheOther()
    {
        Assert.Equal("", await Pair());

        Assert.Equal(TabletPin, trusted);
        Assert.Equal(PcPin, adb.AppFiles[HostFile]);
        Assert.Equal("", await Pair());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not a pin")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public async Task ATabletThatIsNotPreparedChangesNothing(string? pin)
    {
        if (pin is null) adb.AppFiles.Remove(ClientFile);
        else adb.AppFiles[ClientFile] = pin;

        Assert.Contains("Prepare", await Pair());

        Assert.Null(trusted);
        Assert.DoesNotContain(HostFile, adb.AppFiles.Keys);
    }

    [Theory]
    [InlineData("error: no devices/emulators found", "No tablet on the cable")]
    [InlineData("error: device unauthorized.", "has not allowed this PC")]
    [InlineData("error: more than one device/emulator", "More than one USB device")]
    public async Task NamesTheProblemOfTheCable(string error, string expected)
    {
        adb.Error = error;

        Assert.Contains(expected, await Pair());

        Assert.Null(trusted);
    }

    [Fact]
    public async Task ATabletOfAnotherPcIsRefusedBeforeThisPcTrustsIt()
    {
        adb.AppFiles[HostFile] = new string('C', 64);

        Assert.Contains("already paired with a PC", await Pair());

        Assert.Null(trusted);
        Assert.Equal(new string('C', 64), adb.AppFiles[HostFile]);
    }

    [Fact]
    public async Task APcPinThatDoesNotMatchIsNeverReplaced()
    {
        trusted = TabletPin;
        adb.AppFiles[HostFile] = new string('C', 64);

        Assert.Contains("another PC or an older key", await Pair());

        Assert.Equal(new string('C', 64), adb.AppFiles[HostFile]);
    }

    [Fact]
    public async Task ASecondTabletIsRefused()
    {
        trusted = new string('D', 64);

        Assert.Contains("paired with another tablet", await Pair());

        Assert.Equal(new string('D', 64), trusted);
        Assert.DoesNotContain(HostFile, adb.AppFiles.Keys);
    }

    [Fact]
    public async Task ATabletThatDidNotSaveThePinCanBePairedAgain()
    {
        adb.RefusesWrites = true;
        Assert.Contains("did not save", await Pair());

        adb.RefusesWrites = false;

        Assert.Equal("", await Pair());
        Assert.Equal(PcPin, adb.AppFiles[HostFile]);
    }

    [Fact]
    public async Task ADamagedRecordOfThePcIsNamed() =>
        Assert.Contains("can't be used", await Pair(_ => throw new CryptographicException()));
}
