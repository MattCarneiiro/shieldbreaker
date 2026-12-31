using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;

namespace ShieldBreaker.Host.Tests;

public class UsbProbeTests
{
    [Fact]
    public async Task RepliesToFragmentedProbesAndPreservesEachId()
    {
        await using var server = new ProbeServer(TextWriter.Null, 0);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        foreach (var id in new[] { Guid.NewGuid(), Guid.NewGuid() })
        {
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
            var stream = client.GetStream();
            var body = Encoding.UTF8.GetBytes($$"""{"type":"hello","requestId":"{{id}}","version":1}""");
            byte[] header = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(header, body.Length);
            await stream.WriteAsync(header[..1], timeout.Token);
            await stream.WriteAsync(header[1..], timeout.Token);
            await stream.WriteAsync(body[..10], timeout.Token);
            await stream.WriteAsync(body[10..], timeout.Token);
            await stream.ReadExactlyAsync(header, timeout.Token);
            int length = BinaryPrimitives.ReadInt32BigEndian(header);
            Assert.InRange(length, 1, 1024);
            var response = new byte[length];
            await stream.ReadExactlyAsync(response, timeout.Token);
            var expected = JsonNode.Parse(Fixture("hello_ack"))!;
            expected["requestId"] = id.ToString();
            Assert.True(JsonNode.DeepEquals(expected, JsonNode.Parse(response)));
            Assert.Equal(0, await stream.ReadAsync(header, timeout.Token));
        }
    }

    [Fact]
    public async Task AnswersInOnePiece()
    {
        await using var server = new ProbeServer(TextWriter.Null, 0);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        // Several times, because two pieces can arrive together by chance.
        for (int round = 0; round < 20; round++)
        {
            using var client = new TcpClient { NoDelay = true };
            await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
            var stream = client.GetStream();
            var body = Encoding.UTF8.GetBytes(Fixture("hello"));
            var frame = new byte[4 + body.Length];
            BinaryPrimitives.WriteInt32BigEndian(frame, body.Length);
            body.CopyTo(frame, 4);
            await stream.WriteAsync(frame, timeout.Token);
            var answer = new byte[2048];
            int read = await stream.ReadAsync(answer, timeout.Token);
            Assert.Equal(4 + BinaryPrimitives.ReadInt32BigEndian(answer), read);
        }
    }

    [Fact]
    public async Task RejectsConsoleInputAndSurvivesAnInterruptedRequest()
    {
        using var output = new StringWriter();
        await using var server = new ProbeServer(output, 0);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using (var partial = new TcpClient())
        {
            await partial.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
            await partial.GetStream().WriteAsync(new byte[] { 0, 0, 0, 100, 123 }, timeout.Token);
        }
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        var stream = client.GetStream();
        await stream.WriteAsync("host"u8.ToArray(), timeout.Token);
        Assert.Equal(0, await stream.ReadAsync(new byte[1], timeout.Token));
        Assert.Empty(output.ToString());
    }

    private static string Fixture(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, name + ".json"));

    [Fact]
    public void MatchesSharedContractExamples()
    {
        var reply = new ProbeProtocol().Respond(Encoding.UTF8.GetBytes(Fixture("hello")));
        Assert.NotNull(reply);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Fixture("hello_ack")), JsonNode.Parse(reply.Body)));
    }

    [Fact]
    public void RejectsInvalidEnvelopes()
    {
        const string id = "e18c4aa5-b577-4e78-9fb7-3b68516a60b6";
        var hello = Fixture("hello").Trim();
        string[] invalid = [
            hello.Replace("1,", "2,"), hello.Replace("1,", "\"1\","), hello.Replace("1,", "1.0,"),
            hello.Replace("hello", "host.exit"), Fixture("hello_ack"),
            hello.Replace(id, id.ToUpperInvariant()), hello.Replace(id, "invalid"),
            hello.Replace("-4e78", "-1e78"), hello.Replace("-9fb7", "-cfb7"),
            hello.Replace(id, @"\uD800"), hello + hello, hello[..^1], "[]", "null", "{}",
            """{"type":"hello","version":1}""",
            """{"version":1,""" + hello[1..], """{"\u0074ype":"hello",""" + hello[1..],
            """{"extra":true,""" + hello[1..], "/* comment */" + hello, "\uFEFF" + hello
        ];
        foreach (var message in invalid)
        {
            Assert.Null(new ProbeProtocol().Respond(Encoding.UTF8.GetBytes(message)));
        }
        var malformed = Encoding.UTF8.GetBytes(hello);
        malformed[hello.IndexOf(id, StringComparison.Ordinal)] = 0xff;
        Assert.Null(new ProbeProtocol().Respond(malformed));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1025)]
    [InlineData(int.MaxValue)]
    public async Task RejectsInvalidLengthsWithoutWaitingForBody(int length)
    {
        await using var server = new ProbeServer(TextWriter.Null, 0);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        var header = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(header, length);
        var stream = client.GetStream();
        await stream.WriteAsync(header, timeout.Token);
        Assert.Equal(0, await stream.ReadAsync(header, timeout.Token));
    }

    [Fact]
    public async Task ShutdownCancelsPendingReadAndReleasesPort()
    {
        var server = new ProbeServer(TextWriter.Null, 0);
        int port = server.Port;
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port);
        await server.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2));
        await using var next = new ProbeServer(TextWriter.Null, port);
    }
}
