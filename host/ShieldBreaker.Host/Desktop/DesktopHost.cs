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
    /// <summary>Trusts the tablet with this pin and returns the pin of the PC. It never replaces another tablet.</summary>
    public required Func<string, string> Enroll { get; init; }
    public required Action ForgetPairing { get; init; }
    public required Func<IReadOnlyList<LanAdapter>> Adapters { get; init; }
    public HostDevices Devices { get; init; } = new();
    public Func<string?> PathVariable { get; init; } = () => Environment.GetEnvironmentVariable("PATH");
    public Func<string, bool> FileExists { get; init; } = File.Exists;
    public Func<string, IAdb> Adb { get; init; } = path => new AdbProcess(path);
    /// <summary>Whether Windows sees a device with USB debugging, also when adb does not.</summary>
    public Func<bool> TabletOnCable { get; init; } = () => false;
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
            TabletOnCable = UsbDebugging.IsThere,
            IsPaired = () => File.Exists(Path.Combine(usb, "pairing.json")),
            AcquirePairingLock = () =>
            {
                Directory.CreateDirectory(usb);
                return File.Open(Path.Combine(usb, "pairing.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite,
                    FileShare.None);
            },
            LoadPairing = () => new PairingStore(usb).Load(),
            Enroll = pin =>
            {
                using var enrolled = new PairingStore(usb).Enroll(pin);
                return enrolled.HostPin;
            },
            ForgetPairing = () =>
            {
                if (Directory.Exists(usb)) new PairingStore(usb).Forget();
            },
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
    private const string OtherHost = "Another ShieldBreaker Host runs on this PC. Type host.exit in its console.";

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
    // Only for the screen, while no tablet is paired. Nothing listens to it.
    private volatile HostServices? unpaired;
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
        usbBridge = new UsbBridge(() => AdbPath is { } path ? environment.Adb(path) : null, environment.TabletOnCable,
            log.WriteLine);
        wifiBridge = new WifiBridge(environment.Adapters,
            address => environment.ListenWifi(services!, runtime, pairing!, address));
    }

    internal bool WifiEnabled => preferences.Wifi;

    internal string? AdbPath =>
        AdbLocation.Find(preferences.Adb, environment.PathVariable(), environment.FileExists);

    /// <summary>Null while the Host does not run.</summary>
    internal HostGrants? Grants => services?.Grants;

    /// <summary>Null while the Host does not run.</summary>
    internal GrantAsks? Asks => services?.Asks;

    /// <summary>
    /// What the tablet shows. Also there while no tablet is paired, so that the owner can put the screen together
    /// before. The permissions of that time are not saved. Null while the Host can't run.
    /// </summary>
    internal IScreenDesk? Screen => (services ?? unpaired)?.Screen;

    /// <summary>The ShieldBreaker folder of the current user, with the configuration files.</summary>
    internal string Folder => environment.Folder;

    internal bool IsPaired => environment.IsPaired();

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
        {
            PrepareScreen();
            return "No tablet is paired yet. Choose Settings and pair it over USB.";
        }
        // The Host reads the screen file again.
        DropScreen();
        try
        {
            pairingLock = environment.AcquirePairingLock();
        }
        catch (IOException)
        {
            return OtherHost + " This program then takes over.";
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
                started.Asks.HasWindow = true;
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

    private void PrepareScreen()
    {
        if (unpaired is not null) return;
        try
        {
            unpaired = new HostServices(environment.Folder, log, paired: false, environment.Devices);
        }
        catch (Exception error)
        {
            log.WriteLine($"The screen of the tablet can't be edited: {error.GetType().Name}.");
        }
    }

    private void DropScreen()
    {
        unpaired?.Dispose();
        unpaired = null;
    }

    /// <summary>
    /// Starts the Host again, so that it reads the configuration files. This ends running tasks and agents, and the
    /// tablet connects again by itself. The cable mapping stays.
    /// </summary>
    internal async Task Reload()
    {
        await gate.WaitAsync();
        try
        {
            if (disposed) return;
            DropScreen();
            if (services is null)
            {
                Wake();
                return;
            }
            problem = "Applying the settings.";
            await StopHost();
        }
        finally
        {
            gate.Release();
        }
        Wake();
    }

    /// <summary>Pairs the tablet on the cable. Returns an empty text, or else what to do.</summary>
    internal async Task<string> Pair(CancellationToken stop = default)
    {
        await gate.WaitAsync(stop);
        IDisposable? held = null;
        try
        {
            if (disposed) return "Stopped.";
            if (AdbPath is not { } path) return UsbBridge.Describe(UsbState.AdbMissing);
            // A running Host already holds the lock. Then the same tablet pairs again, and another one is refused.
            if (pairingLock is null) held = environment.AcquirePairingLock();
            string result = await new TabletPairing(environment.Adb(path), environment.IsPaired, environment.Enroll)
                .Run(stop);
            log.WriteLine(result.Length == 0 ? "The tablet is paired." : $"Pairing: {result}");
            return result;
        }
        catch (IOException)
        {
            return OtherHost;
        }
        catch (UnauthorizedAccessException)
        {
            return "Windows refused access to the pairing folder.";
        }
        finally
        {
            held?.Dispose();
            gate.Release();
            Wake();
        }
    }

    /// <summary>
    /// Removes the pairing of this PC and the grants of the tablet, and stops the Host. Returns an empty text, or else
    /// what went wrong.
    /// </summary>
    internal async Task<string> Forget()
    {
        await gate.WaitAsync();
        IDisposable? held = null;
        try
        {
            if (disposed) return "Stopped.";
            if (services is not null)
            {
                await RemoveMapping();
                problem = "Removing the pairing.";
                await StopHost();
            }
            try
            {
                held = environment.AcquirePairingLock();
            }
            catch (IOException)
            {
                return OtherHost;
            }
            environment.ForgetPairing();
            log.WriteLine("The pairing was removed from this PC.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException)
        {
            return "Windows refused to remove the pairing. The tablet is still paired.";
        }
        finally
        {
            held?.Dispose();
            gate.Release();
            Wake();
        }
        try
        {
            File.Delete(Path.Combine(environment.Folder, GrantStore.FileName));
            return "";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The same tablet key could be paired again and would find its grants.
            return $"The pairing was removed, but {GrantStore.FileName} could not be deleted. Delete it.";
        }
    }

    private async Task RemoveMapping()
    {
        try
        {
            using var limit = new CancellationTokenSource(RemoveLimit);
            await usbBridge.Remove(limit.Token);
        }
        catch (OperationCanceledException)
        {
            log.WriteLine("The cable mapping could not be removed in time.");
        }
    }

    private async Task StopHost()
    {
        await wifiBridge.Close();
        if (usb is { } open) await open.DisposeAsync();
        usb = null;
        // After the listeners, as Program.cs does.
        services?.Dispose();
        services = null;
        DropScreen();
        Release();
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
            await RemoveMapping();
            await StopHost();
            problem = "Stopped.";
        }
        finally
        {
            gate.Release();
        }
    }
}
