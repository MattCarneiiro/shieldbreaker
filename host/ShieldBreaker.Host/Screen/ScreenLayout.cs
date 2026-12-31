namespace ShieldBreaker.Host;

/// <summary>One thing on the screen of the tablet. A name of the owner comes before the usual one.</summary>
internal sealed record ScreenPiece(string Id, string? Name = null);

internal sealed record ScreenPage(string Name, IReadOnlyList<ScreenPiece> Pieces);

/// <summary>Everything that the tablet shows. The order of the pieces is their order on the screen.</summary>
internal sealed record ScreenLayout(IReadOnlyList<ScreenPage> Pages)
{
    internal const int MostPages = 8;
    internal const int MostPieces = 24;
    internal const int LongestPageName = 32;
    internal const int LongestPieceName = 24;

    internal static ScreenLayout Empty { get; } = new([]);
}

/// <summary>Something that the owner can put on the screen, with the permissions that it needs.</summary>
internal sealed record ScreenOption(string Id, string Name, string Group, IReadOnlyList<string> Permissions);

/// <summary>The programs of the Start menu can take seconds, so ProgramsReady is false until they are there.</summary>
internal sealed record ScreenOptions(IReadOnlyList<ScreenOption> Options, bool ProgramsReady);

/// <summary>
/// The screen of the tablet. The editor of the Windows program and the toolkit change it only through this
/// interface. Every member can be called from any thread.
/// </summary>
internal interface IScreenDesk
{
    ScreenLayout Current { get; }

    bool CanUndo { get; }

    /// <summary>Raised on the thread of the caller after the screen or a permission of a piece changed.</summary>
    event Action? Changed;

    ScreenOptions Options();

    /// <summary>The permissions of this piece that are blocked now.</summary>
    IReadOnlyList<string> Blocked(string pieceId);

    /// <summary>
    /// Checks and saves the whole screen, allows what a new piece needs and blocks what no piece needs any more.
    /// Returns null, or else a sentence that says why nothing changed. The log says who changed it.
    /// </summary>
    string? Save(ScreenLayout next, string changedBy);

    /// <summary>Brings back the screen before the last change, with its permissions. False without one.</summary>
    bool Undo(string changedBy);

    /// <summary>Allows what this piece needs, after the owner or a change of a slot blocked it.</summary>
    void Allow(string pieceId);
}
