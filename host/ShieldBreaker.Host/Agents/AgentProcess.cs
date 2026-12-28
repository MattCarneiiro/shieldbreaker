using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

namespace ShieldBreaker.Host;

/// <summary>A fixed command line. Nothing in it comes from the tablet, except the ID of a listed conversation.</summary>
internal sealed record AgentCommand(string Program, IReadOnlyList<string> Arguments, string Folder);

/// <summary>Exchanges one JSON object per line with an agent program.</summary>
internal interface IAgentTransport : IDisposable
{
    /// <summary>Queues a message and returns at once. Messages after the end are dropped.</summary>
    void Send(object message);
}

/// <summary>
/// Opens a transport. Messages arrive one at a time. The exit callback comes once, after the last message, with the
/// exit code or null when it is unknown.
/// </summary>
internal delegate IAgentTransport AgentTransportFactory(AgentCommand command, Action<JsonElement> onMessage,
    Action<int?> onExit);

/// <summary>
/// Runs an agent program with no window and talks to it over its standard input and output. Its error output is
/// discarded, because it can hold private text.
/// </summary>
internal sealed class AgentProcess : IAgentTransport
{
    // Closing the standard input asks the program to end. After this time the Host ends it.
    private static readonly TimeSpan ExitLimit = TimeSpan.FromSeconds(2);

    private readonly Process process;
    private readonly ProcessTree tree;
    private readonly Channel<object> outgoing = Channel.CreateUnbounded<object>(new() { SingleReader = true });
    private int disposed;

    private AgentProcess(Process process)
    {
        this.process = process;
        tree = ProcessTree.Attach(process);
    }

    internal static IAgentTransport Start(AgentCommand command, Action<JsonElement> onMessage, Action<int?> onExit)
    {
        var utf8 = new UTF8Encoding(false);
        var info = new ProcessStartInfo
        {
            FileName = command.Program,
            WorkingDirectory = command.Folder,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = utf8,
            StandardOutputEncoding = utf8,
            StandardErrorEncoding = utf8
        };
        foreach (string argument in command.Arguments) info.ArgumentList.Add(argument);
        var agent = new AgentProcess(Process.Start(info) ?? throw new InvalidOperationException("No process started."));
        var errors = Task.Run(() => agent.Discard());
        _ = Task.Run(agent.Write);
        _ = Task.Run(() => agent.Read(onMessage, onExit, errors));
        return agent;
    }

    public void Send(object message) => outgoing.Writer.TryWrite(message);

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        outgoing.Writer.TryComplete();
        // Not awaited. If the Host exits first, Windows closes the job and ends the program.
        _ = Task.Delay(ExitLimit).ContinueWith(_ => tree.Kill(), TaskScheduler.Default);
    }

    private async Task Write()
    {
        try
        {
            using var input = process.StandardInput;
            input.NewLine = "\n";
            await foreach (object message in outgoing.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                await input.WriteLineAsync(JsonSerializer.Serialize(message)).ConfigureAwait(false);
                await input.FlushAsync().ConfigureAwait(false);
            }
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // The program closed its input. The reader reports the end.
        }
    }

    private async Task Discard()
    {
        try
        {
            await process.StandardError.BaseStream.CopyToAsync(Stream.Null).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // The process tree closed the pipe.
        }
    }

    private async Task Read(Action<JsonElement> onMessage, Action<int?> onExit, Task errors)
    {
        int? exitCode = null;
        try
        {
            while (await process.StandardOutput.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                if (Parse(line) is not { } message) continue;
                try
                {
                    onMessage(message);
                }
                catch (Exception error) when (error is KeyNotFoundException or InvalidOperationException
                    or FormatException)
                {
                    // An agent update can change a message. Skip the ones that no longer fit.
                }
            }
            await process.WaitForExitAsync().WaitAsync(ExitLimit).ConfigureAwait(false);
            exitCode = process.ExitCode;
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException or InvalidOperationException
            or TimeoutException or Win32Exception)
        {
            tree.Kill();
        }
        finally
        {
            Interlocked.Exchange(ref disposed, 1);
            outgoing.Writer.TryComplete();
            onExit(exitCode);
            await Task.WhenAny(errors, Task.Delay(ExitLimit)).ConfigureAwait(false);
            // Closing the job also ends what the agent left running.
            tree.Dispose();
            process.Dispose();
        }
    }

    private static JsonElement? Parse(string line)
    {
        try
        {
            using var document = JsonDocument.Parse(line);
            return document.RootElement.ValueKind == JsonValueKind.Object ? document.RootElement.Clone() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
