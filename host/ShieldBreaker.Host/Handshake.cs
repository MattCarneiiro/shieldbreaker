using System.Text.Json;

namespace ShieldBreaker.Host;

internal static class Handshake
{
    internal const int MaxBytes = 1024;
    private static readonly JsonDocumentOptions Options = new()
    {
        AllowDuplicateProperties = false,
        MaxDepth = 1
    };

    internal static byte[]? Acknowledge(ReadOnlyMemory<byte> message)
    {
        if (message.Length is < 1 or > MaxBytes) return null;
        try
        {
            using var document = JsonDocument.Parse(message, Options);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                root.EnumerateObject().Count() != 3 ||
                !root.TryGetProperty("version", out var version) ||
                version.ValueKind != JsonValueKind.Number || version.GetRawText() != "1" ||
                !root.TryGetProperty("type", out var type) ||
                type.ValueKind != JsonValueKind.String || !type.ValueEquals("hello") ||
                !root.TryGetProperty("requestId", out var id) ||
                id.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            var requestId = id.GetString();
            if (requestId is null || !Guid.TryParseExact(requestId, "D", out var guid) ||
                guid.ToString("D") != requestId || guid.Version != 4 ||
                requestId[19] is not ('8' or '9' or 'a' or 'b'))
            {
                return null;
            }

            return JsonSerializer.SerializeToUtf8Bytes(new { version = 1, type = "hello_ack", requestId });
        }
        catch (JsonException)
        {
            return null;
        }
        catch (InvalidOperationException)
        {
            // Decoding a JSON string can fail on invalid UTF-8 or unpaired surrogates.
            return null;
        }
    }
}
