namespace ShieldBreaker.Host.Tests.Toolkit;

/// <summary>A screen in memory with the rules of the permissions, so that no test touches this PC.</summary>
internal sealed class FakeScreenDesk : IScreenDesk
{
    private ScreenLayout? earlier;

    internal static readonly ScreenOption Sleep = new("action:pc.sleep", "Sleep", "This PC", ["pc.sleep"]);
    internal static readonly ScreenOption Code = new("program:a1", "Visual Studio Code", "Programs", ["app.screen"]);
    internal static readonly ScreenOption Notepad = new("program:b2", "Bloco de notas", "Programs", ["app.screen"]);

    internal List<ScreenOption> Offered { get; } = [.. ScreenPieces.Fixed, Sleep, Code, Notepad];

    /// <summary>Every permission starts blocked.</summary>
    internal HashSet<string> Allowed { get; } = [];

    internal List<string> Changes { get; } = [];

    internal bool Ready { get; set; } = true;

    internal Exception? Failure { get; set; }

    public ScreenLayout Current { get; private set; } = ScreenLayout.Empty;

    public bool CanUndo => earlier is not null;

    internal void ForgetStep() => earlier = null;

    public event Action? Changed;

    public ScreenOptions Options() => Failure is null ? new(Offered, Ready) : throw Failure;

    public IReadOnlyList<string> Blocked(string pieceId) =>
        [.. Needs(pieceId).Where(permission => !Allowed.Contains(permission))];

    public string? Save(ScreenLayout next, string changedBy)
    {
        if (next.Pages.Count > ScreenLayout.MostPages) return "A screen has up to 8 pages.";
        if (next.Pages.SelectMany(page => page.Pieces).Any(piece => Offered.All(option => option.Id != piece.Id)))
        {
            return "The screen has a piece that this PC does not know.";
        }
        Apply(next, changedBy);
        return null;
    }

    public bool Undo(string changedBy)
    {
        if (earlier is null) return false;
        Apply(earlier, changedBy);
        return true;
    }

    public void Allow(string pieceId) => Allowed.UnionWith(Needs(pieceId));

    private void Apply(ScreenLayout next, string changedBy)
    {
        var before = Needed(Current);
        var after = Needed(next);
        Allowed.UnionWith(after.Except(before));
        Allowed.IntersectWith(after);
        (earlier, Current) = (Current, next);
        Changes.Add(changedBy);
        Changed?.Invoke();
    }

    private HashSet<string> Needed(ScreenLayout layout) =>
        [.. layout.Pages.SelectMany(page => page.Pieces).SelectMany(piece => Needs(piece.Id))];

    private IReadOnlyList<string> Needs(string pieceId) =>
        Offered.FirstOrDefault(option => option.Id == pieceId)?.Permissions ?? [];
}
