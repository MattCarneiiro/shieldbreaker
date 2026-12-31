namespace ShieldBreaker.Host.Desktop;

/// <summary>The place of one piece on the page, in the units of the page.</summary>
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

/// <summary>The least room that a piece needs.</summary>
internal readonly record struct Need(int Width, int Height);

/// <summary>One row of the page: how many pieces share its width, and its height.</summary>
internal readonly record struct PlanRow(int Count, int Height);

internal sealed record ScreenPlan(IReadOnlyList<PlanRow> Rows, bool Scrolls);

/// <summary>
/// Shares the page among the pieces exactly as the tablet does. <see cref="Plan"/> is arrange() of ScreenPlan.kt, and
/// the tests of both sides check the same rows. The room is the one of a SHIELD Tablet K1 in full screen, in its
/// pixels, so that the drawn tablet and the real one agree.
/// </summary>
internal static class ScreenTiles
{
    // A screen of 600 by 960 dp at two pixels each. The margins are those of stage.xml.
    private const int Dp = 2, Short = 600, Long = 960, Side = 18, Header = 60, Tabs = 52, Bottom = 10;
    private const int MostPlans = 512;

    // A tile looks best a little wider than it is high.
    private const float BestShape = 1.4f;

    private static readonly Dictionary<string, ScreenPlan> plans = new(StringComparer.Ordinal);

    /// <summary>The least room of a piece in dp, as need() of ScreenView.kt.</summary>
    internal static Need NeedOf(string pieceId) => pieceId switch
    {
        "tool:volume" => new(280, 100),
        "live:pc" => new(250, 150),
        _ when pieceId.StartsWith("live:", StringComparison.Ordinal) => new(180, 100),
        _ => new(136, 72)
    };

    /// <summary>The rows of these pieces on the tablet. The window asks for the same ones again and again.</summary>
    internal static ScreenPlan PlanOf(IReadOnlyList<string> pieces, bool landscape, bool tabs)
    {
        var needs = pieces.Select(NeedOf).ToArray();
        string key = $"{landscape}{tabs}{string.Join(',', needs.Select(need => need.Width))}";
        lock (plans)
        {
            if (plans.TryGetValue(key, out var known)) return known;
            if (plans.Count >= MostPlans) plans.Clear();
            int width = (landscape ? Long : Short) - Side * 2;
            int height = (landscape ? Short : Long) - Header - Bottom - (tabs ? Tabs : 0);
            return plans[key] = Plan([.. needs.Select(need => new Need(need.Width * Dp, need.Height * Dp))],
                width * Dp, height * Dp, Dp, 112 * Dp);
        }
    }

    /// <summary>
    /// The tiles of a page in a drawn area. The heights keep their shares, and a page that scrolls on the tablet is
    /// drawn whole.
    /// </summary>
    internal static IReadOnlyList<Tile> Arrange(IReadOnlyList<string> pieces, float width, float height, bool landscape,
        bool tabs, float gap)
    {
        if (pieces.Count == 0) return [];
        var rows = PlanOf(pieces, landscape, tabs).Rows;
        float share = (height - gap * (rows.Count - 1)) / rows.Sum(row => row.Height), top = 0;
        var tiles = new List<Tile>(pieces.Count);
        foreach (var row in rows)
        {
            float wide = (width - gap * (row.Count - 1)) / row.Count, high = row.Height * share;
            for (int i = 0; i < row.Count; i++) tiles.Add(new(i * (wide + gap), top, wide, high));
            top += high + gap;
        }
        return tiles;
    }

    /// <summary>
    /// Where a held piece goes among the others: the place whose tile is at the point, or the nearest one. Each place
    /// can give the page other rows, so <paramref name="now"/> stays while its tile still has the point.
    /// </summary>
    internal static int Place(IReadOnlyList<string> others, string held, int? now, float x, float y, float width,
        float height, bool landscape, bool tabs, float gap)
    {
        // A full page takes no more. The place is then only where the piece hovers.
        int most = Math.Min(others.Count, ScreenLayout.MostPieces - 1);
        float Away(int at) =>
            Arrange([.. others.Take(at), held, .. others.Skip(at).Take(most - at)], width, height, landscape, tabs, gap)[at]
                .Away(x, y);
        if (now is { } same && same <= most && Away(same) == 0) return same;
        return Enumerable.Range(0, most + 1).MinBy(Away);
    }

    /// <summary>The tile above or below another one that shares the most width with it, or the same without one.</summary>
    internal static int Beside(IReadOnlyList<Tile> tiles, int at, bool down)
    {
        var from = tiles[at];
        var rows = tiles.Select(tile => tile.Y).Where(y => down ? y > from.Y : y < from.Y).ToArray();
        if (rows.Length == 0) return at;
        float row = down ? rows.Min() : rows.Max();
        return Enumerable.Range(0, tiles.Count).Where(i => tiles[i].Y == row).MaxBy(i =>
            Math.Min(tiles[i].Right, from.Right) - Math.Max(tiles[i].X, from.X));
    }

