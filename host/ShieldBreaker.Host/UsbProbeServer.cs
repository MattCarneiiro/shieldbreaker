using System.Net;
using System.Net.Sockets;

namespace ShieldBreaker.Host;

// A diagnostic endpoint. It has no reference to the console command dispatcher.
internal sealed class UsbProbeServer : IAsyncDisposable
{
    internal const int DefaultPort = 38471;
    private readonly TcpListener listener;
    private readonly CancellationTokenSource shutdown = new();
    private readonly Task loop;

    internal int Port => ((IPEndPoint)listener.LocalEndpoint).Port;

    public UsbProbeServer(TextWriter output, int port = DefaultPort)
    {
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
                deadline.CancelAfter(TimeSpan.FromSeconds(3));
                var stream = client.GetStream();
                // Four bytes of diagnostic marker followed by a 16-byte correlation ID.
                var frame = new byte[20];
                await stream.ReadExactlyAsync(frame, deadline.Token);
                if (!frame.AsSpan(0, 4).SequenceEqual("SBP?"u8))
                {
                    continue;
                }

                frame[3] = (byte)'!';
                await stream.WriteAsync(frame, deadline.Token);
                output.WriteLine("USB probe answered.");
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
