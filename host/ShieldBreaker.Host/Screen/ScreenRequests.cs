using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ShieldBreaker.Host;

/// <summary>
/// The screen as the tablet may know it. It needs no permission, because placing a piece is the choice of the owner.
/// It runs inside the lock of DevRequests, so it only reads.
/// </summary>
internal sealed class ScreenGetHandler(Func<ScreenDesk> desk) : IDevRequest
{
    // Leaves room for the version, the type, the request ID and the status around the data.
    private const int MostData = DevRequests.ReplyLimit - 200;

    // Long names get shorter until a full screen fits the frame. The last step fits with any characters.
    private static readonly int[] NameLengths = [ProgramCatalogue.LongestName, 40, 32, 24, 16, 12, 8, 4, 1];

    private sealed record Piece(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("name"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Name,
        [property: JsonPropertyName("blocked"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Blocked);

    private sealed record Page(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("pieces")] IReadOnlyList<Piece> Pieces);

    public string Type => "screen_get";
    public bool Repeats => true;
    public int MaxReplyBytes => DevRequests.ReplyLimit;

    public bool IsValid(JsonElement root, int extraFields) => extraFields == 1 &&
        InputPointerHandler.Text(root, "known") is { } known &&
        (known.Length == 0 || known.Length == 16 && known.All(char.IsAsciiHexDigitLower));

    public DevReply Respond(JsonElement root, DevSession session)
    {
        var screen = desk();
        var pages = screen.Current.Pages.Select(page => new Page(page.Name, page.Pieces.Select(piece =>
            new Piece(piece.Id, screen.NameFor(piece), screen.Blocked(piece.Id).Count > 0 ? true : null))
            .ToArray())).ToArray();
        byte[] json = [];
        Page[] shown = pages;
        foreach (int longest in NameLengths)
        {
            shown = pages.Select(page => page with
            {
                Pieces = page.Pieces.Select(piece => piece with { Name = Cut(piece.Name, longest) }).ToArray()
            }).ToArray();
            json = JsonSerializer.SerializeToUtf8Bytes(shown, ProbeProtocol.DisplayReplyOptions);
            if (json.Length <= MostData) break;
        }
        // Changes with the names and the locks, not only with the pieces.
        string version = ProgramCatalogue.Id(Encoding.UTF8.GetString(json));
        return InputPointerHandler.Text(root, "known") == version
            ? new("same")
            : new("ok", new { screen = version, pages = shown });
    }

    /// <summary>At most this many characters, cut between characters. It keeps at least the first one.</summary>
    private static string? Cut(string? name, int longest)
    {
        if (name is null || name.Length <= longest) return name;
        // A very short name has no room for the sign that it was cut.
        bool mark = longest >= 8;
        var text = new StringBuilder();
        foreach (var rune in name.EnumerateRunes())
        {
            if (text.Length > 0 && text.Length + rune.Utf16SequenceLength > longest - (mark ? 1 : 0)) break;
            text.Append(rune.ToString());
        }
        return mark ? text.Append('…').ToString() : text.ToString();
    }
}

/// <summary>Opens a program of the screen, and no other one. The log says its name.</summary>
internal sealed class ScreenOpenHandler(Func<ScreenDesk> desk, StartPrograms programs, Func<bool> locked) : IDevRequest
{
    public string Type => "screen_open";
    public DevPermission? Permission => ScreenPieces.OpenPermission;

    public bool IsValid(JsonElement root, int extraFields) =>
        extraFields == 1 && InputPointerHandler.Text(root, "id") is { Length: 16 } id && id.All(char.IsAsciiHexDigitLower);

    public DevReply Respond(JsonElement root, DevSession session)
    {
        string id = InputPointerHandler.Text(root, "id")!;
        if (!desk().Current.Pages.Any(page => page.Pieces.Any(piece => piece.Id == ScreenPieces.Program + id)))
            return new("unknown", Log: "Tablet asked for a program that is not on the screen.");
        var (state, list) = programs.Current(refresh: true);
        if (list is null)
            return new("failed", Log: state == ProgramsState.Loading
                ? "Tablet asked for a program before the Start menu was read." : "Could not open: no Start menu.");
        if (list.Programs.FirstOrDefault(program => program.Id == id) is not { } program)
            return new("unknown", Log: "Tablet asked for a program that is no longer in the Start menu.");
        // The program would start behind the lock screen, where nobody sees it.
        if (locked()) return new("locked", Log: $"Tablet could not open {program.Name}. The PC is locked.");
        return programs.Open(program)
            ? new("opened", Log: $"Tablet opened {program.Name}.")
            : new("failed", Log: $"Tablet could not open {program.Name}.");
    }
}
