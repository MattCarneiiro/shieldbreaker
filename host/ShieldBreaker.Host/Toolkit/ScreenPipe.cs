using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace ShieldBreaker.Host.Toolkit;

/// <summary>
/// The pipe between the toolkit and the Windows program, which only the same Windows user can open, and not over
/// the network. Each connection carries one request and one answer, each a line of JSON of up to 64 KB.
/// </summary>
internal sealed class ScreenPipe : IDisposable
{
    internal const int MostBytes = 64 * 1024;
    internal static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);
    private const int Connections = 8;
    private const PipeOptions Options = PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly;

    private readonly string name;
    private readonly Func<ReadOnlyMemory<byte>, byte[]?> answer;
    private readonly Action<string> log;
    private readonly TimeSpan patience;
    private readonly CancellationTokenSource stop = new();
    // A slow client takes one of these and leaves the others free.
    private readonly SemaphoreSlim free = new(Connections, Connections);

    internal ScreenPipe(string name, Func<ReadOnlyMemory<byte>, byte[]?> answer, Action<string> log,
        TimeSpan? patience = null)
    {
        (this.name, this.answer, this.log, this.patience) = (name, answer, log, patience ?? Patience);
        // The first instance exists when this returns.
        _ = Listen(stop.Token);
    }

    /// <summary>The name of the pipe of the current Windows user.</summary>
    internal static string UserName { get; } = "ShieldBreaker.Screen." +
        (OperatingSystem.IsWindows() ? WindowsIdentity.GetCurrent().User!.Value : Environment.UserName);

    // CurrentUserOnly alone would also let the same account in from another PC, through the file sharing of Windows.
    private static NamedPipeServerStream Open(string name) => OperatingSystem.IsWindows()
        ? NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, Connections, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous, MostBytes, MostBytes, Security())
        : new(name, PipeDirection.InOut, Connections, PipeTransmissionMode.Byte, Options, MostBytes, MostBytes);

    [SupportedOSPlatform("windows")]
    internal static PipeSecurity Security()
    {
        var user = WindowsIdentity.GetCurrent().User!;
        var security = new PipeSecurity();
        // The client checks the owner, so that nobody else can answer in the place of the program.
        security.SetOwner(user);
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(new(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl,
            AccessControlType.Deny));
        security.AddAccessRule(new(user, PipeAccessRights.FullControl, AccessControlType.Allow));
        return security;
    }

    private async Task Listen(CancellationToken cancel)
    {
        bool failed = false;
        while (!cancel.IsCancellationRequested)
        {
            NamedPipeServerStream? server = null;
            bool held = false;
            try
            {
                await free.WaitAsync(cancel).ConfigureAwait(false);
                held = true;
                server = Open(name);
                await server.WaitForConnectionAsync(cancel).ConfigureAwait(false);
                failed = false;
                // Away from this loop, and from the thread of a window that made the pipe.
                var connected = server;
                _ = Task.Run(() => Serve(connected, cancel), CancellationToken.None);
            }
            catch (Exception error)
            {
                server?.Dispose();
                if (held) free.Release();
                if (cancel.IsCancellationRequested) return;
                if (!failed) log($"The pipe of the toolkit failed and is opened again: {error.GetType().Name}.");
                failed = true;
                await Task.Delay(TimeSpan.FromMilliseconds(500), CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    private async Task Serve(NamedPipeServerStream server, CancellationToken cancel)
    {
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            limit.CancelAfter(patience);
            if (await ReadLine(server, limit.Token).ConfigureAwait(false) is not { } request) return;
            if (answer(request) is not { } reply || reply.Length > MostBytes) return;
            limit.CancelAfter(patience);
            await WriteLine(server, reply, limit.Token).ConfigureAwait(false);
            // The client closes once it has the answer. Closing first could take the answer away from it.
            await server.ReadAsync(new byte[1], limit.Token).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            // A client that is mute, slow or gone only loses its own connection.
            if (error is not (IOException or OperationCanceledException or ObjectDisposedException))
            {
                log($"A request of the toolkit failed: {error.GetType().Name}.");
            }
        }
        finally
        {
            await server.DisposeAsync().ConfigureAwait(false);
            free.Release();
        }
    }

    /// <summary>
    /// Sends one request to the program and returns its answer. Throws TimeoutException while no program listens,
    /// UnauthorizedAccessException when the other side belongs to someone else, and IOException without an answer.
    /// </summary>
    internal static async Task<byte[]> Ask(string name, byte[] request, TimeSpan connectLimit, TimeSpan answerLimit)
    {
        // CurrentUserOnly also makes the client refuse a pipe that another user made.
        await using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, Options);
        await client.ConnectAsync((int)connectLimit.TotalMilliseconds).ConfigureAwait(false);
        using var limit = new CancellationTokenSource(answerLimit);
        try
        {
            await WriteLine(client, request, limit.Token).ConfigureAwait(false);
            return await ReadLine(client, limit.Token).ConfigureAwait(false)
                ?? throw new IOException("The program closed the connection without an answer.");
        }
        catch (OperationCanceledException)
        {
            throw new IOException("The program did not answer in time.");
        }
    }

    private static async Task WriteLine(PipeStream pipe, byte[] line, CancellationToken cancel)
    {
        byte[] sent = [.. line, (byte)'\n'];
        await pipe.WriteAsync(sent, cancel).ConfigureAwait(false);
    }

    /// <summary>Null when the other side closes before the end of the line, or sends more than 64 KB.</summary>
    private static async Task<byte[]?> ReadLine(PipeStream pipe, CancellationToken cancel)
    {
        var buffer = new byte[MostBytes + 1];
        int length = 0;
        while (length < buffer.Length)
        {
            int read = await pipe.ReadAsync(buffer.AsMemory(length), cancel).ConfigureAwait(false);
            if (read == 0) return null;
            int end = Array.IndexOf(buffer, (byte)'\n', length, read);
            if (end >= 0) return buffer[..end];
            length += read;
        }
        return null;
    }

    public void Dispose()
    {
        if (stop.IsCancellationRequested) return;
        stop.Cancel();
    }
}
