using System.Buffers.Binary;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;

namespace ShieldBreaker.Host;

internal enum ConnectionState { Off, UsbDiagnostic, WaitingUsb, WaitingWifi, ConnectedUsb, ConnectedWifi }

// Only authenticated sessions have access to the counter registry, never the console.
internal sealed class ProbeServer : IAsyncDisposable
{
    internal const int DefaultPort = 38471;
    internal const int WifiPort = 38472;
    private readonly bool wifi;
    private readonly TcpListener listener;
    private readonly ProbeProtocol protocol;
    private readonly HostRuntime runtime;
    private readonly Pairing? pairing;
    private readonly WorkspaceRegistry workspaces;
    private readonly CancellationTokenSource shutdown = new();
    private readonly Task loop;
    private volatile ConnectionState state;

    internal int Port => ((IPEndPoint)listener.LocalEndpoint).Port;
    internal ConnectionState State => state;
    private ConnectionState Listening => pairing is null ? ConnectionState.UsbDiagnostic :
        wifi ? ConnectionState.WaitingWifi : ConnectionState.WaitingUsb;

    public ProbeServer(TextWriter output, int port = DefaultPort, Pairing? pairing = null,
        IPAddress? wifiAddress = null, HostRuntime? runtime = null, ActionRegistry? actions = null,
        Func<string?>? activeProfile = null, WorkspaceRegistry? workspaces = null,
        Func<Workspace, GitResult>? gitStatus = null, DevRequests? dev = null)
    {
        this.runtime = runtime ?? new HostRuntime(TimeProvider.System);
        wifi = wifiAddress is not null;
        if (wifi && (pairing is null || !IsPrivateAddress(wifiAddress!.ToString())))
            throw new ArgumentException("Wi-Fi requires pairing and a private IPv4 address.");
        this.pairing = pairing;
        this.workspaces = workspaces ?? WorkspaceRegistry.Empty;
        protocol = new ProbeProtocol(pairing is null ? null : actions, pairing is null ? null : activeProfile,
            pairing is null ? null : gitStatus, pairing is null ? null : dev);
        listener = new TcpListener(wifiAddress ?? IPAddress.Loopback, wifi ? WifiPort : port);
        listener.ExclusiveAddressUse = true;
        listener.Start(backlog: 4);
        state = Listening;
        loop = ListenAsync(output, shutdown.Token);
    }

    internal static bool IsPrivateAddress(string input) =>
        IPAddress.TryParse(input, out var address) && address.ToString() == input &&
        address.GetAddressBytes() is [10, _, _, _] or [172, >= 16 and <= 31, _, _] or [192, 168, _, _];

    private async Task ListenAsync(TextWriter output, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var client = await listener.AcceptTcpClientAsync(stop);
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop);
                deadline.CancelAfter(TimeSpan.FromSeconds(pairing is null ? 3 : 8));
                var network = client.GetStream();
                using var tls = pairing is null ? null : new SslStream(network, false);
                Stream stream = network;
                if (tls is not null)
                {
                    await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                    {
                        ServerCertificate = pairing!.Certificate,
                        ClientCertificateRequired = true,
                        EnabledSslProtocols = SslProtocols.Tls12,
                        AllowRenegotiation = false,
                        AllowTlsResume = false,
                        RemoteCertificateValidationCallback = (_, peer, _, _) => pairing.Accepts(peer)
                    }, deadline.Token);
                    if (!tls.IsMutuallyAuthenticated || !tls.IsEncrypted) continue;
                    stream = tls;
                }
                await ServeAsync(stream, output, deadline, tls is not null);
            }
            catch (AuthenticationException)
            {
                // Refuse this peer without falling back to plaintext.
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                return;
            }
            catch (OperationCanceledException)
            {
                // A slow peer exhausted its own deadline.
            }
            catch (IOException)
            {
                // The device may disconnect during either half of the exchange.
            }
        }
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
                var reply = protocol.Respond(body, !wifi, authenticated, snapshot, projects);
                if (reply is null) return;
                if (inSession && reply.LogMessage.Length > 0) output.WriteLine(reply.LogMessage);

                BinaryPrimitives.WriteInt32BigEndian(header, reply.Body.Length);
                await stream.WriteAsync(header, deadline.Token);
                await stream.WriteAsync(reply.Body, deadline.Token);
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
}
