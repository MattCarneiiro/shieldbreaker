using System.Net;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text.Json;

namespace ShieldBreaker.Host.Desktop;

/// <summary>What the program uses from this PC. Only a test replaces a member of the Windows set.</summary>
internal sealed record DesktopEnvironment
{
    /// <summary>The ShieldBreaker folder of the current user.</summary>
    public required string Folder { get; init; }
    public required Func<bool> IsPaired { get; init; }
    /// <summary>Throws IOException while another Host holds the pairing.</summary>
    public required Func<IDisposable> AcquirePairingLock { get; init; }
    public required Func<Pairing> LoadPairing { get; init; }
    public required Func<IReadOnlyList<LanAdapter>> Adapters { get; init; }
    public HostDevices Devices { get; init; } = new();
    public Func<string?> PathVariable { get; init; } = () => Environment.GetEnvironmentVariable("PATH");
    public Func<string, bool> FileExists { get; init; } = File.Exists;
    public Func<string, IAdb> Adb { get; init; } = path => new AdbProcess(path);
    public Func<HostServices, HostRuntime, Pairing, IListener> ListenUsb { get; init; } =
        (services, runtime, pairing) => services.CreateServer(runtime, pairing, wifi: null);
    public Func<HostServices, HostRuntime, Pairing, IPAddress, IListener> ListenWifi { get; init; } =
        (services, runtime, pairing, address) => services.CreateServer(runtime, pairing, address);

    [SupportedOSPlatform("windows")]
    internal static DesktopEnvironment ForWindows()
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ShieldBreaker");
        // The same files as Program.cs, so that the console Host and the program never run at once.
        var usb = Path.Combine(folder, "USB");
        return new DesktopEnvironment
        {
            Folder = folder,
            IsPaired = () => File.Exists(Path.Combine(usb, "pairing.json")),
            AcquirePairingLock = () =>
            {
                Directory.CreateDirectory(usb);
                return File.Open(Path.Combine(usb, "pairing.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite,
                    FileShare.None);
            },
            LoadPairing = () => new PairingStore(usb).Load(),
            Adapters = WindowsNetworks.Read
        };
    }
}

internal enum TabletLink { Unavailable, Waiting, Usb, Wifi }

/// <summary>What the window and the icon show. Usb and Wifi are empty while the Host does not run.</summary>
internal sealed record DesktopStatus(TabletLink Link, string Headline, string Usb = "", string Wifi = "");

