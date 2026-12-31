using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using ShieldBreaker.Host;
using ShieldBreaker.Host.Toolkit;

// Before anything else: the toolkit touches no file, and its standard output carries only the protocol.
if (args is ["--toolkit", .. var toolkit]) return await ToolkitProcess.Run(toolkit);

IPAddress? wifi = null;
if (args is ["--wifi", var localAddress] && ProbeServer.IsPrivateAddress(localAddress))
{
    wifi = IPAddress.Parse(localAddress);
}
else if (args is not ([] or ["--usb"] or ["--pair"] or ["--auth"] or ["--forget"]))
{
    Console.Error.WriteLine("Usage: ShieldBreaker.Host [--usb | --pair | --auth | --forget | --wifi <private PC IPv4> | --toolkit]");
    return 2;
}

var runtime = new HostRuntime(TimeProvider.System);

try
{
    Pairing? identity = null;
    bool needsStore = wifi is not null || args is ["--pair"] or ["--auth"] or ["--forget"];
    using var pairingLock = needsStore ? AcquirePairingLock() : null;
    if (needsStore)
    {
        if (!OperatingSystem.IsWindows()) return 2;
        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ShieldBreaker", "USB");
        var store = new PairingStore(directory);
        if (args is ["--forget"])
        {
            store.Forget();
            Console.WriteLine("Local USB pairing removed.");
            return 0;
        }
        if (args is ["--pair"])
        {
            using var enrolled = store.Enroll(Console.ReadLine());
            Console.WriteLine(enrolled.HostPin);
            return 0;
        }
        identity = store.Load();
    }
    using var pairing = identity;
    var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ShieldBreaker");
    using var services = new HostServices(folder, Console.Out, paired: pairing is not null);
    await using var server = args.Length == 0 ? null : services.CreateServer(runtime, pairing, wifi);
    if (server is not null)
    {
        Console.WriteLine(wifi is not null ? $"Authenticated Wi-Fi ready on {wifi}:{server.Port}."
            : pairing is null ? $"USB test ready on 127.0.0.1:{server.Port}."
            : $"Authenticated USB ready on 127.0.0.1:{server.Port}.");
    }
    var session = new ConsoleSession(services.CreateCommands(runtime, () => server?.State ?? ConnectionState.Off),
        runtime);
    session.Run(Console.In, Console.Out, showPrompt: !Console.IsInputRedirected && !Console.IsOutputRedirected);
    return 0;
}
catch (SocketException ex)
{
    Console.Error.WriteLine($"Connection test unavailable: {ex.SocketErrorCode}.");
    return 1;
}
catch (IOException)
{
    Console.Error.WriteLine("I/O failed. Check the pairing record and console.");
    return 1;
}
catch (Exception error) when (error is CryptographicException or JsonException or InvalidDataException
    or FormatException or UnauthorizedAccessException or ArgumentException)
{
    Console.Error.WriteLine("Pairing unavailable. Check the local keys and pairing record.");
    return 1;
}

static FileStream AcquirePairingLock()
{
    var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ShieldBreaker", "USB");
    Directory.CreateDirectory(directory);
    return File.Open(Path.Combine(directory, "pairing.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
}
