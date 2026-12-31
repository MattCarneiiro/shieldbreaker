using System.Buffers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ShieldBreaker.Host.Toolkit;

/// <summary>
/// <c>ShieldBreaker.Host --toolkit</c>: the server that a client starts. It reads and writes nothing on the PC and
/// opens no port. It only passes each tool call to the running Windows program.
/// </summary>
internal static class ToolkitProcess
{
    internal const string Closed = "Open the ShieldBreaker program on this PC, then try again.";
    private static readonly TimeSpan ConnectLimit = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan AnswerLimit = TimeSpan.FromSeconds(20);

    /// <summary>The arguments after --toolkit. A test names its own pipe.</summary>
    internal static async Task<int> Run(string[] args)
    {
        string? pipe = args switch { [] => ScreenPipe.UserName, ["--pipe", var name] => name, _ => null };
        if (pipe is null)
        {
            Console.Error.WriteLine("Usage: ShieldBreaker.Host --toolkit");
            return 2;
        }
        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        using var input = new StreamReader(Console.OpenStandardInput(), utf8);
        await using var output = new StreamWriter(Console.OpenStandardOutput(), utf8);
        // Only the protocol may go to the standard output.
        Console.SetOut(Console.Error);
        try
        {
            await Serve(pipe).Run(input, output).ConfigureAwait(false);
        }
        catch (IOException)
        {
            Console.Error.WriteLine("The client is gone.");
        }
        return 0;
    }

    internal static McpServer Serve(string pipe) => new((tool, arguments) => Forward(pipe, tool, arguments));

    private static async Task<ToolReply> Forward(string pipe, string tool, JsonElement arguments)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("tool", tool);
            writer.WritePropertyName("arguments");
            arguments.WriteTo(writer);
            writer.WriteEndObject();
        }
        if (buffer.WrittenCount > ScreenPipe.MostBytes) return ToolReply.Error("The request is larger than 64 KB.");
        try
        {
            var answer = await ScreenPipe.Ask(pipe, buffer.WrittenSpan.ToArray(), ConnectLimit, AnswerLimit)
                .ConfigureAwait(false);
            var read = JsonNode.Parse(answer) as JsonObject;
            if (read?["result"] is JsonObject result)
            {
                read.Remove("result");
                return new(result);
            }
            return ToolReply.Error(read?["error"]?.GetValue<string>() ?? "The program sent no answer.");
        }
        catch (TimeoutException)
        {
            return ToolReply.Error(Closed);
        }
        catch (UnauthorizedAccessException)
        {
            return ToolReply.Error("The ShieldBreaker program runs as another Windows user or with other rights. " +
                "Run both in the same way.");
        }
        catch (Exception error) when (error is IOException or JsonException or InvalidOperationException)
        {
            return ToolReply.Error("The ShieldBreaker program did not answer. A change may still have happened, so " +
                "check with screen_read. " + Closed);
        }
    }
}
