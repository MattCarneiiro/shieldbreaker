using ShieldBreaker.Host.Commands;

namespace ShieldBreaker.Host;

internal sealed class ConsoleSession(CommandDispatcher dispatcher, HostRuntime runtime)
{
    public void Run(TextReader input, TextWriter output, bool showPrompt)
    {
        output.WriteLine("ShieldBreaker Host started.");
        output.WriteLine(dispatcher.Help);

        while (true)
        {
            if (showPrompt)
            {
                output.Write("> ");
                output.Flush();
            }

            string? line = input.ReadLine();
            if (line is null)
            {
                break;
            }

            CommandResult result = dispatcher.Dispatch(line);
            if (result.Message is not null)
            {
                output.WriteLine(result.Message);
            }

            if (result.ShouldExit)
            {
                break;
            }
        }

        output.WriteLine($"ShieldBreaker Host stopped after {(long)runtime.Uptime.TotalSeconds}s.");
    }
}
