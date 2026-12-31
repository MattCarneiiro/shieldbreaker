namespace ShieldBreaker.Host.Desktop;

/// <summary>One of the screens that an empty tablet can start with.</summary>
internal sealed record ScreenStart(string Name, IReadOnlyList<string> Pieces);

/// <summary>
/// The changes that the editor makes to a screen. Each one returns a new screen, or the same one when there is
/// nothing to change. The Host checks every screen again when it saves.
/// </summary>
internal static class ScreenEdits
{
    internal const string FirstPage = "Home";

    /// <summary>The page at this index. An empty screen shows one empty page, which exists only once used.</summary>
    internal static ScreenPage Page(ScreenLayout layout, int page) =>
        layout.Pages.Count == 0 ? new(FirstPage, []) : layout.Pages[Math.Clamp(page, 0, layout.Pages.Count - 1)];

    internal static bool Has(ScreenPage page, string id) => page.Pieces.Any(piece => piece.Id == id);

    /// <summary>Why this piece can't come onto the page, or null.</summary>
    internal static string? Full(ScreenPage page, string id) =>
        !Has(page, id) && page.Pieces.Count >= ScreenLayout.MostPieces
            ? $"A page holds {ScreenLayout.MostPieces} pieces. Take one out first, or add a page."
            : null;

    /// <summary>Puts a piece at an index. A piece that is on the page already moves there and keeps its name.</summary>
    internal static ScreenLayout Place(ScreenLayout layout, int page, string id, int index)
    {
        var shown = Page(layout, page);
        if (Full(shown, id) is not null) return layout;
        var pieces = shown.Pieces.ToList();
        int old = pieces.FindIndex(piece => piece.Id == id);
        var piece = old < 0 ? new ScreenPiece(id) : pieces[old];
        if (old >= 0) pieces.RemoveAt(old);
        index = Math.Clamp(index, 0, pieces.Count);
        if (old == index) return layout;
        pieces.Insert(index, piece);
        return With(layout, page, shown with { Pieces = pieces });
    }

    internal static ScreenLayout Remove(ScreenLayout layout, int page, string id)
    {
        var shown = Page(layout, page);
        return !Has(shown, id) ? layout
            : With(layout, page, shown with { Pieces = [.. shown.Pieces.Where(piece => piece.Id != id)] });
    }

    /// <summary>An empty name brings back the usual one.</summary>
    internal static ScreenLayout Rename(ScreenLayout layout, int page, string id, string name)
    {
        var shown = Page(layout, page);
        string? own = name.Trim() is { Length: > 0 } text ? text : null;
        return !shown.Pieces.Any(piece => piece.Id == id && piece.Name != own) ? layout : With(layout, page, shown with
        {
            Pieces = [.. shown.Pieces.Select(piece => piece.Id == id ? piece with { Name = own } : piece)]
        });
    }

    internal static string? CheckPieceName(string name) =>
        name.Trim().Length <= ScreenLayout.LongestPieceName ? null
            : $"A name has at most {ScreenLayout.LongestPieceName} characters.";

    /// <summary>The page that is renamed may keep its own name in another case. A new page gives -1.</summary>
    internal static string? CheckPageName(ScreenLayout layout, string name, int renamed)
    {
        name = name.Trim();
        if (name.Length == 0 || name.Length > ScreenLayout.LongestPageName)
            return $"A page name has 1 to {ScreenLayout.LongestPageName} characters.";
        var pages = layout.Pages.Count == 0 ? [Page(layout, 0)] : layout.Pages;
        return pages.Where((page, i) => i != renamed && string.Equals(page.Name, name, StringComparison.OrdinalIgnoreCase))
            .Any() ? "Another page has this name." : null;
    }

    /// <summary>A name that no page has yet.</summary>
    internal static string NextPageName(ScreenLayout layout)
    {
        for (int number = Math.Max(2, layout.Pages.Count + 1); ; number++)
            if (CheckPageName(layout, $"Page {number}", -1) is null) return $"Page {number}";
    }

    internal static ScreenLayout AddPage(ScreenLayout layout, string name)
    {
        if (layout.Pages.Count >= ScreenLayout.MostPages || CheckPageName(layout, name, -1) is not null) return layout;
        // The empty page that the editor showed stays beside the new one.
        var pages = layout.Pages.Count == 0 ? [Page(layout, 0)] : layout.Pages;
        return new([.. pages, new ScreenPage(name.Trim(), [])]);
    }

    internal static ScreenLayout RenamePage(ScreenLayout layout, int page, string name)
    {
        if (CheckPageName(layout, name, page) is not null) return layout;
        var shown = Page(layout, page);
        return shown.Name == name.Trim() ? layout : With(layout, page, shown with { Name = name.Trim() });
    }

    internal static ScreenLayout DeletePage(ScreenLayout layout, int page) =>
        page < 0 || page >= layout.Pages.Count ? layout : new([.. layout.Pages.Where((_, i) => i != page)]);

    internal static ScreenLayout MovePage(ScreenLayout layout, int page, int step)
    {
        int to = page + step;
        if (page < 0 || page >= layout.Pages.Count || to < 0 || to >= layout.Pages.Count || step == 0) return layout;
        var pages = layout.Pages.ToList();
        var moved = pages[page];
        pages.RemoveAt(page);
        pages.Insert(to, moved);
        return new(pages);
    }

    /// <summary>The three starts, with only the pieces that exist now. A start without pieces is not offered.</summary>
    internal static IReadOnlyList<ScreenStart> Starts(IReadOnlyList<ScreenOption> options)
    {
        var known = options.Select(option => option.Id).ToHashSet(StringComparer.Ordinal);
        // By name, because the ID of a program differs from PC to PC. Insiders is the second choice.
        string? code = options.Where(option => option.Id.StartsWith(ScreenPieces.Program, StringComparison.Ordinal) &&
                option.Name.StartsWith("Visual Studio Code", StringComparison.OrdinalIgnoreCase))
            .OrderBy(option => option.Name.Length).Select(option => option.Id).FirstOrDefault();
        ScreenStart Start(string name, params string?[] ids) =>
            new(name, [.. ids.OfType<string>().Where(known.Contains)]);
        return
        [
            .. new[]
            {
                Start("Code", code, "tool:changes", "tool:agents", "tool:tests"),
                Start("Music", "tool:volume", "action:media.playpause", "action:media.previous", "action:media.next"),
                Start("This PC", "live:pc", "action:pc.lock", "action:pc.screenshot", "action:pc.sleep")
            }.Where(start => start.Pieces.Count > 0)
        ];
    }

    /// <summary>Fills the empty page that shows. A screen without pages gets one with the name of the start.</summary>
    internal static ScreenLayout Begin(ScreenLayout layout, int page, ScreenStart start)
    {
        if (Page(layout, page).Pieces.Count > 0) return layout;
        var pieces = start.Pieces.Select(id => new ScreenPiece(id)).ToArray();
        return layout.Pages.Count == 0 ? new([new ScreenPage(start.Name, pieces)])
            : With(layout, page, Page(layout, page) with { Pieces = pieces });
    }

    private static ScreenLayout With(ScreenLayout layout, int page, ScreenPage changed) =>
        layout.Pages.Count == 0 ? new([changed])
            : new([.. layout.Pages.Select((old, i) => i == Math.Clamp(page, 0, layout.Pages.Count - 1) ? changed : old)]);
}
