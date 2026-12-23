using System.Net;
using System.Net.Sockets;

namespace ShieldBreaker.Host.Tests;

public class UsbProbeTests
{
    [Fact]
    public async Task RepliesToFragmentedProbesAndPreservesEachId()
    {
        await using var server = new UsbProbeServer(TextWriter.Null, 0);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        foreach (byte id in new byte[] { 0, 255 })
        {
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
            var stream = client.GetStream();
            var token = Enumerable.Repeat(id, 16).ToArray();
            await stream.WriteAsync("SBP?"u8.ToArray(), timeout.Token);
            await stream.WriteAsync(token, timeout.Token);
            byte[] response = new byte[20];
            await stream.ReadExactlyAsync(response, timeout.Token);
            Assert.Equal("SBP!"u8.ToArray(), response[..4]);
            Assert.Equal(token, response[4..]);
        }
    }

    [Fact]
    public async Task RejectsConsoleInputAndSurvivesAnInterruptedRequest()
    {
        using var output = new StringWriter();
        await using var server = new UsbProbeServer(output, 0);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using (var partial = new TcpClient())
        {
            await partial.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
            await partial.GetStream().WriteAsync("SBP?"u8.ToArray(), timeout.Token);
        }
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        var stream = client.GetStream();
        await stream.WriteAsync("host.exit\nhost.exit\n"u8.ToArray(), timeout.Token);
        Assert.Equal(0, await stream.ReadAsync(new byte[1], timeout.Token));
        Assert.Empty(output.ToString());
    }

    [Fact]
    public async Task ShutdownCancelsPendingReadAndReleasesPort()
    {
        var server = new UsbProbeServer(TextWriter.Null, 0);
        int port = server.Port;
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port);
        await server.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2));
        await using var next = new UsbProbeServer(TextWriter.Null, port);
    }
}
