using ShieldBreaker.Host.Desktop;

namespace ShieldBreaker.Host.Tests.Desktop;

/// <summary>The changes of the editor, and what it says about a piece.</summary>
public sealed class ScreenEditsTests
{
    private static ScreenLayout Screen(params string[] ids) =>
        new([new ScreenPage("Home", [.. ids.Select(id => new ScreenPiece(id))])]);

    private static string[] Ids(ScreenLayout layout, int page = 0) =>
        [.. ScreenEdits.Page(layout, page).Pieces.Select(piece => piece.Id)];

    [Fact]
    public void TheFirstPieceMakesThePage()
    {
        var layout = ScreenEdits.Place(ScreenLayout.Empty, 0, "a", 0);
        Assert.Equal("Home", Assert.Single(layout.Pages).Name);
        Assert.Equal(["a"], Ids(layout));
    }

    [Fact]
    public void PiecesAreAddedMovedAndRemovedInOrder()
    {
        var layout = ScreenEdits.Place(Screen("a", "b"), 0, "c", 1);
        Assert.Equal(["a", "c", "b"], Ids(layout));
        layout = ScreenEdits.Place(layout, 0, "a", 2);
        Assert.Equal(["c", "b", "a"], Ids(layout));
        Assert.Same(layout, ScreenEdits.Place(layout, 0, "a", 9));
        layout = ScreenEdits.Remove(layout, 0, "b");
        Assert.Equal(["c", "a"], Ids(layout));
        Assert.Same(layout, ScreenEdits.Remove(layout, 0, "b"));
    }

    [Fact]
    public void ANameStaysWithAMovedPieceAndAnEmptyOneGoes()
    {
        var layout = ScreenEdits.Rename(Screen("a", "b"), 0, "a", " Mine ");
        layout = ScreenEdits.Place(layout, 0, "a", 1);
        Assert.Equal("Mine", layout.Pages[0].Pieces[1].Name);
        Assert.Same(layout, ScreenEdits.Rename(layout, 0, "a", "Mine"));
        Assert.Null(ScreenEdits.Rename(layout, 0, "a", " ").Pages[0].Pieces[1].Name);
        Assert.Null(ScreenEdits.CheckPieceName(new string('x', 24)));
        Assert.NotNull(ScreenEdits.CheckPieceName(new string('x', 25)));
    }

    [Fact]
    public void AFullPageTakesNoNewPieceButStillMovesItsOwn()
    {
        var layout = Screen([.. Enumerable.Range(1, 24).Select(i => $"p{i}")]);
        Assert.NotNull(ScreenEdits.Full(layout.Pages[0], "new"));
        Assert.Same(layout, ScreenEdits.Place(layout, 0, "new", 0));
        Assert.Equal("p24", Ids(ScreenEdits.Place(layout, 0, "p24", 0))[0]);
    }

    [Fact]
    public void PagesAreAddedNamedOrderedAndDeleted()
    {
        var layout = ScreenEdits.AddPage(ScreenLayout.Empty, ScreenEdits.NextPageName(ScreenLayout.Empty));
        Assert.Equal(["Home", "Page 2"], layout.Pages.Select(page => page.Name));
        layout = ScreenEdits.RenamePage(layout, 1, "Code");
        Assert.NotNull(ScreenEdits.CheckPageName(layout, "code", -1));
        Assert.Null(ScreenEdits.CheckPageName(layout, "code", 1));
        Assert.NotNull(ScreenEdits.CheckPageName(layout, " ", -1));
        Assert.Same(layout, ScreenEdits.AddPage(layout, "HOME"));
        layout = ScreenEdits.MovePage(layout, 1, -1);
        Assert.Equal(["Code", "Home"], layout.Pages.Select(page => page.Name));
        Assert.Same(layout, ScreenEdits.MovePage(layout, 0, -1));
        Assert.Equal("Home", Assert.Single(ScreenEdits.DeletePage(layout, 0).Pages).Name);
        for (int i = layout.Pages.Count; i < ScreenLayout.MostPages; i++)
            layout = ScreenEdits.AddPage(layout, ScreenEdits.NextPageName(layout));
        Assert.Same(layout, ScreenEdits.AddPage(layout, "One more"));
    }

    [Fact]
    public void AStartHasOnlyThePiecesThatExist()
    {
        ScreenOption Option(string id, string name = "n") => new(id, name, "g", []);
        var starts = ScreenEdits.Starts(
        [
            Option("program:2", "Visual Studio Code - Insiders"), Option("program:1", "Visual Studio Code"),
            Option("tool:changes"), Option("tool:volume"), Option("action:media.next")
        ]);
        Assert.Equal(["Code", "Music"], starts.Select(start => start.Name));
        Assert.Equal(["program:1", "tool:changes"], starts[0].Pieces);
        Assert.Equal(["tool:volume", "action:media.next"], starts[1].Pieces);

        var layout = ScreenEdits.Begin(ScreenLayout.Empty, 0, starts[0]);
        Assert.Equal("Code", Assert.Single(layout.Pages).Name);
        Assert.Same(layout, ScreenEdits.Begin(layout, 0, starts[1]));
        Assert.Equal("Home", Assert.Single(ScreenEdits.Begin(Screen(), 0, starts[1]).Pages).Name);
    }

    [Fact]
    public void ThePermissionsAreSaidInPlainWords()
    {
        Assert.Equal("Needs no permission.", ScreenWords.Allows([], _ => null));
        Assert.Equal("Allows: Click in any program; type in any program.",
            ScreenWords.Allows(["input.mouse", "input.keyboard"], _ => null));
        Assert.Equal("Allows: Run script: x.", ScreenWords.Allows(["script.slot1"], _ => "Run script: x."));
        Assert.True(ScreenWords.Risky(["pc.sleep"]));
        Assert.False(ScreenWords.Risky(["app.screen"]));
    }

    [Fact]
    public void EveryFixedPieceHasWordsAndAnIcon()
    {
        Assert.All(ScreenPieces.Fixed, piece => Assert.NotEqual("page", ScreenWords.Glyph(piece.Id, piece.Name)));
        Assert.All(ScreenPieces.Fixed.SelectMany(piece => piece.Permissions),
            id => Assert.DoesNotContain(id, ScreenWords.Allows([id], _ => null)));
    }

    [Fact]
    public void TheSearchIgnoresCaseAndAccentsAndPutsProgramsLast()
    {
        ScreenOption[] options =
        [
            new("program:1", "Calendário", "Programs", []), new("tool:volume", "Volume", "Sound", []),
            new("program:2", "Notepad", "Programs", [])
        ];
        Assert.Equal(["Sound", "Programs"], ScreenWords.Find(options, "").Select(group => group.Key));
        Assert.Equal("program:1", Assert.Single(Assert.Single(ScreenWords.Find(options, " calendario "))).Id);
        Assert.Equal(2, Assert.Single(ScreenWords.Find(options, "program")).Count());
        Assert.Empty(ScreenWords.Find(options, "zzz"));
    }
}
