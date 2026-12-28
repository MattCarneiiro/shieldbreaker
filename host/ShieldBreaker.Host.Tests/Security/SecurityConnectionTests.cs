using System.Buffers.Binary;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;

namespace ShieldBreaker.Host.Tests.Security;

/// <summary>What a peer on the network or a program on the PC can do to the listener without the pairing.</summary>
public sealed class SecurityConnectionTests : IDisposable
{
    private readonly X509Certificate2 peer = NewCertificate();
    private readonly Pairing pairing;

    public SecurityConnectionTests() =>
        pairing = new Pairing(NewCertificate(), peer.GetCertHashString(HashAlgorithmName.SHA256));

    public void Dispose()
    {
        pairing.Dispose();
        peer.Dispose();
    }

    [Fact]
    public async Task TheOwnerGetsInWhileAStrangerHoldsAnIdleConnection()
    {
        await using var server = new ProbeServer(TextWriter.Null, 0, pairing);
        using var stranger = await Open(server.Port);

        await AssertOwnerGetsIn(server.Port);
    }

    [Fact]
    public async Task StrangersCannotKeepMoreThanAFewConnectionsOrKeepTheOwnerOut()
    {
        await using var server = new ProbeServer(TextWriter.Null, 0, pairing);
        var strangers = new List<TcpClient>();
        try
        {
            for (int i = 0; i < 24; i++) strangers.Add(await Open(server.Port));

            await AssertOwnerGetsIn(server.Port);

            var closed = await Task.WhenAll(strangers.Select(stranger => IsClosed(stranger.GetStream())));
            Assert.InRange(closed.Count(value => !value), 0, 8);
        }
        finally
        {
            foreach (var stranger in strangers) stranger.Dispose();
        }
    }

    [Fact]
    public void ANewPeerReplacesTheOldestConnectionOfTheBusiestAddress()
    {
        var owner = IPAddress.Parse("192.168.0.2");
        var stranger = IPAddress.Parse("192.168.0.3");

        Assert.Equal(1, ProbeServer.Victim([owner, stranger, stranger, stranger]));
        // Every program on the PC has the same address, so there the oldest goes.
        Assert.Equal(0, ProbeServer.Victim([IPAddress.Loopback, IPAddress.Loopback]));
    }

    [Fact]
    public async Task OnlyOnePairedSessionRunsAtATime()
    {
        await using var server = new ProbeServer(TextWriter.Null, 0, pairing);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var first = await Connect(server.Port, peer, deadline.Token);
        Assert.Equal("heartbeat_ack", await Exchange(first, "heartbeat", deadline.Token));

        var second = Task.Run(async () =>
        {
            using var tls = await Connect(server.Port, peer, deadline.Token);
            return await Exchange(tls, "heartbeat", deadline.Token);
        });
        await Task.Delay(TimeSpan.FromSeconds(1));
        Assert.False(second.IsCompleted);

        await first.DisposeAsync();
        Assert.Equal("heartbeat_ack", await second);
    }

    [Fact]
    public async Task PlaintextOnThePairedPortGetsNoReply()
    {
        await using var server = new ProbeServer(TextWriter.Null, 0, pairing);
        using (var client = await Open(server.Port))
        {
            await client.GetStream().WriteAsync(Frame(Message("hello")));

            string received = Encoding.ASCII.GetString(await ReadToEnd(client.GetStream()));

            Assert.DoesNotContain("hello_ack", received, StringComparison.Ordinal);
        }
        await AssertOwnerGetsIn(server.Port);
    }

#pragma warning disable SYSLIB0039 // The point is that the old version is refused.
    [Theory]
    [InlineData(SslProtocols.Tls11)]
    [InlineData(SslProtocols.Tls13)]
    public async Task AnotherTlsVersionGetsNoSessionEvenWithTheRightCertificate(SslProtocols protocols)
    {
        await using var server = new ProbeServer(TextWriter.Null, 0, pairing);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            using var tls = await Connect(server.Port, peer, deadline.Token, protocols);
            await Exchange(tls, "hello", deadline.Token);
        });
        Assert.False(deadline.IsCancellationRequested);
    }