/// <summary>
/// The Host of the program: it starts once the PC is paired, listens on USB and Wi-Fi with one shared session and
/// keeps the cable mapping. A check runs every few seconds, so a failure of one part is tried again.
/// </summary>
internal sealed class DesktopHost : IAsyncDisposable
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan RemoveLimit = TimeSpan.FromSeconds(5);

    private readonly DesktopEnvironment environment;
    private readonly LogBuffer log;
    private readonly PreferencesStore store;
    private readonly HostRuntime runtime = new(TimeProvider.System);
    private readonly UsbBridge usbBridge;
    private readonly WifiBridge wifiBridge;
    // Checks and the exit never overlap.
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly SemaphoreSlim wake = new(0, 1);
    private readonly Lock settings = new();
    private volatile DesktopPreferences preferences;
    private volatile HostServices? services;
    private volatile IListener? usb;
    private volatile string problem = "Starting.";
    private volatile string usbText = "";
    private volatile string wifiText = "";
    private IDisposable? pairingLock;
    private Pairing? pairing;
    private bool disposed;

    internal DesktopHost(DesktopEnvironment environment, LogBuffer log)
    {
        this.environment = environment;
        this.log = log;
        store = new PreferencesStore(Path.Combine(environment.Folder, PreferencesStore.FileName));
        (preferences, var warning) = store.Load();
        if (warning is not null) log.WriteLine(warning);
        usbBridge = new UsbBridge(() => AdbPath is { } path ? environment.Adb(path) : null);
        wifiBridge = new WifiBridge(environment.Adapters,
            address => environment.ListenWifi(services!, runtime, pairing!, address));
    }

    internal bool WifiEnabled => preferences.Wifi;

    internal string? AdbPath =>
        AdbLocation.Find(preferences.Adb, environment.PathVariable(), environment.FileExists);

    /// <summary>Null while the Host does not run.</summary>
    internal HostGrants? Grants => services?.Grants;

    internal bool HasRunningWork => services?.HasRunningWork == true;

    internal DesktopStatus Status
    {
        get
        {
            if (problem.Length > 0) return new(TabletLink.Unavailable, problem);
            var link = usb?.State == ConnectionState.ConnectedUsb ? TabletLink.Usb
                : wifiBridge.State == ConnectionState.ConnectedWifi ? TabletLink.Wifi
                : TabletLink.Waiting;
            string headline = link switch
            {
                TabletLink.Usb => "Tablet connected by USB.",
                TabletLink.Wifi => "Tablet connected by Wi-Fi.",
                _ => "Waiting for the tablet."
            };
            return new(link, headline, usbText, wifiText);
        }
    }

    internal void SetWifi(bool enabled)
    {
        Change(current => current with { Wifi = enabled });
        Wake();
    }

    /// <summary>Returns false for a file that is not a local adb.exe.</summary>
    internal bool ChooseAdb(string path)
    {
        if (!AdbLocation.IsUsable(path, environment.FileExists)) return false;
        Change(current => current with { Adb = path });
        Wake();
        return true;
    }

    private void Change(Func<DesktopPreferences, DesktopPreferences> change)
    {
        lock (settings)
        {
            preferences = change(preferences);
            if (!store.Save(preferences)) log.WriteLine("The setting could not be saved. It lasts until Exit.");
        }
    }

    /// <summary>Asks the running loop to check now.</summary>
    internal void Wake()
    {
        try
        {
            wake.Release();
        }
        catch (SemaphoreFullException)
        {
            // A check is already asked for.
        }
    }

    internal async Task Run(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await Check(stop);
                await wake.WaitAsync(Interval, stop);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                return;
            }
            catch (Exception error)
            {
                // The message could hold a path, so only the type shows.
                log.WriteLine($"A check of the connection failed: {error.GetType().Name}.");
                await Task.Delay(Interval, CancellationToken.None);
            }
        }
    }

    /// <summary>One round: start the Host if it can, then look after both transports.</summary>
    internal async Task Check(CancellationToken stop = default)
    {
        await gate.WaitAsync(stop);
        try
        {
            if (disposed) return;
            if (services is null)
            {
                string result = TryStart();
                if (result != problem && result.Length > 0) log.WriteLine(result);
                problem = result;
                if (result.Length > 0) return;
            }
            // Each transport reports its own failure, and neither waits for the other.
            await Task.WhenAll(CheckWifi(), CheckUsb(stop));
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Returns an empty text once the Host runs, or else what to do.</summary>
    private string TryStart()
    {
        if (!environment.IsPaired())
            return "No tablet is paired yet. Pair it over USB with scripts\\Pair-USB.ps1. This program then starts " +
                "by itself.";
        try
        {
            pairingLock = environment.AcquirePairingLock();
        }
        catch (IOException)
        {
            return "Another ShieldBreaker Host runs on this PC. Type host.exit in its console. This program then " +
                "takes over.";
        }
        catch (UnauthorizedAccessException)
        {
            return "Windows refused access to the pairing folder.";
        }
        try
        {
            pairing = environment.LoadPairing();
            var started = new HostServices(environment.Folder, log, paired: true, environment.Devices);
            try
            {
                started.ReportConfiguration();
                // Before any connection opens, so the tablet never sees a state that the owner did not leave.
                GrantStore.Attach(started.Grants, environment.Folder, pairing.ClientPin, log.WriteLine);
            }
            catch
            {
                started.Dispose();
                throw;
            }
            services = started;
            int allowed = started.Grants.List().Count(grant => grant.Allowed);
            log.WriteLine(allowed == 0 ? "ShieldBreaker Host started. Everything is blocked."
                : $"ShieldBreaker Host started. Permissions allowed: {allowed}.");
            return "";
        }
        catch (Exception error)
        {
            Release();
            return error is CryptographicException or JsonException or InvalidDataException or FormatException
                ? "The pairing record can't be read. Forget the pairing and pair the tablet again."
                : $"The Host could not start: {error.GetType().Name}. Check the files in the ShieldBreaker folder.";
        }
    }

    private async Task CheckUsb(CancellationToken stop)
    {
        if (usb is null)
        {
            try
            {
                usb = environment.ListenUsb(services!, runtime, pairing!);
            }
            catch (SocketException)
            {
                // Without its own listener, a mapping would lead the tablet to the other program.
                usbText = Report(usbText, "USB", UsbBridge.Describe(UsbState.PortTakenOnPc));
                return;
            }
        }
        var state = await usbBridge.Check(stop);
        usbText = Report(usbText, "USB", UsbBridge.Describe(state));
    }

    private async Task CheckWifi()
    {
        wifiText = Report(wifiText, "Wi-Fi", await wifiBridge.Check(preferences.Wifi));
    }

    /// <summary>Logs a change of a transport's text and returns the new one.</summary>
    private string Report(string current, string transport, string text)
    {
        if (current != text) log.WriteLine($"{transport}: {text}");
        return text;
    }

    private void Release()
    {
        pairing?.Dispose();
        pairing = null;
        pairingLock?.Dispose();
        pairingLock = null;
    }

    /// <summary>Removes the cable mapping, closes the listeners and ends running tasks and agents.</summary>
    public async ValueTask DisposeAsync()
    {
        await gate.WaitAsync();
        try
        {
            if (disposed) return;
            disposed = true;
            try
            {
                using var limit = new CancellationTokenSource(RemoveLimit);
                await usbBridge.Remove(limit.Token);
            }
            catch (OperationCanceledException)
            {
                log.WriteLine("The cable mapping could not be removed in time.");
            }
            await wifiBridge.Close();
            if (usb is { } open) await open.DisposeAsync();
            usb = null;
            // After the listeners, as Program.cs does.
            services?.Dispose();
            services = null;
            problem = "Stopped.";
            Release();
        }
        finally
        {
            gate.Release();
        }
    }
}
