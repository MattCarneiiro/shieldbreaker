using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ShieldBreaker.Host;

/// <summary>
/// Keeps the screen of the tablet in screen.json and keeps the permissions in step with it. Loading changes no
/// permission: only a change through this class does.
///
/// There are two locks. <c>writing</c> puts changes in a row and is held while permissions change, which takes the
/// locks of the registries. <c>gate</c> guards the fields and is never held during a call to another class, because
/// a request of the tablet arrives inside the lock of DevRequests and reads the screen there. So the tablet never
/// waits for <c>writing</c>, and the two orders never cross. Events are raised outside both.
/// </summary>
internal sealed class ScreenDesk : IScreenDesk
{
    internal const string FileName = "screen.json";
    internal const int MaxBytes = 64 * 1024;

    private const string NotSaved = "The screen could not be saved. Nothing changed.";

    private static readonly JsonDocumentOptions ReadOptions = new() { AllowDuplicateProperties = false, MaxDepth = 5 };
    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private sealed record SavedPiece(string Id, string? Name, string? Program);
    private sealed record SavedPage(string Name, IReadOnlyList<SavedPiece> Pieces);

    /// <summary>The screen and the last known names of its programs, by the ID of the program.</summary>
    private sealed record State(ScreenLayout Layout, IReadOnlyDictionary<string, string> Programs, bool Saved);

    /// <summary>The state before the last change, and the permissions that the change turned on and off.</summary>
    private sealed record Step(State Before, IReadOnlyList<string> Allowed, IReadOnlyList<string> Blocked);

    private static readonly State Nothing = new(ScreenLayout.Empty, new Dictionary<string, string>(), Saved: false);

    private readonly string path;
    private readonly HostGrants grants;
    private readonly ActionRegistry actions;
    private readonly DevRequests dev;
    private readonly StartPrograms programs;
    private readonly IReadOnlyDictionary<string, string?> slots;
    private readonly IReadOnlyDictionary<string, IReadOnlyList<string>> steps;
    private readonly Action<string> log;
    private readonly Lock writing = new();
    private readonly Lock gate = new();
    private State state = Nothing;
    private Step? undo;

    /// <summary>
    /// <paramref name="slots"/> has the name of each filled slot, by the ID of its action. <paramref name="steps"/> has
    /// the actions that a macro runs, by the ID of the macro. A macro runs only while all of them are allowed too.
    /// </summary>
    internal ScreenDesk(string folder, HostGrants grants, ActionRegistry actions, DevRequests dev,
        StartPrograms programs, IReadOnlyDictionary<string, string?> slots,
        IReadOnlyDictionary<string, IReadOnlyList<string>> steps, Action<string> log)
    {
        path = Path.Combine(folder, FileName);
        this.grants = grants;
        this.actions = actions;
        this.dev = dev;
        this.programs = programs;
        this.slots = slots;
        this.steps = steps;
        this.log = log;
        state = Load();
        grants.Changed += () => Changed?.Invoke();
        // What the owner ended with one click must not come back with an undo.
        grants.BlockedAll += () =>
        {
            lock (gate)
                if (undo is not null) undo = undo with { Blocked = [] };
        };
        programs.Listed += () => Changed?.Invoke();
        // Ready before the first tap on a program of the screen.
        if (ProgramIds(state.Layout).Any()) programs.Current(refresh: true);
    }

    public ScreenLayout Current
    {
        get
        {
            lock (gate) return state.Layout;
        }
    }

    public bool CanUndo
    {
        get
        {
            lock (gate) return undo is not null;
        }
    }

    public event Action? Changed;

    public ScreenOptions Options()
    {
        var (status, list) = programs.Current(refresh: true);
        var options = new List<ScreenOption>(ScreenPieces.Fixed);
        options.AddRange(actions.List().Where(action => IsOffered(action.Id))
            .OrderBy(action => action.Id, StringComparer.Ordinal)
            .Select(action => new ScreenOption(ScreenPieces.Action + action.Id, ActionName(action.Id),
                ActionGroup(action.Id), Permissions(ScreenPieces.Action + action.Id))));
        options.AddRange((list?.Programs ?? []).Select(program => new ScreenOption(
            ScreenPieces.Program + program.Id, program.Name, "Programs", [ScreenPieces.OpenPermission.Id])));
        return new(options, status == ProgramsState.Ready);
    }

    public IReadOnlyList<string> Blocked(string pieceId) =>
        Permissions(pieceId).Where(id => !actions.IsAllowed(id) && !dev.IsAllowed(id)).ToArray();

