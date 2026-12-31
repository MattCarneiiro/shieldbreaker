using System.Buffers.Binary;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;

namespace ShieldBreaker.Host;

internal enum ConnectionState { Off, UsbDiagnostic, WaitingUsb, WaitingWifi, ConnectedUsb, ConnectedWifi }

/// <summary>A running listener. The program shows its state and closes it.</summary>
internal interface IListener : IAsyncDisposable
{
    ConnectionState State { get; }
}

/// <summary>
/// What the paired listeners of one Host share, so that USB and Wi-Fi together hold one session and one record of
/// the requests.
/// </summary>
internal sealed class SharedSession(ProbeProtocol protocol)
{
    internal ProbeProtocol Protocol => protocol;

    // One paired session at a time. It also guards the protocol state, which is not thread safe. Its wait handle is
    // never used, so it needs no disposal.
    internal SemaphoreSlim Gate { get; } = new(1, 1);
}

// Only authenticated sessions have access to the counter registry, never the console.
internal sealed class ProbeServer : IListener
{
    internal const int DefaultPort = 38471;
    internal const int WifiPort = 38472;
    // Connections that have not finished TLS. A peer without the pinned certificate never gets further.
    internal const int MaxPending = 8;
    private readonly bool wifi;
    private readonly TcpListener listener;
    private readonly SharedSession shared;
    private readonly HostRuntime runtime;
    private readonly Pairing? pairing;
    private readonly WorkspaceRegistry workspaces;
    private readonly Action? sessionClosed;
    private readonly CancellationTokenSource shutdown = new();
    private readonly Task loop;
    // Oldest first. The lock also keeps a connection from being closed after it was disposed.
    private readonly List<PendingPeer> pending = [];
    private readonly Lock pendingGate = new();
    private volatile ConnectionState state;

    internal int Port => ((IPEndPoint)listener.LocalEndpoint).Port;
    public ConnectionState State => state;
    private ConnectionState Listening => pairing is null ? ConnectionState.UsbDiagnostic :
        wifi ? ConnectionState.WaitingWifi : ConnectionState.WaitingUsb;

    public ProbeServer(TextWriter output, int port = DefaultPort, Pairing? pairing = null,
        IPAddress? wifiAddress = null, HostRuntime? runtime = null, ActionRegistry? actions = null,
        Func<string?>? activeProfile = null, WorkspaceRegistry? workspaces = null,
        Func<Workspace, GitResult>? gitStatus = null, DevRequests? dev = null, SharedSession? session = null,
        Action? sessionClosed = null)
    {
        this.sessionClosed = sessionClosed;
        this.runtime = runtime ?? new HostRuntime(TimeProvider.System);
        wifi = wifiAddress is not null;
        if (wifi && (pairing is null || !IsPrivateAddress(wifiAddress!.ToString())))
            throw new ArgumentException("Wi-Fi requires pairing and a private IPv4 address.");
        if (session is not null && pairing is null)
            throw new ArgumentException("A shared session requires pairing.");
        this.pairing = pairing;
        this.workspaces = workspaces ?? WorkspaceRegistry.Empty;
        shared = session ?? new SharedSession(new ProbeProtocol(pairing is null ? null : actions,
            pairing is null ? null : activeProfile, pairing is null ? null : gitStatus, pairing is null ? null : dev));
        listener = new TcpListener(wifiAddress ?? IPAddress.Loopback, wifi ? WifiPort : port);
        listener.ExclusiveAddressUse = true;
        listener.Start(backlog: MaxPending);
        state = Listening;
        loop = ListenAsync(output, shutdown.Token);
    }

    internal static bool IsPrivateAddress(string input) =>
        IPAddress.TryParse(input, out var address) && address.ToString() == input &&
        address.GetAddressBytes() is [10, _, _, _] or [172, >= 16 and <= 31, _, _] or [192, 168, _, _];

    /// <summary>
    /// Paired handshakes run side by side, so that a peer that stays silent cannot keep the owner out. The
    /// unpaired diagnostic serves one connection at a time.
    /// </summary>
    private async Task ListenAsync(TextWriter output, CancellationToken stop)
    {
        var running = new List<Task>();
        while (!stop.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(stop);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (SocketException)
            {
                // The peer gave up before the connection was accepted.
                continue;
            }
            var connection = ConnectAsync(client, output, stop);
            if (pairing is null) await connection;
            else
            {
                running.RemoveAll(task => task.IsCompleted);
                running.Add(connection);
            }
        }
        await Task.WhenAll(running);
    }

