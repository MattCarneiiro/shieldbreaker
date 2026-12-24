using System.Buffers.Binary;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;

namespace ShieldBreaker.Host;

// A diagnostic endpoint. It has no reference to the console command dispatcher.
internal sealed class UsbProbeServer : IAsyncDisposable
{
    internal const int DefaultPort = 38471;
    private readonly TcpListener listener;
    private readonly ProbeProtocol protocol = new();
    private readonly Pairing? pairing;
    private readonly CancellationTokenSource shutdown = new();
    private readonly Task loop;

    internal int Port => ((IPEndPoint)listener.LocalEndpoint).Port;

    public UsbProbeServer(TextWriter output, int port = DefaultPort, Pairing? pairing = null)
    {
        this.pairing = pairing;
        listener = new TcpListener(IPAddress.Loopback, port);
        listener.Start(backlog: 4);
        loop = ListenAsync(output, shutdown.Token);
    }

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
                var header = new byte[4];
                await stream.ReadExactlyAsync(header, deadline.Token);
                int length = BinaryPrimitives.ReadInt32BigEndian(header);
                if (length is < 1 or > ProbeProtocol.MaxBytes) continue;

                var body = new byte[length];
                await stream.ReadExactlyAsync(body, deadline.Token);
                var reply = protocol.Respond(body);
                if (reply is null) continue;

                BinaryPrimitives.WriteInt32BigEndian(header, reply.Body.Length);
                await stream.WriteAsync(header, deadline.Token);
                await stream.WriteAsync(reply.Body, deadline.Token);
                output.WriteLine(tls is null ? reply.LogMessage : "Paired USB peer authenticated.");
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
            shutdown.Dispose();
        }
    }
}
