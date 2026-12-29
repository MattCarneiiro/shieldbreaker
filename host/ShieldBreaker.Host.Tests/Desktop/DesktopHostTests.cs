using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.Json.Nodes;
using ShieldBreaker.Host.Desktop;
using ShieldBreaker.Host.Tests.Integration;

namespace ShieldBreaker.Host.Tests.Desktop;

/// <summary>
/// The Host of the program on a temporary folder, with a fake cable, fake networks and free loopback ports. A second
/// loopback listener stands for Wi-Fi. Nothing acts on this PC except the batch file of the task test.
/// </summary>
public sealed class DesktopHostTests : IAsyncDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("sb-desktop-").FullName;
    private readonly X509Certificate2 peer = NewCertificate();
    private readonly string hostPin;
    private readonly FakeAdb adb = new();
    private readonly LogBuffer log = new();
    private readonly DesktopEnvironment environment;
    private readonly List<DesktopHost> hosts = [];
    private ProbeServer? usb;
    private ProbeServer? wifi;
    private bool paired = true;
    private bool otherHost;
    private bool portTaken;
    private int locks;

    public DesktopHostTests()
    {
        var certificate = NewCertificate();
        hostPin = certificate.GetCertHashString(HashAlgorithmName.SHA256);
        string pin = peer.GetCertHashString(HashAlgorithmName.SHA256);
        string program = Path.Combine(folder, "adb.exe");
        File.WriteAllText(program, "");
        environment = new DesktopEnvironment
        {
            Folder = folder,
            IsPaired = () => paired,
            AcquirePairingLock = () =>
            {
                if (otherHost) throw new IOException("The file is in use.");
                locks++;
                return new Held(() => locks--);
            },
            // A new object each time, because the Host disposes it.
            LoadPairing = () => new Pairing(X509CertificateLoader.LoadPkcs12(
                certificate.Export(X509ContentType.Pfx), (string?)null), pin),
            Adapters = () => [new LanAdapter("Ethernet controller", NetworkInterfaceType.Ethernet, true, true,
                NetworkCategory.Private, ["192.168.1.10"])],
            Devices = FakeDevices(),
            PathVariable = () => folder,
            Adb = _ => adb,
            ListenUsb = (services, runtime, pairing) => portTaken
                ? throw new SocketException((int)SocketError.AddressAlreadyInUse)
                : usb = services.CreateServer(runtime, pairing, wifi: null, port: 0),
            ListenWifi = (services, runtime, pairing, _) =>
                wifi = services.CreateServer(runtime, pairing, wifi: null, port: 0)
        };
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var host in hosts) await host.DisposeAsync();
        peer.Dispose();
        // A killed process can hold its working folder for a moment.
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                Directory.Delete(folder, recursive: true);
                break;
            }
            catch (Exception error) when (attempt < 100 && error is IOException or UnauthorizedAccessException)
            {
                await Task.Delay(50);
            }
        }
    }

    private DesktopHost Create()
    {
        var host = new DesktopHost(environment, log);
        hosts.Add(host);
        return host;
    }

    private Task<Tablet> Connect(ProbeServer server) => Tablet.Connect(server.Port, peer, hostPin);

    private static Task<JsonNode> Tap(Tablet tablet, Guid? id = null) => tablet.Send(new JsonObject
    {
        ["version"] = 1, ["type"] = "execute", ["requestId"] = (id ?? Guid.NewGuid()).ToString(),
        ["actionId"] = "counter.increment", ["feedback"] = "counter"
    });

    private static string Status(JsonNode reply) => reply["status"]!.GetValue<string>();

    [Fact]
    public async Task ThePermissionsOfTheTabletSurviveARestartUntilTheOwnerRemovesThem()
    {
        var first = Create();
        await first.Check();
        Assert.True(first.Grants!.SetAllowed("counter.increment", true));
        await first.DisposeAsync();

        var second = Create();
        await second.Check();
        using (var tablet = await Connect(usb!))
        {
            await tablet.Request("heartbeat");
            Assert.Equal("executed", Status(await Tap(tablet)));
        }
        second.Grants!.BlockAll();
        await second.DisposeAsync();

        var third = Create();
        await third.Check();
        Assert.DoesNotContain(third.Grants!.List(), grant => grant.Allowed);
        using (var tablet = await Connect(usb!))
        {
            await tablet.Request("heartbeat");
            Assert.Equal("denied", Status(await Tap(tablet)));
        }
    }

    [Fact]
    public async Task WithoutAPairingItSaysWhatToDoAndStartsNothingUntilThereIsOne()
    {
        paired = false;
        var host = Create();

        await host.Check();

        Assert.Equal(TabletLink.Unavailable, host.Status.Link);
        Assert.Contains("Pair-USB.ps1", host.Status.Headline);
        Assert.Null(host.Grants);
        Assert.Null(usb);
        // The pairing script needs the lock.
        Assert.Equal(0, locks);
        Assert.Empty(adb.Calls);

        paired = true;
        await host.Check();

        Assert.Equal(TabletLink.Waiting, host.Status.Link);
        Assert.NotNull(usb);
    }

    [Fact]
    public async Task SaysThatAConsoleHostRunsAndTakesOverAfterIt()
    {
        otherHost = true;
        var host = Create();

        await host.Check();

        Assert.Contains("Another ShieldBreaker Host runs", host.Status.Headline);
        Assert.Null(usb);
        Assert.Empty(adb.Calls);

        otherHost = false;
        await host.Check();

        Assert.Equal("Waiting for the tablet.", host.Status.Headline);
    }

    [Fact]
    public async Task ATabletConnectsByUsbAndBlockEverythingStopsTheNextTap()
    {
        var host = Create();
        await host.Check();
        Assert.Contains("Ready", host.Status.Usb);
        Assert.Equal("Off.", host.Status.Wifi);
        Assert.Equal("tcp:38471", adb.Mappings("TABLET01")["tcp:38471"]);
        Assert.All(host.Grants!.List(), grant => Assert.False(grant.Allowed));

        using var tablet = await Connect(usb!);
        await tablet.Request("heartbeat");
        Assert.Equal(TabletLink.Usb, host.Status.Link);
        Assert.Equal("Tablet connected by USB.", host.Status.Headline);
        Assert.True(host.Grants!.SetAllowed("counter.increment", true));
        Assert.Equal("executed", Status(await Tap(tablet)));

        host.Grants!.BlockAll();

        Assert.Equal("denied", Status(await Tap(tablet)));
        Assert.Contains(log.Lines(), line => line.Contains("Tablet counter.increment"));
        Assert.DoesNotContain(log.Lines(), line => line.Contains("TABLET01"));
    }

    [Fact]
    public async Task UsbAndWifiShareOneSessionAndOneRecordOfTheRequests()
    {
        var host = Create();
        host.SetWifi(true);
        await host.Check();
        Assert.Contains("192.168.1.10", host.Status.Wifi);
        host.Grants!.SetAllowed("counter.increment", true);
        var id = Guid.NewGuid();

        var first = await Connect(usb!);
        await first.Request("heartbeat");
        Assert.Equal("executed", Status(await Tap(first, id)));
        var second = Connect(wifi!).ContinueWith(async connected =>
        {
            var tablet = await connected;
            await tablet.Request("heartbeat");
            return tablet;
        }, TaskScheduler.Default).Unwrap();
        // The second session waits for the first one.
        Assert.NotSame(second, await Task.WhenAny(second, Task.Delay(500)));
        first.Dispose();
        using var other = await second.WaitAsync(HostFixture.Limit);

        Assert.Equal("duplicate", Status(await Tap(other, id)));
        Assert.Equal("executed", Status(await Tap(other)));
    }

    [Fact]
    public async Task ATakenUsbPortLeavesTheTabletUnmappedAndWifiWorking()
    {
        portTaken = true;
        var host = Create();
        host.SetWifi(true);

        await host.Check();

        Assert.Contains("Another program uses port 38471 on this PC", host.Status.Usb);
        Assert.Empty(adb.Calls);
        Assert.Contains("Listening on", host.Status.Wifi);

        portTaken = false;
        await host.Check();
        Assert.Contains("Ready", host.Status.Usb);
    }

    [Fact]
    public async Task ShowsATabletThatIsConnectedByWifi()
    {
        var listener = new FakeListener(IPAddress.Parse("192.168.1.10"));
        var host = new DesktopHost(environment with { ListenWifi = (_, _, _, _) => listener }, log);
        hosts.Add(host);
        host.SetWifi(true);
        await host.Check();

        listener.State = ConnectionState.ConnectedWifi;

        Assert.Equal(TabletLink.Wifi, host.Status.Link);
        Assert.Equal("Tablet connected by Wi-Fi.", host.Status.Headline);
    }

    [Fact]
    public async Task RemembersTheWifiSwitchAndTheChosenAdb()
    {
        var host = Create();
        Assert.False(host.WifiEnabled);
        Assert.False(host.ChooseAdb(Path.Combine(folder, "missing", "adb.exe")));
        Assert.True(host.ChooseAdb(Path.Combine(folder, "adb.exe")));
        host.SetWifi(true);
        await host.DisposeAsync();

        var next = Create();

        Assert.True(next.WifiEnabled);
        Assert.Equal(Path.Combine(folder, "adb.exe"), next.AdbPath);
    }

    [Fact]
    public async Task ExitRemovesTheMappingClosesTheListenersAndReleasesThePairing()
    {
        var host = Create();
        host.SetWifi(true);
        await host.Check();

        await host.DisposeAsync();

        Assert.Empty(adb.Mappings("TABLET01"));
        Assert.Equal(ConnectionState.Off, usb!.State);
        Assert.Equal(ConnectionState.Off, wifi!.State);
        Assert.Equal(0, locks);
        Assert.Null(host.Grants);
        await host.Check();
        Assert.Equal(TabletLink.Unavailable, host.Status.Link);
    }

    [Fact]
    public async Task KnowsThatATaskRunsAndExitEndsIt()
    {
        if (!OperatingSystem.IsWindows()) return;
        string project = Directory.CreateDirectory(Path.Combine(folder, "project")).FullName;
        string batch = Path.Combine(project, "Wait.cmd");
        File.WriteAllText(batch, "@echo off\r\nping -n 60 127.0.0.1 >task.alive\r\n");
        Configure(WorkspaceRegistry.FileName, new
        {
            version = 1, workspaces = new[] { new { name = "Project", path = project } }
        });
        Configure(TaskLaunch.FileName, new
        {
            version = 1,
            tasks = new[]
            {
                new { workspace = "Project", name = "Wait", kind = "task", program = batch, args = Array.Empty<string>() }
            }
        });
        var host = Create();
        await host.Check();
        Assert.False(host.HasRunningWork);
        host.Grants!.SetAllowed("task.run", true);
        using var tablet = await Connect(usb!);
        await tablet.Request("heartbeat");
        await tablet.Request("projects", ("project", "Project"));
        await tablet.Request("tasks_run", ("task", "Wait"));
        string alive = Path.Combine(project, "task.alive");
        await HostFixture.Until(() => File.Exists(alive), "the task to start");

        Assert.True(host.HasRunningWork);
        await host.DisposeAsync().AsTask().WaitAsync(HostFixture.Limit);

        Assert.False(host.HasRunningWork);
        Assert.Contains(log.Lines(), line => line.Contains("The task Wait in Project was stopped"));
    }

    private void Configure(string file, object content) =>
        File.WriteAllText(Path.Combine(folder, file), JsonSerializer.Serialize(content));

    private static HostDevices FakeDevices() => new()
    {
        SendShortcut = _ => true,
        SendMediaKey = _ => true,
        StartApplication = _ => true,
        OpenTarget = _ => true,
        StartScript = _ => Task.FromResult(0),
        Foreground = () => "notepad",
        Git = () => _ => new GitResult("not_repository"),
        GitChanges = () => new FakeGitChanges { Changes = [] },
        Agents = () => []
    };

    private static X509Certificate2 NewCertificate()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=Desktop fixture", rsa, HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        var now = DateTimeOffset.UtcNow;
        using var generated = request.CreateSelfSigned(now.AddDays(-1), now.AddDays(1));
        // Schannel needs credentials backed by a Windows key container.
        return X509CertificateLoader.LoadPkcs12(generated.Export(X509ContentType.Pfx), (string?)null,
            X509KeyStorageFlags.Exportable);
    }

    private sealed class Held(Action release) : IDisposable
    {
        public void Dispose() => release();
    }
}