#pragma warning restore SYSLIB0039

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1025)]
    [InlineData(int.MaxValue)]
    public async Task APairedSessionClosesOnAFrameSizeOutsideTheLimit(int length)
    {
        await using var server = new ProbeServer(TextWriter.Null, 0, pairing);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var tls = await Connect(server.Port, peer, deadline.Token);
        Assert.Equal("heartbeat_ack", await Exchange(tls, "heartbeat", deadline.Token));
        var header = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(header, length);

        await tls.WriteAsync(header, deadline.Token);

        // The session would otherwise wait 15 s for the body.
        Assert.True(await IsClosed(tls, TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void NestedJsonIsRefused()
    {
        string id = Guid.NewGuid().ToString();
        foreach (string message in new[]
        {
            $$"""{"version":1,"type":"heartbeat","requestId":["{{id}}"]}""",
            "{\"version\":1,\"type\":\"heartbeat\",\"requestId\":\"" + id + "\",\"extra\":{\"a\":1}}",
            """{"version":1,"type":"heartbeat","requestId":""" + new string('[', 500) + new string(']', 500) + "}"
        })
        {
            Assert.Null(new ProbeProtocol().Respond(Encoding.UTF8.GetBytes(message), authenticated: true,
                session: new HostSnapshot(false, 1)));
        }
    }

    [Fact]
    public async Task TheUnpairedDiagnosticCannotReachAnyAction()
    {
        var actions = ActionRegistry.CreateDemo();
        Assert.True(actions.SetAllowed("counter.increment", true));
        using var log = new StringWriter();
        await using (var server = new ProbeServer(log, 0, actions: actions))
        {
            foreach (var message in new[]
            {
                JsonSerializer.SerializeToUtf8Bytes(new
                {
                    version = 1, type = "execute", requestId = Guid.NewGuid(), actionId = "counter.increment"
                }),
                Message("heartbeat"), Message("actions"), Message("git_status"), Message("tasks_list")
            })
            {
                using var client = await Open(server.Port);
                await client.GetStream().WriteAsync(Frame(message));

                Assert.Empty(await ReadToEnd(client.GetStream()));
            }
        }
        // The counter has not moved before this first local run.
        Assert.Equal(1L, actions.TryRun("counter.increment")?.CounterValue);
    }

    private async Task AssertOwnerGetsIn(int port)
    {
        // The tablet gives up after 6 s without a reply.
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var tls = await Connect(port, peer, deadline.Token);
        Assert.Equal("hello_ack", await Exchange(tls, "hello", deadline.Token));
    }

    private static X509Certificate2 NewCertificate()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=Security fixture", rsa, HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        var now = DateTimeOffset.UtcNow;
        using var generated = request.CreateSelfSigned(now.AddDays(-1), now.AddDays(1));
        // Schannel needs credentials backed by a Windows key container.
        return X509CertificateLoader.LoadPkcs12(generated.Export(X509ContentType.Pfx), (string?)null);
    }

    private static async Task<TcpClient> Open(int port)
    {
        var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port);
        return client;
    }

    private async Task<SslStream> Connect(int port, X509Certificate2 certificate, CancellationToken stop,
        SslProtocols protocols = SslProtocols.Tls12)
    {
        var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port, stop);
        var tls = new SslStream(client.GetStream(), false);
        await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
        {
            TargetHost = "localhost",
            EnabledSslProtocols = protocols,
            AllowTlsResume = false,
            ClientCertificates = new X509CertificateCollection { certificate },
            RemoteCertificateValidationCallback = (_, remote, _, _) =>
                remote?.GetCertHashString(HashAlgorithmName.SHA256) == pairing.HostPin
        }, stop);
        return tls;
    }

    private static byte[] Message(string type) =>
        JsonSerializer.SerializeToUtf8Bytes(new { version = 1, type, requestId = Guid.NewGuid() });

    private static byte[] Frame(byte[] body)
    {
        var frame = new byte[4 + body.Length];
        BinaryPrimitives.WriteInt32BigEndian(frame, body.Length);
        body.CopyTo(frame, 4);
        return frame;
    }

    private static async Task<string?> Exchange(Stream stream, string type, CancellationToken stop)
    {
        await stream.WriteAsync(Frame(Message(type)), stop);
        var header = new byte[4];
        await stream.ReadExactlyAsync(header, stop);
        var body = new byte[BinaryPrimitives.ReadInt32BigEndian(header)];
        await stream.ReadExactlyAsync(body, stop);
        using var reply = JsonDocument.Parse(body);
        return reply.RootElement.GetProperty("type").GetString();
    }

    private static async Task<byte[]> ReadToEnd(Stream stream)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var received = new MemoryStream();
        try
        {
            await stream.CopyToAsync(received, deadline.Token);
        }
        catch (IOException)
        {
            // A reset closes the connection too.
        }
        return received.ToArray();
    }

    private static async Task<bool> IsClosed(Stream stream, TimeSpan? wait = null)
    {
        using var deadline = new CancellationTokenSource(wait ?? TimeSpan.FromSeconds(1));
        try
        {
            return await stream.ReadAsync(new byte[1], deadline.Token) == 0;
        }
        catch (IOException)
        {
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }
}
