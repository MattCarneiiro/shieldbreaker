using System.Buffers.Binary;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

namespace ShieldBreaker.Host.Tests;

public class PairingTests
{
    private static X509Certificate2 NewCertificate(bool expired = false)
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=USB fixture", rsa, HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        var now = DateTimeOffset.UtcNow;
        using var generated = request.CreateSelfSigned(now.AddDays(-2), now.AddDays(expired ? -1 : 1));
        // Schannel needs credentials backed by a Windows key container.
        return X509CertificateLoader.LoadPkcs12(generated.Export(X509ContentType.Pfx), (string?)null);
    }

    [Fact]
    public void RejectsMissingMalformedAndExpiredCredentials()
    {
        using var expired = NewCertificate(true);
        using var pairing = new Pairing(NewCertificate(), expired.GetCertHashString(HashAlgorithmName.SHA256));
        Assert.False(pairing.Accepts(null));
        Assert.False(pairing.Accepts(expired));
        Assert.False(Pairing.ValidPin(new string('Z', 64)));
        Assert.False(Pairing.ValidPin(new string('A', 63)));
    }

    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public async Task PersistsOnePeerAndRequiresBothCertificatesAcrossConnections()
    {
        if (!OperatingSystem.IsWindows()) return;
        var directory = Directory.CreateTempSubdirectory("sb-pairing-");
        var store = new PairingStore(directory.FullName);
        try
        {
            using var peer = NewCertificate();
            using var stranger = NewCertificate();
            var pin = peer.GetCertHashString(HashAlgorithmName.SHA256);
            Assert.Throws<InvalidDataException>(() => store.Enroll("bad"));
            string hostPin;
            using (var created = store.Enroll(pin)) hostPin = created.HostPin;
            using (var retry = store.Enroll(pin)) Assert.Equal(hostPin, retry.HostPin);
            Assert.Throws<InvalidDataException>(() => store.Enroll(stranger.GetCertHashString(HashAlgorithmName.SHA256)));
            using var loaded = store.Load();
            Assert.Equal(hostPin, loaded.HostPin);
            using var log = new StringWriter();
            await using (var server = new ProbeServer(log, 0, loaded))
            {
                Assert.False(await Verify(server.Port, null, hostPin));
                Assert.False(await Verify(server.Port, stranger, hostPin));
                Assert.False(await Verify(server.Port, peer, new string('0', 64)));
                Assert.Equal(ConnectionState.WaitingUsb, server.State);
                Assert.True(await Verify(server.Port, peer, hostPin));
                Assert.True(await Verify(server.Port, peer, hostPin));
                Assert.Equal(ConnectionState.WaitingUsb, server.State);
            }
            Assert.Equal(2, log.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries).Length);
            Assert.DoesNotContain(pin, log.ToString());
        }
        finally
        {
            store.Forget();
            Assert.Throws<FileNotFoundException>(() => store.Load());
            directory.Delete();
        }
    }

    [Fact]
    public void OnlyAuthenticatedHeartbeatsCanExtendASession()
    {
        byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, name + ".json"));
        var protocol = new ProbeProtocol();
        var beat = Fixture("heartbeat");
        Assert.Null(protocol.Respond(beat));
        var reply = protocol.Respond(beat, authenticated: true);
        Assert.NotNull(reply);
        Assert.True(reply.KeepOpen);
        Assert.True(System.Text.Json.Nodes.JsonNode.DeepEquals(
            System.Text.Json.Nodes.JsonNode.Parse(Fixture("heartbeat_ack")),
            System.Text.Json.Nodes.JsonNode.Parse(reply.Body)));
        foreach (string type in new[] { "identify", "hello", "heartbeat_ack" })
            Assert.Null(protocol.Respond(Fixture(type), authenticated: true, inSession: true));
    }

    [Fact]
    public async Task DiagnosticsNeverAdvertiseAPairedSession()
    {
        var server = new ProbeServer(TextWriter.Null, 0);
        await using (server)
        {
            Assert.Equal(ConnectionState.UsbDiagnostic, server.State);
        }
        Assert.Equal(ConnectionState.Off, server.State);
    }

    [Fact]
    public async Task MultipleHeartbeatsShareOneSocketAndANewConnectionCanTakeOver()
    {
        using var peer = NewCertificate();
        using var pairing = new Pairing(NewCertificate(), peer.GetCertHashString(HashAlgorithmName.SHA256));
        using var log = new StringWriter();
        await using (var server = new ProbeServer(log, 0, pairing))
        {
            Assert.True(await Verify(server.Port, peer, pairing.HostPin, heartbeats: 3));
            await WaitForState(server, ConnectionState.WaitingUsb);
            Assert.True(await Verify(server.Port, peer, pairing.HostPin, heartbeats: 2));
        }
        Assert.Equal(2, log.ToString().Split("Paired session opened.").Length - 1);
        Assert.Equal(2, log.ToString().Split("Paired session closed.").Length - 1);
    }

    [Fact]
    public async Task RestartOnSamePortDuringAnActiveSession()
    {
        using var peer = NewCertificate();
        using var pairing = new Pairing(NewCertificate(), peer.GetCertHashString(HashAlgorithmName.SHA256));
        var server = new ProbeServer(TextWriter.Null, 0, pairing);
        int port = server.Port;
        var connected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var client = Verify(port, peer, pairing.HostPin, 1, () =>
        {
            connected.SetResult();
            return release.Task;
        });
        try
        {
            await using (server)
            {
                await connected.Task.WaitAsync(TimeSpan.FromSeconds(10));
                await WaitForState(server, ConnectionState.ConnectedUsb);
            }
            Assert.Equal(ConnectionState.Off, server.State);
            await using var restarted = new ProbeServer(TextWriter.Null, port, pairing);
            Assert.Equal(ConnectionState.WaitingUsb, restarted.State);
            Assert.True(await Verify(port, peer, pairing.HostPin, 1));
        }
        finally
        {
            release.TrySetResult();
            await client;
        }
    }

    private static async Task WaitForState(ProbeServer server, ConnectionState expected)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        while (server.State != expected) await Task.Delay(10, deadline.Token);
    }

    private static async Task<bool> Verify(int port, X509Certificate2? cert, string expected, int heartbeats = 0,
        Func<Task>? afterReply = null)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, port, timeout.Token);
        using var tls = new SslStream(tcp.GetStream());
        try
        {
            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = "localhost",
                EnabledSslProtocols = SslProtocols.Tls12,
                AllowTlsResume = false,
                ClientCertificates = cert is null ? null : new X509CertificateCollection { cert },
                RemoteCertificateValidationCallback = (_, remote, _, _) =>
                    remote?.GetCertHashString(HashAlgorithmName.SHA256) == expected
            }, timeout.Token);
            var type = heartbeats == 0 ? "hello" : "heartbeat";
            for (int i = 0; i < Math.Max(1, heartbeats); i++)
            {
                var id = Guid.NewGuid();
                var message = JsonSerializer.SerializeToUtf8Bytes(new { version = 1, type, requestId = id });
                var header = new byte[4];
                BinaryPrimitives.WriteInt32BigEndian(header, message.Length);
                await tls.WriteAsync(header, timeout.Token);
                await tls.WriteAsync(message, timeout.Token);
                await tls.ReadExactlyAsync(header, timeout.Token);
                var size = BinaryPrimitives.ReadInt32BigEndian(header);
                Assert.InRange(size, 1, 1024);
                var body = new byte[size];
                await tls.ReadExactlyAsync(body, timeout.Token);
                using var ack = JsonDocument.Parse(body);
                if (!tls.IsMutuallyAuthenticated || ack.RootElement.GetProperty("requestId").GetGuid() != id
                    || ack.RootElement.GetProperty("type").GetString() != type + "_ack") return false;
                if (afterReply is not null) await afterReply().WaitAsync(timeout.Token);
            }
            return true;
        }
        catch (Exception error) when (error is IOException or AuthenticationException)
        {
            return false;
        }
    }
}
