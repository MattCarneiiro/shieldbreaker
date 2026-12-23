using System.Net.Sockets;
using ShieldBreaker.Host;
using ShieldBreaker.Host.Commands;

if (args is not ([] or ["--usb"]))
{
    Console.Error.WriteLine("Usage: ShieldBreaker.Host [--usb]");
    return 2;
}

var runtime = new HostRuntime(TimeProvider.System);
var dispatcher = new CommandDispatcher(new HostCommands(runtime));
var session = new ConsoleSession(dispatcher, runtime);

try
{
    await using var usb = args.Length == 1 ? new UsbProbeServer(Console.Out) : null;
    if (usb is not null)
    {
        Console.WriteLine($"USB test ready on 127.0.0.1:{usb.Port}.");
    }
    session.Run(Console.In, Console.Out, showPrompt: !Console.IsInputRedirected && !Console.IsOutputRedirected);
    return 0;
}
catch (SocketException ex)
{
    Console.Error.WriteLine($"USB test unavailable: {ex.SocketErrorCode}.");
    return 1;
}
catch (IOException)
{
    Console.Error.WriteLine("The host could not read from or write to the console.");
    return 1;
}
