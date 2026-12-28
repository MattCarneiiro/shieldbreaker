using System.Buffers.Binary;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json.Nodes;

namespace ShieldBreaker.Host.Tests.Integration;

/// <summary>The paired client of the tests: mutual TLS and frames of a four-byte length with one JSON object.</summary>
internal sealed class Tablet : IDisposable
{
    private readonly TcpClient tcp;
    private readonly SslStream tls;

    private Tablet(TcpClient tcp, SslStream tls)
    {
        this.tcp = tcp;
        this.tls = tls;
    }

    internal static async Task<Tablet> Connect(int port, X509Certificate2 certificate, string hostPin)
    {
        using var limit = new CancellationTokenSource(HostFixture.Limit);
        var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, port, limit.Token);
        var tls = new SslStream(tcp.GetStream());
        await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
        {
            TargetHost = "localhost",
            EnabledSslProtocols = SslProtocols.Tls12,
            AllowTlsResume = false,
            ClientCertificates = [certificate],
            RemoteCertificateValidationCallback = (_, remote, _, _) =>
                remote?.GetCertHashString(HashAlgorithmName.SHA256) == hostPin
        }, limit.Token);
        return new(tcp, tls);
    }

    /// <summary>Sends one frame and reads one. Null when the Host closed the connection instead.</summary>
    internal async Task<JsonNode?> Exchange(byte[] body)
    {
        using var limit = new CancellationTokenSource(HostFixture.Limit);
        try
        {
            var header = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(header, body.Length);
            await tls.WriteAsync((byte[])[.. header, .. body], limit.Token);
            await tls.ReadExactlyAsync(header, limit.Token);
            int size = BinaryPrimitives.ReadInt32BigEndian(header);
            Assert.InRange(size, 1, DevRequests.ReplyLimit);
            var reply = new byte[size];
            await tls.ReadExactlyAsync(reply, limit.Token);
            return JsonNode.Parse(reply);
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>Sends a message that the Host must answer and checks that the reply belongs to it.</summary>
    internal async Task<JsonNode> Send(JsonNode message)
    {
        var reply = await Exchange(Encoding.UTF8.GetBytes(message.ToJsonString()));
        Assert.True(reply is not null, $"The Host closed the connection for {message.ToJsonString()}.");
        Assert.Equal(message["type"]!.GetValue<string>() + "_ack", reply["type"]!.GetValue<string>());
        Assert.Equal(message["requestId"]!.GetValue<string>(), reply["requestId"]!.GetValue<string>());
        return reply;
    }

    internal Task<JsonNode> Request(string type, params (string Name, string? Value)[] fields)
    {
        var message = new JsonObject { ["version"] = 1, ["type"] = type, ["requestId"] = Guid.NewGuid().ToString() };
        foreach (var (name, value) in fields) message[name] = value;
        return Send(message);
    }

    public void Dispose()
    {
        tls.Dispose();
        tcp.Dispose();
    }
}
