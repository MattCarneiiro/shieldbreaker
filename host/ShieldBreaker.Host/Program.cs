using ShieldBreaker.Host;
using ShieldBreaker.Host.Commands;

var runtime = new HostRuntime(TimeProvider.System);
var dispatcher = new CommandDispatcher(new HostCommands(runtime));
var session = new ConsoleSession(dispatcher, runtime);

try
{
    session.Run(Console.In, Console.Out, showPrompt: !Console.IsInputRedirected && !Console.IsOutputRedirected);
    return 0;
}
catch (IOException)
{
    Console.Error.WriteLine("The host could not read from or write to the console.");
    return 1;
}