    /// <summary>
    /// Lays the pieces out, in their order, in rows that always fill the width, so there is never a hole. The rows
    /// share the height when everything fits, with the shapes of the pieces close to the best one. When not even the
    /// densest arrangement fits, the rows get a <paramref name="comfort"/> height and the page scrolls.
    /// </summary>
    internal static ScreenPlan Plan(IReadOnlyList<Need> needs, int width, int height, int gap = 0, int comfort = 0)
    {
        int count = needs.Count;
        if (count == 0) return new([], false);

        int Widest(int from, int size)
        {
            int most = 0;
            for (int i = from; i < from + size; i++) most = Math.Max(most, needs[i].Width);
            return most;
        }
        int Least(int from, int size)
        {
            int most = 0;
            for (int i = from; i < from + size; i++) most = Math.Max(most, needs[i].Height);
            return most;
        }
        bool Fits(int from, int size) => size == 1 || size * Widest(from, size) <= width;

        // The lowest total height: the arrangement that fits when any one does. Even rows win a tie.
        int[] lowest = new int[count + 1], spread = new int[count + 1], take = new int[count];
        for (int from = count - 1; from >= 0; from--)
        {
            lowest[from] = int.MaxValue;
            for (int size = 1; from + size <= count && Fits(from, size); size++)
            {
                int total = lowest[from + size] + Least(from, size) + gap;
                int uneven = spread[from + size] + size * size;
                if (total > lowest[from] || total == lowest[from] && uneven >= spread[from]) continue;
                (lowest[from], spread[from], take[from]) = (total, uneven, size);
            }
        }
        var densest = new List<int>();
        for (int from = 0; from < count; from += take[from]) densest.Add(take[from]);

        int[] Mins(IReadOnlyList<int> sizes)
        {
            var result = new int[sizes.Count];
            for (int i = 0, from = 0; i < sizes.Count; from += sizes[i++]) result[i] = Least(from, sizes[i]);
            return result;
        }

        if (lowest[0] > height)
            return new([.. densest.Zip(Mins(densest), (size, least) => new PlanRow(size, Math.Max(least, comfort)))], true);

        // Each row is at least as high as its pieces need, and the rest of the height goes to the lowest ones first.
        int[] Heights(IReadOnlyList<int> sizes)
        {
            int[] mins = Mins(sizes);
            int room = height - gap * sizes.Count, low = 0, high = room;
            while (low < high)
            {
                int level = (low + high + 1) / 2;
                if (mins.Sum(least => (long)Math.Max(least, level)) <= room) low = level;
                else high = level - 1;
            }
            int[] result = [.. mins.Select(least => Math.Max(least, low))];
            int left = room - result.Sum();
            for (int i = 0; i < result.Length; i++)
            {
                if (left <= 0 || result[i] != low) continue;
                result[i]++;
                left--;
            }
            return result;
        }

        float Shape(int size, int rowHeight)
        {
            float off = (float)Math.Log((float)width / size / Math.Max(1, rowHeight) / BestShape);
            return off * off;
        }

        // For each number of rows, the split whose tiles have the best shape at equal heights.
        List<int>? Split(int rows)
        {
            float even = (float)count / rows;
            int rowHeight = Math.Max(1, height / rows);
            var cost = new float[rows + 1, count + 1];
            var pick = new int[rows, count];
            for (int row = 0; row <= rows; row++)
                for (int from = 0; from <= count; from++) cost[row, from] = float.MaxValue;
            cost[rows, count] = 0;
            for (int row = rows - 1; row >= 0; row--)
                for (int from = count - 1; from >= 0; from--)
                    for (int size = 1; from + size <= count && Fits(from, size); size++)
                    {
                        float rest = cost[row + 1, from + size];
                        if (rest == float.MaxValue) continue;
                        // The last terms prefer even rows, and the fuller ones at the end.
                        float total = rest + size * Shape(size, rowHeight) + .15f * (size - even) * (size - even) -
                            .001f * row * size;
                        if (total < cost[row, from]) (cost[row, from], pick[row, from]) = (total, size);
                    }
            if (cost[0, 0] == float.MaxValue) return null;
            var sizes = new List<int>();
            for (int row = 0, from = 0; row < rows; from += sizes[row++]) sizes.Add(pick[row, from]);
            return sizes;
        }

        List<int> best = densest;
        float score = float.MaxValue;
        foreach (var sizes in Enumerable.Range(1, count).Select(Split).OfType<List<int>>().Append(densest))
        {
            int[] tall = Heights(sizes);
            if (tall.Sum() + gap * sizes.Count > height) continue;
            double sum = 0;
            for (int i = 0; i < sizes.Count; i++) sum += sizes[i] * Shape(sizes[i], tall[i]);
            float total = (float)sum / count;
            if (total >= score) continue;
            (score, best) = (total, sizes);
        }
        return new([.. best.Zip(Heights(best), (size, tall) => new PlanRow(size, tall))], false);
    }
}
