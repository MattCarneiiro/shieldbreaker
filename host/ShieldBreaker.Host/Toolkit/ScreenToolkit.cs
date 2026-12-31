using System.Buffers;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ShieldBreaker.Host.Toolkit;

/// <summary>What the click on the notification did.</summary>
internal enum ToolkitUndo { Done, ChangedSince, StepGone }

/// <summary>
/// The four tools of the toolkit, run inside the Windows program. They reach the screen only through
/// <see cref="IScreenDesk"/>, so a change passes the same checks as one of the editor. Names from the PC only ever
/// go into fields of an answer, never into a sentence.
/// </summary>
internal sealed class ScreenToolkit(Func<IScreenDesk?> screen, Action<string> log)
{
    internal const string ChangedBy = "the toolkit";
    internal const int MostOptions = 50;
    internal const string NotRunning = "ShieldBreaker is open, but it can't use the screen now, as when another Host " +
        "runs on this PC. Its window says why.";

    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    // A change compares the screen before and after it, so two of them never overlap.
    private readonly Lock gate = new();
    private ScreenLayout? left;

    /// <summary>Raised after a tool changed the screen or a permission, with a short summary.</summary>
    internal event Action<string>? ChangedByToolkit;

    /// <summary>One request of the pipe. Null for bytes that are no request, which get no answer.</summary>
    internal byte[]? Answer(ReadOnlyMemory<byte> request)
    {
        try
        {
            using var document = JsonDocument.Parse(request);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("tool", out var tool)
                || tool.ValueKind != JsonValueKind.String || !root.TryGetProperty("arguments", out var arguments)
                || arguments.ValueKind != JsonValueKind.Object)
            {
                return null;
            }
            return Run(tool.GetString()!, arguments);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>
    /// Takes back the last change of the toolkit, for the notification. Nothing happens when the screen changed
    /// again since then, because the one step back would take away something else. The step is gone after a
    /// pairing or new settings, which put another screen object in place.
    /// </summary>
    internal ToolkitUndo UndoLast(string changedBy)
    {
        lock (gate)
        {
            if (screen() is not { } desk) return ToolkitUndo.StepGone;
            if (left is null || !Same(desk.Current, left)) return ToolkitUndo.ChangedSince;
            left = null;
            return desk.CanUndo && desk.Undo(changedBy) ? ToolkitUndo.Done : ToolkitUndo.StepGone;
        }
    }

    private byte[] Run(string tool, JsonElement arguments)
    {
        string? summary = null;
        try
        {
            JsonObject result;
            lock (gate)
            {
                if (screen() is not { } desk) return Failure(NotRunning);
                switch (tool)
                {
                    case "screen_read":
                        Only(arguments);
                        result = Read(desk);
                        break;
                    case "screen_options":
                        result = Find(desk, arguments);
                        break;
                    case "screen_write":
                        var next = Layout(arguments);
                        var before = Snapshot.Of(desk);
                        if (!Same(before.Screen, next) && desk.Save(next, ChangedBy) is { } refused) return Failure(refused);
                        (result, summary) = Compare(desk, before);
                        break;
                    case "screen_undo":
                        Only(arguments);
                        var earlier = Snapshot.Of(desk);
                        if (!desk.Undo(ChangedBy)) return Failure("There is no earlier screen to bring back.");
                        (result, summary) = Compare(desk, earlier);
                        break;
                    default:
                        return Failure("The Windows program does not know this tool. Use the toolkit of the same version.");
                }
                if (summary is not null) left = desk.Current;
            }
            if (summary is not null) ChangedByToolkit?.Invoke(summary);
            return Encode(new JsonObject { ["ok"] = true, ["result"] = result });
        }
        catch (ArgumentsException error)
        {
            return Failure(error.Message);
        }
        catch (Exception error)
        {
            // The program goes on whatever a tool met.
            log($"The toolkit could not do {tool}: {error.GetType().Name}.");
            return Failure("The Windows program could not do this. Its log says more. Check the screen with screen_read.");
        }
    }

    private static JsonObject Read(IScreenDesk desk)
    {
        var (options, ready) = desk.Options();
        var names = Names(options);
        var pages = new JsonArray();
        foreach (var page in desk.Current.Pages)
        {
            var pieces = new JsonArray();
            foreach (var piece in page.Pieces)
            {
                var entry = Piece(piece, names);
                entry["blocked"] = Array(desk.Blocked(piece.Id));
                pieces.Add((JsonNode)entry);
            }
            pages.Add((JsonNode)new JsonObject { ["name"] = page.Name, ["pieces"] = pieces });
        }
        return new JsonObject { ["pages"] = pages, ["canUndo"] = desk.CanUndo, ["programsReady"] = ready };
    }

    private static JsonObject Find(IScreenDesk desk, JsonElement arguments)
    {
        Only(arguments, "query", "offset");
        string query = arguments.TryGetProperty("query", out var text)
            ? text.ValueKind == JsonValueKind.String ? text.GetString()!
                : throw new ArgumentsException("query must be a text.")
            : "";
        int offset = 0;
        if (arguments.TryGetProperty("offset", out var from)
            && (from.ValueKind != JsonValueKind.Number || !from.TryGetInt32(out offset) || offset < 0))
        {
            throw new ArgumentsException("offset must be a whole number, 0 or more.");
        }
        var (options, ready) = desk.Options();
        var words = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var compare = CultureInfo.InvariantCulture.CompareInfo;
        var found = options.Where(option => words.All(word => compare.IndexOf($"{option.Name}\n{option.Group}\n{option.Id}",
            word, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0)).ToList();
        var list = new JsonArray();
        foreach (var option in found.Skip(offset).Take(MostOptions))
        {
            list.Add((JsonNode)new JsonObject
            {
                ["id"] = option.Id, ["name"] = option.Name, ["group"] = option.Group,
                ["permissions"] = Array(option.Permissions)
            });
        }
        return new JsonObject { ["options"] = list, ["total"] = found.Count, ["programsReady"] = ready };
    }

    /// <summary>The whole screen of screen_write. The limits and the known pieces are for the Host to check.</summary>
    private static ScreenLayout Layout(JsonElement arguments)
    {
        const string Shape = "Send pages as a list of { \"name\", \"pieces\": [ { \"id\", \"name\" (optional) } ] }.";
        Only(arguments, "pages");
        var pages = new List<ScreenPage>();
        foreach (var page in Items(arguments, "pages"))
        {
            Only(page, "name", "pieces");
            var pieces = new List<ScreenPiece>();
            foreach (var piece in Items(page, "pieces"))
            {
                Only(piece, "id", "name");
                string? name = piece.TryGetProperty("name", out var own) && own.ValueKind != JsonValueKind.Null
                    ? Text(piece, "name") : null;
                pieces.Add(new(Text(piece, "id"), name));
            }
            pages.Add(new(Text(page, "name"), pieces));
        }
        return new(pages);

        static IEnumerable<JsonElement> Items(JsonElement owner, string name) =>
            owner.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array
                ? list.EnumerateArray() : throw new ArgumentsException(Shape);

        static string Text(JsonElement owner, string name) =>
            owner.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()! : throw new ArgumentsException(Shape);
    }

    private static void Only(JsonElement value, params string[] names)
    {
        // A misspelt field would otherwise be dropped in silence, and the screen would not be what was asked for.
        if (value.ValueKind != JsonValueKind.Object || value.EnumerateObject().Any(field => !names.Contains(field.Name)))
        {
            throw new ArgumentsException(names.Length == 0 ? "This tool takes no arguments."
                : $"Only these fields are allowed here: {string.Join(", ", names)}.");
        }
    }

    /// <summary>The screen and the permissions of every piece that could be on it.</summary>
    private sealed record Snapshot(ScreenLayout Screen, IReadOnlyDictionary<string, bool> Allowed)
    {
        internal static Snapshot Of(IScreenDesk desk)
        {
            var allowed = new SortedDictionary<string, bool>(StringComparer.Ordinal);
            foreach (var option in desk.Options().Options)
            {
                // One piece for each permission is enough, and there are hundreds of programs.
                if (option.Permissions.All(allowed.ContainsKey)) continue;
                var blocked = desk.Blocked(option.Id);
                foreach (var permission in option.Permissions) allowed[permission] = !blocked.Contains(permission);
            }
            return new(desk.Current, allowed);
        }
    }

    /// <summary>The answer of a change, and its summary when something did change.</summary>
    private static (JsonObject Result, string? Summary) Compare(IScreenDesk desk, Snapshot before)
    {
        var after = Snapshot.Of(desk);
        var names = Names(desk.Options().Options);
        string[] allowed = [.. after.Allowed.Where(entry => entry.Value && !Was(entry.Key)).Select(entry => entry.Key)];
        string[] blocked = [.. after.Allowed.Where(entry => !entry.Value && Was(entry.Key)).Select(entry => entry.Key)];

        var old = Placed(before.Screen);
        var now = Placed(after.Screen);
        var added = new JsonArray();
        var renamed = new JsonArray();
        var stillBlocked = new JsonArray();
        foreach (var (place, piece) in now)
        {
            var entry = Piece(piece, names);
            entry["page"] = place.Page;
            if (!old.TryGetValue(place, out var earlier)) added.Add((JsonNode)entry);
            else if (earlier.Name != piece.Name) renamed.Add((JsonNode)entry);
            var closed = desk.Blocked(piece.Id);
            if (closed.Count > 0)
            {
                stillBlocked.Add((JsonNode)new JsonObject
                {
                    ["page"] = place.Page, ["id"] = piece.Id, ["blocked"] = Array(closed)
                });
            }
        }
        var removed = new JsonArray();
        foreach (var (place, piece) in old.Where(entry => !now.ContainsKey(entry.Key)))
        {
            var entry = Piece(piece, names);
            entry["page"] = place.Page;
            removed.Add((JsonNode)entry);
        }

        bool screenChanged = !Same(before.Screen, after.Screen);
        bool changed = screenChanged || allowed.Length > 0 || blocked.Length > 0;
        var result = new JsonObject
        {
            ["changed"] = changed,
            ["pages"] = Array(after.Screen.Pages.Select(page => page.Name)),
            ["added"] = added,
            ["removed"] = removed,
            ["renamed"] = renamed,
            ["permissionsAllowed"] = Array(allowed),
            ["permissionsBlocked"] = Array(blocked),
            ["piecesStillBlocked"] = stillBlocked
        };
        if (!changed) return (result, null);
        int pages = after.Screen.Pages.Count;
        string summary = $"{Count(now.Count, "piece")} on {Count(pages, "page")}.";
        if (allowed.Length > 0) summary += $" Allowed: {string.Join(", ", allowed)}.";
        if (blocked.Length > 0) summary += $" Blocked: {string.Join(", ", blocked)}.";
        return (result, summary);

        // A permission that no piece could be asked about before counts as blocked.
        bool Was(string permission) => before.Allowed.GetValueOrDefault(permission);

        static string Count(int number, string what) => $"{number} {what}{(number == 1 ? "" : "s")}";
    }

    private static Dictionary<(string Page, string Id), ScreenPiece> Placed(ScreenLayout layout)
    {
        var placed = new Dictionary<(string, string), ScreenPiece>();
        foreach (var page in layout.Pages)
            foreach (var piece in page.Pieces) placed[(page.Name, piece.Id)] = piece;
        return placed;
    }

    private static bool Same(ScreenLayout one, ScreenLayout other) => one.Pages.Count == other.Pages.Count
        && one.Pages.Zip(other.Pages).All(pair =>
            pair.First.Name == pair.Second.Name && pair.First.Pieces.SequenceEqual(pair.Second.Pieces));

    private static Dictionary<string, string> Names(IReadOnlyList<ScreenOption> options) =>
        options.DistinctBy(option => option.Id).ToDictionary(option => option.Id, option => option.Name);

    /// <summary>The label is the usual name, and the name is the one that the owner gave.</summary>
    private static JsonObject Piece(ScreenPiece piece, Dictionary<string, string> names) =>
        new() { ["id"] = piece.Id, ["label"] = names.GetValueOrDefault(piece.Id), ["name"] = piece.Name };

    private static JsonArray Array(IEnumerable<string> values) =>
        new([.. values.Select(value => (JsonNode?)JsonValue.Create(value))]);

    private static byte[] Failure(string sentence) => Encode(new JsonObject { ["ok"] = false, ["error"] = sentence });

    private static byte[] Encode(JsonObject answer)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Encoder = Json.Encoder }))
        {
            answer.WriteTo(writer, Json);
        }
        return buffer.WrittenSpan.ToArray();
    }

    private sealed class ArgumentsException(string sentence) : Exception(sentence);
}