    private async Task ConnectAsync(TcpClient client, TextWriter output, CancellationToken stop)
    {
        using var owned = client;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop);
        deadline.CancelAfter(TimeSpan.FromSeconds(pairing is null ? 3 : 8));
        PendingPeer? waiting = null;
        try
        {
            // The messages are small and each one is waited for, so none of them is held back to be joined with others.
            client.NoDelay = true;
            var network = client.GetStream();
            if (pairing is null)
            {
                await ServeAsync(network, output, deadline, false);
                return;
            }
            waiting = Admit(((IPEndPoint)client.Client.RemoteEndPoint!).Address, deadline);
            using var tls = new SslStream(network, false);
            await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificate = pairing.Certificate,
                ClientCertificateRequired = true,
                EnabledSslProtocols = SslProtocols.Tls12,
                AllowRenegotiation = false,
                AllowTlsResume = false,
                RemoteCertificateValidationCallback = (_, peer, _, _) => pairing.Accepts(peer)
            }, deadline.Token);
            if (!tls.IsMutuallyAuthenticated || !tls.IsEncrypted) return;
            Release(waiting);
            if (!await shared.Gate.WaitAsync(0, deadline.Token))
            {
                await shared.Gate.WaitAsync(deadline.Token);
                // The wait for the other session does not count against this one.
                deadline.CancelAfter(TimeSpan.FromSeconds(8));
            }
            try
            {
                await ServeAsync(tls, output, deadline, true);
            }
            finally
            {
                shared.Gate.Release();
            }
        }
        catch (Exception error) when (error is AuthenticationException or OperationCanceledException or IOException)
        {
            // Refused, too slow, replaced by a newer connection or gone. There is no plaintext fallback.
        }
        catch (Exception error)
        {
            // One connection never takes the listener down. The message could hold a path, so only the type shows.
            output.WriteLine($"Connection closed after an error: {error.GetType().Name}.");
        }
        finally
        {
            if (waiting is not null) Release(waiting);
        }
    }

    private PendingPeer Admit(IPAddress address, CancellationTokenSource deadline)
    {
        var added = new PendingPeer(address, deadline);
        lock (pendingGate)
        {
            pending.Add(added);
            if (pending.Count > MaxPending)
            {
                int index = Victim(pending.Select(entry => entry.Address).ToArray());
                var victim = pending[index];
                pending.RemoveAt(index);
                victim.Deadline.Cancel();
            }
        }
        return added;
    }

    private void Release(PendingPeer done)
    {
        lock (pendingGate) pending.Remove(done);
    }

    /// <summary>
    /// The oldest connection of the address that holds the most. A peer that opens many connections replaces its
    /// own, not the owner's.
    /// </summary>
    internal static int Victim(IReadOnlyList<IPAddress> oldestFirst)
    {
        var busiest = oldestFirst.GroupBy(address => address).MaxBy(group => group.Count())!.Key;
        int index = 0;
        while (!oldestFirst[index].Equals(busiest)) index++;
        return index;
    }

    private async Task ServeAsync(Stream stream, TextWriter output, CancellationTokenSource deadline, bool authenticated)
    {
        var header = new byte[4];
        bool inSession = false;
        var projects = authenticated ? new ProjectSelection(workspaces, Directory.Exists) : null;
        try
        {
            while (!deadline.IsCancellationRequested)
            {
                await stream.ReadExactlyAsync(header, deadline.Token);
                int length = BinaryPrimitives.ReadInt32BigEndian(header);
                if (length is < 1 or > ProbeProtocol.MaxBytes) return;
                var body = new byte[length];
                await stream.ReadExactlyAsync(body, deadline.Token);
                HostSnapshot? snapshot = inSession
                    ? new HostSnapshot(wifi, runtime.Uptime.Ticks / TimeSpan.TicksPerSecond)
                    : null;
                var reply = shared.Protocol.Respond(body, !wifi, authenticated, snapshot, projects);
                if (reply is null) return;
                if (inSession && reply.LogMessage.Length > 0) output.WriteLine(reply.LogMessage);

                // In two writes the second one would wait for the tablet to confirm the first, about 40 ms each time.
                var frame = new byte[header.Length + reply.Body.Length];
                BinaryPrimitives.WriteInt32BigEndian(frame, reply.Body.Length);
                reply.Body.CopyTo(frame, header.Length);
                await stream.WriteAsync(frame, deadline.Token);
                if (!reply.KeepOpen)
                {
                    output.WriteLine(wifi ? "Paired Wi-Fi peer authenticated." :
                        authenticated ? "Paired USB peer authenticated." : reply.LogMessage);
                    return;
                }
                if (!inSession)
                {
                    inSession = true;
                    state = wifi ? ConnectionState.ConnectedWifi : ConnectionState.ConnectedUsb;
                    output.WriteLine(reply.LogMessage);
                }
                deadline.CancelAfter(TimeSpan.FromSeconds(15));
            }
        }
        finally
        {
            if (inSession)
            {
                state = Listening;
                sessionClosed?.Invoke();
                output.WriteLine("Paired session closed.");
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        shutdown.Cancel();
        try
        {
            await loop;
        }
        finally
        {
            listener.Stop();
            state = ConnectionState.Off;
            shutdown.Dispose();
        }
    }

    private sealed record PendingPeer(IPAddress Address, CancellationTokenSource Deadline);
}
