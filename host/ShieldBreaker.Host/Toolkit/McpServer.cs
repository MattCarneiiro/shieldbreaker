using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ShieldBreaker.Host.Toolkit;

/// <summary>What a tool gives back: a JSON object, and whether it says why the tool did not work.</summary>
internal sealed record ToolReply(JsonObject Content, bool IsError = false)
{
    internal static ToolReply Error(string sentence) => new(new JsonObject { ["error"] = sentence }, IsError: true);
}

/// <summary>
/// A server of the Model Context Protocol with tools only, over lines of JSON. It serves clients of the revision
/// 2026-07-28, which name the version in each request, and older clients, which start with initialize.
/// </summary>
internal sealed class McpServer(Func<string, JsonElement, Task<ToolReply>> call)
{
    internal const string Current = "2026-07-28";
    private static readonly string[] Handshake = ["2025-11-25", "2025-06-18", "2024-11-05"];
    private const string VersionKey = "io.modelcontextprotocol/protocolVersion";
    private const string CapabilitiesKey = "io.modelcontextprotocol/clientCapabilities";
    private const int ParseError = -32700, InvalidRequest = -32600, MethodNotFound = -32601, InvalidParams = -32602;
    private const int UnsupportedVersion = -32022;

    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Answers until the input ends, which is how a client stops the server.</summary>
    internal async Task Run(TextReader input, TextWriter output)
    {
        while (await input.ReadLineAsync().ConfigureAwait(false) is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (await Answer(line).ConfigureAwait(false) is not { } answer) continue;
            await output.WriteAsync(answer.ToJsonString(Json) + "\n").ConfigureAwait(false);
            await output.FlushAsync().ConfigureAwait(false);
        }
    }

    private async Task<JsonObject?> Answer(string line)
    {
        JsonNode? id = null;
        try
        {
            using var document = JsonDocument.Parse(line);
            var message = document.RootElement;
            if (message.ValueKind != JsonValueKind.Object) return Error(null, InvalidRequest, "Invalid request");
            bool asked = message.TryGetProperty("id", out var given);
            if (!message.TryGetProperty("method", out var method) || method.ValueKind != JsonValueKind.String)
            {
                // A response of a client is not answered.
                return message.TryGetProperty("result", out _) || message.TryGetProperty("error", out _)
                    ? null : Error(null, InvalidRequest, "Invalid request");
            }
            // A notification gets no answer.
            if (!asked) return null;
            if (given.ValueKind is not (JsonValueKind.String or JsonValueKind.Number))
                return Error(null, InvalidRequest, "Invalid request");
            id = JsonValue.Create(given.Clone())!;

            JsonElement parameters = default, meta = default, version = default;
            bool modern = message.TryGetProperty("params", out parameters) && parameters.ValueKind == JsonValueKind.Object
                && parameters.TryGetProperty("_meta", out meta) && meta.ValueKind == JsonValueKind.Object
                && meta.TryGetProperty(VersionKey, out version);
            if (modern)
            {
                if (version.ValueKind != JsonValueKind.String) return Error(id, InvalidParams, "Invalid params");
                if (version.GetString() != Current)
                {
                    return Error(id, UnsupportedVersion, "Unsupported protocol version", new JsonObject
                    {
                        ["supported"] = Versions(), ["requested"] = version.GetString()
                    });
                }
                if (!meta.TryGetProperty(CapabilitiesKey, out var capabilities)
                    || capabilities.ValueKind != JsonValueKind.Object)
                {
                    return Error(id, InvalidParams, $"Missing {CapabilitiesKey} in _meta");
                }
            }

            switch (method.GetString())
            {
                case "initialize" when !modern:
                    return Initialize(id, parameters);
                case "ping":
                    return Result(id, [], modern);
                case "server/discover" when modern:
                    return Result(id, Cached(new JsonObject
                    {
                        ["supportedVersions"] = Versions(), ["capabilities"] = Capabilities(),
                        ["instructions"] = ToolList.Instructions
                    }), modern);
                case "tools/list":
                    var tools = new JsonObject { ["tools"] = ToolList.Create() };
                    return Result(id, modern ? Cached(tools) : tools, modern);
                case "tools/call":
                    return await CallTool(id, parameters, modern).ConfigureAwait(false);
                default:
                    return Error(id, MethodNotFound, "Method not found");
            }
        }
        catch (JsonException)
        {
            return Error(null, ParseError, "Parse error");
        }
        catch (InvalidOperationException)
        {
            // A text of the message is not valid Unicode.
            return Error(id, InvalidRequest, "Invalid request");
        }
    }

    private static JsonObject Initialize(JsonNode id, JsonElement parameters)
    {
        if (parameters.ValueKind != JsonValueKind.Object || !parameters.TryGetProperty("protocolVersion", out var asked)
            || asked.ValueKind != JsonValueKind.String)
        {
            return Error(id, InvalidParams, "Missing protocolVersion");
        }
        string version = Handshake.Contains(asked.GetString()) ? asked.GetString()! : Handshake[0];
        return Result(id, new JsonObject
        {
            ["protocolVersion"] = version, ["capabilities"] = Capabilities(), ["serverInfo"] = ServerInfo(),
            ["instructions"] = ToolList.Instructions
        }, modern: false);
    }

    private async Task<JsonObject> CallTool(JsonNode id, JsonElement parameters, bool modern)
    {
        if (parameters.ValueKind != JsonValueKind.Object || !parameters.TryGetProperty("name", out var name)
            || name.ValueKind != JsonValueKind.String)
        {
            return Error(id, InvalidParams, "Missing tool name");
        }
        string tool = name.GetString()!;
        if (!ToolList.Names.Contains(tool)) return Error(id, InvalidParams, $"Unknown tool: {tool}");
        JsonElement arguments;
        if (!parameters.TryGetProperty("arguments", out arguments))
        {
            using var none = JsonDocument.Parse("{}");
            arguments = none.RootElement.Clone();
        }
        if (arguments.ValueKind != JsonValueKind.Object) return Error(id, InvalidParams, "arguments must be an object");
        var reply = await call(tool, arguments).ConfigureAwait(false);
        return Result(id, new JsonObject
        {
            // The text is for clients that don't read structured content.
            ["content"] = new JsonArray((JsonNode)new JsonObject
            {
                ["type"] = "text", ["text"] = reply.Content.ToJsonString(Json)
            }),
            ["structuredContent"] = reply.Content,
            ["isError"] = reply.IsError
        }, modern);
    }

    private static JsonArray Versions() =>
        new([.. new[] { Current }.Concat(Handshake).Select(version => (JsonNode?)JsonValue.Create(version))]);

    private static JsonObject Capabilities() => new() { ["tools"] = new JsonObject() };

    private static JsonObject ServerInfo() => new()
    {
        ["name"] = "shieldbreaker",
        ["version"] = typeof(McpServer).Assembly.GetName().Version?.ToString(3) ?? "0.0.0"
    };

    // The tools only change with the program.
    private static JsonObject Cached(JsonObject result)
    {
        result["ttlMs"] = 3_600_000;
        result["cacheScope"] = "private";
        return result;
    }

    private static JsonObject Result(JsonNode id, JsonObject result, bool modern)
    {
        if (modern)
        {
            result["resultType"] = "complete";
            result["_meta"] = new JsonObject { ["io.modelcontextprotocol/serverInfo"] = ServerInfo() };
        }
        return new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result };
    }

    private static JsonObject Error(JsonNode? id, int code, string message, JsonObject? data = null)
    {
        var error = new JsonObject { ["code"] = code, ["message"] = message };
        if (data is not null) error["data"] = data;
        return new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = error };
    }
}