    public string? Save(ScreenLayout next, string changedBy)
    {
        Action? announce;
        lock (writing)
        {
            var before = Read();
            var (_, list) = programs.Current(refresh: false);
            if (Problem(next) is { } problem) return problem;
            var layout = Copy(next);
            var present = Ids(before.Layout);
            foreach (string id in Ids(layout))
            {
                if (present.Contains(id) || IsFixed(id)) continue;
                if (id.StartsWith(ScreenPieces.Action, StringComparison.Ordinal) &&
                    IsOffered(id[ScreenPieces.Action.Length..])) continue;
                if (ProgramId(id) is { } program)
                {
                    if (list is null) return "The list of programs is not ready yet. Try again in a moment.";
                    if (list.Programs.Any(item => item.Id == program)) continue;
                }
                return $"This PC has no piece {Printable(id)}.";
            }
            // Nothing to choose from is not a first screen, so it blocks nothing.
            if (before.Saved ? Same(before.Layout, layout) : layout.Pages.Count == 0) return null;

            var names = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string program in ProgramIds(layout))
            {
                string? name = list?.Programs.FirstOrDefault(item => item.Id == program)?.Name ??
                    before.Programs.GetValueOrDefault(program);
                if (name is not null) names[program] = name;
            }
            var after = new State(layout, names, Saved: true);
            if (Write(after) is { } failure) return failure;

            var needed = Needed(layout);
            var allow = Ids(layout).Where(id => !present.Contains(id)).SelectMany(Permissions)
                .Distinct(StringComparer.Ordinal).ToArray();
            // The first screen also blocks what was allowed by hand and that no piece needs.
            var unused = before.Saved ? Needed(before.Layout) : grants.List().Select(grant => grant.Id).ToHashSet();
            unused.ExceptWith(needed);
            announce = Apply(after, allow, unused, changedBy, out var change);
            lock (gate) undo = new(before, change.Allowed, change.Blocked);
        }
        announce?.Invoke();
        return null;
    }

    public bool Undo(string changedBy)
    {
        Action? announce;
        lock (writing)
        {
            Step? step;
            lock (gate) step = undo;
            if (step is null) return false;
            if (Write(step.Before) is not null) return false;
            announce = Apply(step.Before, step.Blocked, step.Allowed, changedBy, out _);
            lock (gate) undo = null;
        }
        announce?.Invoke();
        return true;
    }

    public void Allow(string pieceId)
    {
        HostGrants.GrantChange change;
        lock (writing)
        {
            if (!Ids(Current).Contains(pieceId)) return;
            change = grants.Change(Permissions(pieceId), []);
            // An undo that takes the piece away also takes away what it got here.
            lock (gate)
            {
                if (undo is not null)
                {
                    var needed = Needed(undo.Before.Layout);
                    undo = undo with { Allowed = [.. undo.Allowed.Union(change.Allowed.Where(id => !needed.Contains(id)))] };
                }
            }
        }
        if (change.Allowed.Count > 0) grants.Announce();
    }

    /// <summary>The name that the tablet shows for a piece, or null when the tablet has its own.</summary>
    internal string? NameFor(ScreenPiece piece)
    {
        if (piece.Name is not null) return piece.Name;
        if (ProgramId(piece.Id) is { } program)
        {
            var (_, list) = programs.Current(refresh: true);
            string? saved;
            lock (gate) saved = state.Programs.GetValueOrDefault(program);
            return list?.Programs.FirstOrDefault(item => item.Id == program)?.Name ?? saved;
        }
        // As for the list of slots, a name can be private, so it goes only with a slot that is allowed.
        return piece.Id.StartsWith(ScreenPieces.Action, StringComparison.Ordinal) &&
            piece.Id[ScreenPieces.Action.Length..] is var action && actions.IsAllowed(action)
            ? slots.GetValueOrDefault(action) : null;
    }

    /// <summary>Puts a written state in place, changes the permissions and returns what to raise.</summary>
    private Action? Apply(State next, IReadOnlyCollection<string> allow, IReadOnlyCollection<string> block,
        string changedBy, out HostGrants.GrantChange change)
    {
        lock (gate) state = next;
        change = grants.Change(allow, block);
        log($"Screen changed by {changedBy}." +
            (change.Allowed.Count > 0 ? $" Allowed: {string.Join(", ", change.Allowed)}." : "") +
            (change.Blocked.Count > 0 ? $" Blocked: {string.Join(", ", change.Blocked)}." : ""));
        // A change of permissions raises Changed through the subscription to the grants.
        return change.Allowed.Count + change.Blocked.Count > 0 ? grants.Announce : () => Changed?.Invoke();
    }

    private State Read()
    {
        lock (gate) return state;
    }

    private IReadOnlyList<string> Permissions(string pieceId) =>
        ProgramId(pieceId) is not null ? [ScreenPieces.OpenPermission.Id]
        : pieceId.StartsWith(ScreenPieces.Action, StringComparison.Ordinal) &&
            pieceId[ScreenPieces.Action.Length..] is var action
            ? [action, .. steps.GetValueOrDefault(action) ?? []]
        : ScreenPieces.Fixed.FirstOrDefault(option => option.Id == pieceId)?.Permissions ?? [];

    private HashSet<string> Needed(ScreenLayout layout) =>
        Ids(layout).SelectMany(Permissions).ToHashSet(StringComparer.Ordinal);

    private static HashSet<string> Ids(ScreenLayout layout) =>
        layout.Pages.SelectMany(page => page.Pieces).Select(piece => piece.Id).ToHashSet(StringComparer.Ordinal);

    private static IEnumerable<string> ProgramIds(ScreenLayout layout) =>
        Ids(layout).Select(ProgramId).OfType<string>();

    /// <summary>The ID in the list of programs, for a piece that is a program.</summary>
    internal static string? ProgramId(string pieceId) =>
        pieceId.StartsWith(ScreenPieces.Program, StringComparison.Ordinal) &&
        pieceId[ScreenPieces.Program.Length..] is { Length: 16 } id && id.All(char.IsAsciiHexDigitLower) ? id : null;

    private static bool IsFixed(string pieceId) => ScreenPieces.Fixed.Any(option => option.Id == pieceId);

    /// <summary>The actions of the registry hold only the filled slots. The test counter is not a piece.</summary>
    private bool IsOffered(string actionId) => !actionId.StartsWith("counter.", StringComparison.Ordinal) &&
        actions.List().Any(action => action.Id == actionId);

    private string ActionName(string id) => slots.GetValueOrDefault(id) ?? id switch
    {
        KeyboardShortcuts.SelectAllId => "Select all",
        KeyboardShortcuts.FindId => "Find",
        ApplicationLaunch.NotepadId => "Notepad",
        ApplicationLaunch.CalculatorId => "Calculator",
        _ when TargetLaunch.IsId(id) => $"File or folder {id[^1]}",
        _ when ScriptLaunch.IsId(id) => $"Script {id[^1]}",
        _ when MacroLaunch.IsId(id) => $"Macro {id[^1]}",
        _ => MediaKeys.Catalog.FirstOrDefault(media => media.Id == id)?.Label ?? id switch
        {
            "pc.lock" => "Lock",
            "pc.desktop" => "Show desktop",
            "pc.taskview" => "Task view",
            "pc.screenshot" => "Screenshot",
            "pc.sleep" => "Sleep",
            _ => id
        }
    };

    private static string ActionGroup(string id) => id[..Math.Max(0, id.IndexOf('.'))] switch
    {
        "media" => "Sound",
        "app" => "Programs",
        "open" or "script" or "macro" => "Files, scripts and macros",
        _ => "This PC"
    };

    /// <summary>One sentence about the limits of a screen, or null. It doesn't know which pieces this PC has.</summary>
    private static string? Problem(ScreenLayout? layout)
    {
        if (layout?.Pages is null) return "The screen has no list of pages.";
        if (layout.Pages.Count > ScreenLayout.MostPages) return $"A screen has at most {ScreenLayout.MostPages} pages.";
        var pages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var page in layout.Pages)
        {
            if (page?.Pieces is null) return "A page needs a name and a list of pieces.";
            if (!IsName(page.Name, ScreenLayout.LongestPageName))
                return $"A page name needs 1 to {ScreenLayout.LongestPageName} characters on one line.";
            if (!pages.Add(page.Name)) return $"Two pages are named {page.Name}.";
            if (page.Pieces.Count > ScreenLayout.MostPieces)
                return $"A page has at most {ScreenLayout.MostPieces} pieces.";
            var pieces = new HashSet<string>(StringComparer.Ordinal);
            foreach (var piece in page.Pieces)
            {
                if (piece?.Id is null) return "A piece needs an ID.";
                if (!pieces.Add(piece.Id)) return $"A page has {Printable(piece.Id)} twice.";
                if (piece.Name is not null && !IsName(piece.Name, ScreenLayout.LongestPieceName))
                    return $"The name of a piece needs 1 to {ScreenLayout.LongestPieceName} characters on one line.";
            }
        }
        return null;
    }

    /// <summary>One line that is not only spaces, without anything that is invisible and turns the text around.</summary>
    private static bool IsName(string? name, int longest)
    {
        if (name is null || name.Length > longest || string.IsNullOrWhiteSpace(name)) return false;
        for (int index = 0; index < name.Length;)
        {
            // Half of a broken pair is no character.
            if (!Rune.TryGetRuneAt(name, index, out var rune) || Rune.IsControl(rune) || rune.Value is 0x061C or
                0x200E or 0x200F or >= 0x2028 and <= 0x202E or >= 0x2066 and <= 0x2069) return false;
            index += rune.Utf16SequenceLength;
        }
        return true;
    }

    /// <summary>An ID that came from a file or a client, short and on one line.</summary>
    private static string Printable(string id) =>
        new(id.Take(40).Where(character => character is >= ' ' and <= '~').ToArray());

    private static ScreenLayout Copy(ScreenLayout layout) =>
        new(layout.Pages.Select(page => new ScreenPage(page.Name, page.Pieces.ToArray())).ToArray());

    private static bool Same(ScreenLayout a, ScreenLayout b) => a.Pages.Count == b.Pages.Count &&
        a.Pages.Zip(b.Pages).All(pair => pair.First.Name == pair.Second.Name &&
            pair.First.Pieces.SequenceEqual(pair.Second.Pieces));

    /// <summary>Returns null, or else why the file is as before.</summary>
    private string? Write(State next)
    {
        try
        {
            // Before the first screen there was no file, and the next one is a first screen again.
            if (!next.Saved)
            {
                File.Delete(path);
                return null;
            }
            var pages = next.Layout.Pages.Select(page => new SavedPage(page.Name, page.Pieces.Select(piece =>
                new SavedPiece(piece.Id, piece.Name,
                    ProgramId(piece.Id) is { } program ? next.Programs.GetValueOrDefault(program) : null)).ToArray()));
            byte[] json = JsonSerializer.SerializeToUtf8Bytes(new { Version = 1, Pages = pages }, WriteOptions);
            if (json.Length > MaxBytes) return "The names on this screen are too long to save. Nothing changed.";
            SafeFile.Commit(SafeFile.Prepare(path, json), path);
            return null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            log($"{FileName} could not be written: {error.GetType().Name}.");
            return NotSaved;
        }
    }

    private State Load()
    {
        try
        {
            if (new FileInfo(path).Length > MaxBytes) throw new InvalidDataException("The file is too large.");
            using var document = JsonDocument.Parse(TargetLaunch.ReadJson(path), ReadOptions);
            return Parse(document.RootElement);
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return Nothing;
        }
        catch (Exception error) when (error is JsonException or InvalidDataException or InvalidOperationException)
        {
            SetAside();
            return Nothing;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            log($"{FileName} could not be read, so the screen of the tablet is empty.");
            return Nothing;
        }
    }

    private void SetAside()
    {
        string aside = path + ".invalid";
        try
        {
            File.Move(path, aside, overwrite: true);
            log($"{FileName} is not valid, so the screen of the tablet is empty. " +
                $"The file is kept as {Path.GetFileName(aside)}.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            log($"{FileName} is not valid, so the screen of the tablet is empty.");
        }
    }

    private State Parse(JsonElement root)
    {
        if (!Fields(root, "version", "pages") || !root.TryGetProperty("version", out var version) ||
            version.GetRawText() != "1" || !root.TryGetProperty("pages", out var list))
            throw new InvalidDataException("Expected version 1 and a pages list.");
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        var pages = new List<ScreenPage>();
        // A wrong JSON type throws InvalidOperationException.
        foreach (var page in list.EnumerateArray())
        {
            if (!Fields(page, "name", "pieces") || !page.TryGetProperty("pieces", out var entries))
                throw new InvalidDataException("A page has a name and pieces.");
            var pieces = new List<ScreenPiece>();
            foreach (var piece in entries.EnumerateArray())
            {
                if (!Fields(piece, "id", "name", "program") || Text(piece, "id") is not { } id)
                    throw new InvalidDataException("A piece has an ID.");
                pieces.Add(new(id, Text(piece, "name")));
                if (ProgramId(id) is { } program && Text(piece, "program") is { } last)
                {
                    if (!IsName(last, ProgramCatalogue.LongestName))
                        throw new InvalidDataException("Invalid name of a program.");
                    names[program] = last;
                }
            }
            pages.Add(new(Text(page, "name") ?? "", pieces));
        }
        var layout = new ScreenLayout(pages);
        if (Problem(layout) is { } problem) throw new InvalidDataException(problem);

        // The Start menu is not read yet, so every program with a well formed ID stays.
        bool Known(ScreenPiece piece)
        {
            if (ProgramId(piece.Id) is not null || IsFixed(piece.Id) ||
                piece.Id.StartsWith(ScreenPieces.Action, StringComparison.Ordinal) &&
                IsOffered(piece.Id[ScreenPieces.Action.Length..])) return true;
            log($"Skipped a piece of the screen that this PC does not have: {Printable(piece.Id)}.");
            return false;
        }
        return new(Copy(new(pages.Select(page => new ScreenPage(page.Name, page.Pieces.Where(Known).ToArray()))
            .ToArray())), names, Saved: true);
    }

    private static bool Fields(JsonElement item, params string[] allowed) => item.ValueKind == JsonValueKind.Object &&
        item.EnumerateObject().All(field => allowed.Contains(field.Name));

    private static string? Text(JsonElement item, string name) =>
        item.TryGetProperty(name, out var field) ? field.GetString() : null;
}
