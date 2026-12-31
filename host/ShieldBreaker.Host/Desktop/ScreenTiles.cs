namespace ShieldBreaker.Host.Desktop;

/// <summary>The place of one piece on the page, in dp.</summary>
internal readonly record struct Tile(float X, float Y, float Width, float Height)
{
    internal float Right => X + Width;
    internal float Bottom => Y + Height;

    /// <summary>The square of the distance from a point, which is 0 inside.</summary>
    internal float Away(float x, float y)
    {
        float dx = Math.Max(0, Math.Max(X - x, x - Right)), dy = Math.Max(0, Math.Max(Y - y, y - Bottom));
        return dx * dx + dy * dy;
    }
}

/// <summary>The tiles of a page and the height that they take. A page higher than its room scrolls.</summary>
internal sealed record TilePage(IReadOnlyList<Tile> Tiles, float Height);

/// <summary>
/// How the pieces share the page, the same way as on the tablet. The count alone picks the columns. The rows are
/// equally high and fill the page, a last row with fewer pieces shares the whole width among them, and no row is
/// lower than a finger needs.
/// </summary>
internal static class ScreenTiles
{
    internal const float LowestRow = 72;

    internal static int Columns(int count, bool landscape) => landscape
        ? count switch { <= 3 => Math.Max(1, count), 4 => 2, <= 9 => 3, _ => 4 }
        : count switch { <= 3 => 1, <= 8 => 2, _ => 3 };

    internal static TilePage Arrange(int count, float width, float height, bool landscape, float gap)
    {
        if (count <= 0) return new([], 0);
        int columns = Columns(count, landscape), rows = (count + columns - 1) / columns;
        float row = Math.Max(LowestRow, (height - gap * (rows - 1)) / rows);
        var tiles = new Tile[count];
        for (int i = 0; i < count; i++)
        {
            int at = i / columns, across = Math.Min(columns, count - at * columns);
            float wide = (width - gap * (across - 1)) / across;
            tiles[i] = new(i % columns * (wide + gap), at * (row + gap), wide, row);
        }
        return new(tiles, rows * row + gap * (rows - 1));
    }

    /// <summary>
    /// The tile under a point, or the nearest one. The tiles depend only on the count, so the place under the pointer
    /// stays the same while the pieces make room.
    /// </summary>
    internal static int Nearest(IReadOnlyList<Tile> tiles, float x, float y)
    {
        int best = 0;
        for (int i = 1; i < tiles.Count; i++)
            if (tiles[i].Away(x, y) < tiles[best].Away(x, y)) best = i;
        return best;
    }
}
