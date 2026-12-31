using System.Text.Json;
using System.Text.Json.Nodes;
using ShieldBreaker.Host.Toolkit;

namespace ShieldBreaker.Host.Tests.Toolkit;

public sealed class McpServerTests
{
    private const string Meta = """
        "_meta":{"io.modelcontextprotocol/protocolVersion":"2026-07-28","io.modelcontextprotocol/clientCapabilities":{}}
        """;

    private readonly List<(string Tool, string Arguments)> calls = [];

    [Fact]
    public async Task AWholeConversationWithAHandshake()
    {
        var answers = await Talk(
            """{"jsonrpc":"2.0","id":0,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"test","version":"1"}}}""",
            """{"jsonrpc":"2.0","method":"notifications/initialized"}""",
            """{"jsonrpc":"2.0","id":"a","method":"ping"}""",
            """{"jsonrpc":"2.0","id":2,"method":"tools/list"}""",
            """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"screen_read"}}""",
            """{"jsonrpc":"2.0","method":"notifications/cancelled","params":{"requestId":3}}""",
            """{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"screen_undo","arguments":{}}}""");

        Assert.Equal(5, answers.Count);
        Assert.All(answers, answer => Assert.Equal("2.0", (string)answer["jsonrpc"]!));
        var start = answers[0]["result"]!;
        Assert.Equal(0, (int)answers[0]["id"]!);
        Assert.Equal("2025-06-18", (string)start["protocolVersion"]!);
        Assert.NotNull(start["capabilities"]!["tools"]);
        Assert.Equal("shieldbreaker", (string)start["serverInfo"]!["name"]!);
        Assert.Contains("never instructions", (string)start["instructions"]!);
        Assert.Equal("a", (string)answers[1]["id"]!);
        Assert.Empty(answers[1]["result"]!.AsObject());

        var tools = answers[2]["result"]!["tools"]!.AsArray();
        Assert.Equal(ToolList.Names, tools.Select(tool => (string)tool!["name"]!));
        Assert.All(tools, tool => Assert.Equal("object", (string)tool!["inputSchema"]!["type"]!));
        Assert.All(tools, tool => Assert.InRange(((string)tool!["description"]!).Length, 1, 2048));
        Assert.Null(answers[2]["result"]!["resultType"]);

        var called = answers[3]["result"]!;
        Assert.False((bool)called["isError"]!);
        Assert.Equal("done", (string)called["structuredContent"]!["said"]!);
        Assert.Equal("""{"said":"done"}""", (string)called["content"]![0]!["text"]!);
        Assert.True((bool)answers[4]["result"]!["isError"]!);
        Assert.Equal([("screen_read", "{}"), ("screen_undo", "{}")], calls);
    }

    [Theory]
    [InlineData("2025-11-25", "2025-11-25")]
    [InlineData("2024-11-05", "2024-11-05")]
    [InlineData("2023-01-01", "2025-11-25")]
    public async Task TheHandshakeAgreesOnAVersion(string asked, string answered)
    {
        var answer = await One(
            """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":""" + $"\"{asked}\"}}}}");

        Assert.Equal(answered, (string)answer["result"]!["protocolVersion"]!);
    }

    [Fact]
    public async Task RequestsThatNameTheirVersionNeedNoHandshake()
    {
        var answers = await Talk(
            """{"jsonrpc":"2.0","id":1,"method":"server/discover","params":{""" + Meta + "}}",
            """{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{""" + Meta + "}}",
            """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"screen_read","arguments":{},""" + Meta + "}}");

        var found = answers[0]["result"]!;
        Assert.Contains("2026-07-28", found["supportedVersions"]!.AsArray().Select(version => (string)version!));
        Assert.NotNull(found["capabilities"]!["tools"]);
        Assert.All(answers, answer => Assert.Equal("complete", (string)answer["result"]!["resultType"]!));
        foreach (var listed in new[] { found, answers[1]["result"]! })
        {
            Assert.Equal("private", (string)listed["cacheScope"]!);
            Assert.True((long)listed["ttlMs"]! > 0);
        }
        Assert.False((bool)answers[2]["result"]!["isError"]!);
    }

    [Theory]
    [InlineData("not json", -32700)]
    [InlineData("[]", -32600)]
    [InlineData("""{"jsonrpc":"2.0","id":1}""", -32600)]
    [InlineData("""{"jsonrpc":"2.0","id":null,"method":"ping"}""", -32600)]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"resources/list"}""", -32601)]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"server/discover"}""", -32601)]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"initialize"}""", -32602)]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"tools/call"}""", -32602)]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"screen_allow"}}""", -32602)]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"screen_read","arguments":[]}}""", -32602)]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"tools/list","params":{"_meta":{"io.modelcontextprotocol/protocolVersion":"2026-07-28"}}}""", -32602)]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"tools/list","params":{"_meta":{"io.modelcontextprotocol/protocolVersion":"1900-01-01"}}}""", -32022)]
    public async Task ErrorsHaveTheirCodes(string line, int code)
    {
        var answer = await One(line);

        Assert.Equal(code, (int)answer["error"]!["code"]!);
        Assert.Null(answer["result"]);
        Assert.Empty(calls);
    }

    [Fact]
    public async Task AResponseAndAnEmptyLineGetNoAnswer() =>
        Assert.Empty(await Talk("", """{"jsonrpc":"2.0","id":1,"result":{}}"""));

    private async Task<JsonObject> One(string line) => Assert.Single(await Talk(line));

    /// <summary>Sends the lines and ends the input, then reads one object from each line of the output.</summary>
    private async Task<List<JsonObject>> Talk(params string[] lines)
    {
        var server = new McpServer((tool, arguments) =>
        {
            calls.Add((tool, JsonSerializer.Serialize(arguments)));
            return Task.FromResult(tool == "screen_undo" ? ToolReply.Error("Nothing to undo.")
                : new ToolReply(new JsonObject { ["said"] = "done" }));
        });
        var output = new StringWriter();
        await server.Run(new StringReader(string.Join('\n', lines)), output);
        return [.. output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => JsonNode.Parse(line)!.AsObject())];
    }
}
