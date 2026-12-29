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
            using (var marked = store.Enroll("\uFEFF" + pin)) Assert.Equal(hostPin, marked.HostPin);
            Assert.Throws<InvalidDataException>(() => store.Enroll("\uFEFF\uFEFF" + pin));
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
    public void OnlyAuthenticatedHeartbeatsCanOpenASession()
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
            Assert.Null(protocol.Respond(Fixture(type), authenticated: true, session: new HostSnapshot(false, 42)));
    }

    [Fact]
    public void StateRequiresAnAuthenticatedSessionAndCannotWriteHostFields()
    {
        var protocol = new ProbeProtocol();
        byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, name + ".json"));
        var request = Fixture("state");
        var snapshot = new HostSnapshot(false, 42);
        Assert.Null(protocol.Respond(request));
        Assert.Null(protocol.Respond(request, authenticated: true));
        Assert.Null(protocol.Respond(request, session: snapshot));
        Assert.Null(protocol.Respond(Fixture("state_ack"), authenticated: true, session: snapshot));
        var json = System.Text.Encoding.UTF8.GetString(request);
        foreach (var extra in new[] { "transport", "uptimeSeconds", "type", "action" })
        {
            var invalid = json.Replace("{", "{\"" + extra + "\":\"usb\",");
            Assert.Null(protocol.Respond(System.Text.Encoding.UTF8.GetBytes(invalid),
                authenticated: true, session: snapshot));
        }
        var reply = protocol.Respond(request, authenticated: true, session: snapshot);
        Assert.NotNull(reply);
        Assert.True(reply.KeepOpen);
        Assert.True(System.Text.Json.Nodes.JsonNode.DeepEquals(
            System.Text.Json.Nodes.JsonNode.Parse(Fixture("state_ack")),
            System.Text.Json.Nodes.JsonNode.Parse(reply.Body)));
        var wifi = protocol.Respond(request, false, true, new HostSnapshot(true, 0));
        Assert.NotNull(wifi);
        using var body = JsonDocument.Parse(wifi.Body);
        Assert.Equal("wifi", body.RootElement.GetProperty("transport").GetString());
        Assert.Equal(0, body.RootElement.GetProperty("uptimeSeconds").GetInt64());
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
    public async Task StateReadsTheSharedHostClockAndRefreshesOnANewSession()
    {
        using var peer = NewCertificate();
        using var pairing = new Pairing(NewCertificate(), peer.GetCertHashString(HashAlgorithmName.SHA256));
        var clock = new SessionClock();
        var runtime = new HostRuntime(clock);
        clock.Advance(42);
        using var log = new StringWriter();
        await using (var server = new ProbeServer(log, 0, pairing, runtime: runtime))
        {
            var samples = new List<long>();
            Assert.True(await Verify(server.Port, peer, pairing.HostPin, 3, () =>
            {
                if (samples.Count == 1) clock.Advance(5);
                return Task.CompletedTask;
            }, samples));
            Assert.Equal(new long[] { 42, 47 }, samples);
        }
        await using (var restarted = new ProbeServer(log, 0, pairing, runtime: new HostRuntime(clock)))
        {
            var samples = new List<long>();
            Assert.True(await Verify(restarted.Port, peer, pairing.HostPin, 2, samples: samples));
            Assert.Equal(0, Assert.Single(samples));
        }
        Assert.Equal(4, log.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries).Length);
    }

    private sealed class SessionClock : TimeProvider
    {
        private long seconds;
        public override long TimestampFrequency => 1;
        public override long GetTimestamp() => Interlocked.Read(ref seconds);
        public void Advance(long delta) => Interlocked.Add(ref seconds, delta);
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

    [Fact]
    public async Task ARepeatedRequestOnANewTlsConnectionCannotRunAgain()
    {
        using var peer = NewCertificate();
        using var pairing = new Pairing(NewCertificate(), peer.GetCertHashString(HashAlgorithmName.SHA256));
        var actions = ActionRegistry.CreateDemo();
        actions.SetAllowed("counter.increment", true);
        await using var server = new ProbeServer(TextWriter.Null, 0, pairing, actions: actions);
        var id = Guid.NewGuid();
        Assert.True(await Verify(server.Port, peer, pairing.HostPin, 2, execute: id, status: "executed"));
        Assert.True(await Verify(server.Port, peer, pairing.HostPin, 2, execute: id, status: "duplicate"));
        Assert.Equal(2L, actions.TryRun("counter.increment")?.CounterValue);
    }

    private static async Task WaitForState(ProbeServer server, ConnectionState expected)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        while (server.State != expected) await Task.Delay(10, deadline.Token);
    }

    private static async Task<bool> Verify(int port, X509Certificate2? cert, string expected, int heartbeats = 0,
        Func<Task>? afterReply = null, List<long>? samples = null, Guid? execute = null, string? status = null)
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
                if (i > 0 && samples is not null) type = "state";
                if (i > 0 && execute.HasValue) type = "execute";
                var id = type == "execute" ? execute!.Value : Guid.NewGuid();
                var message = type == "execute"
                    ? JsonSerializer.SerializeToUtf8Bytes(new { version = 1, type, requestId = id, actionId = "counter.increment" })
                    : JsonSerializer.SerializeToUtf8Bytes(new { version = 1, type, requestId = id });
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
                if (type == "execute") Assert.Equal(status, ack.RootElement.GetProperty("status").GetString());
                if (type == "state")
                {
                    Assert.Equal("usb", ack.RootElement.GetProperty("transport").GetString());
                    samples!.Add(ack.RootElement.GetProperty("uptimeSeconds").GetInt64());
                }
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
