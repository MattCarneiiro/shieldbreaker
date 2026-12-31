using ShieldBreaker.Host.Desktop;

namespace ShieldBreaker.Host.Tests.Desktop;

/// <summary>How the pieces share the page in the editor, as on the tablet.</summary>
public sealed class ScreenTilesTests
{
    private const float Gap = 4;
    private static readonly string[] Mixed = ["tool:volume", "program:x", "live:pc", "live:clock", "tool:agents"];

    private static string[] Pieces(int count, bool mixed = false) =>
        [.. Enumerable.Range(0, count).Select(i => mixed ? Mixed[i % 5] : "program:x")];

    /// <summary>
    /// The pieces in each row for 1 to 24 pieces, and an s where the tablet scrolls. ScreenPlanTest.kt has the same
    /// table, so a change of one side alone fails.
    /// </summary>
    [Theory]
    [InlineData(false, false, false, "1 11 111 112 122 1122 1222 2222 2223 22222 22223 22233 22333 222233 " +
        "222333 223333 233333 333333 333334 2333333 3333333 3333334 3333344 3333444")]
    [InlineData(false, false, true, "1 11 111 112 122 1122 1222 2222 12222 22222 122222 222222 1222222 2222222 " +
        "22122222s 22222222s 221222222s 222222222s 2212222222s 2222222222s 22122222222s 22222222222s 221222222222s 222222222222s")]
    [InlineData(false, true, false, "1 11 111 112 122 222 1222 2222 2223 22222 22223 22233 22333 23333 " +
        "33333 223333 233333 333333 333334 333344 3333333 3333334 3333344 3333444")]
    [InlineData(false, true, true, "1 11 111 112 122 222 1222 2222 12222 22222 122222 222222 2212222 2222222s " +
        "22122222s 22222222s 221222222s 222222222s 2212222222s 2222222222s 22122222222s 22222222222s 221222222222s 222222222222s")]
    [InlineData(true, false, false, "1 2 12 22 23 33 34 233 333 334 344 444 445 455 " +
        "555 4444 4445 4455 4555 5555 5556 5566 5666 6666")]
    [InlineData(true, false, true, "1 2 12 22 23 33 223 233 333 2233 2333 3333 33133s 23333s " +
        "33333s 331333s 233333s 333333s 3313333s 2333333s 3333333s 33133333s 23333333s 33333333s")]
    [InlineData(true, true, false, "1 2 12 22 23 33 34 44 333 334 344 444 445 455 " +
        "555 556 4445 4455 4555 5555 5556 5566 5666 6666")]
    [InlineData(true, true, true, "1 2 12 22 23 33 223 233 333 3313 2333s 3333s 33133s 23333s " +
        "33333s 331333s 233333s 333333s 3313333s 2333333s 3333333s 33133333s 23333333s 33333333s")]
    public void TheRowsAreThoseOfTheTablet(bool landscape, bool tabs, bool mixed, string rows) =>
        Assert.Equal(rows, string.Join(' ', Enumerable.Range(1, ScreenLayout.MostPieces).Select(count =>
        {
            var plan = ScreenTiles.PlanOf(Pieces(count, mixed), landscape, tabs);
            return string.Concat(plan.Rows.Select(row => row.Count)) + (plan.Scrolls ? "s" : "");
        })));

    [Theory]
    [InlineData(false, 584, 880)]
    [InlineData(true, 944, 520)]
    public void RowsHaveNoHoleAndNeverOverlap(bool landscape, float width, float height)
    {
        for (int count = 1; count <= ScreenLayout.MostPieces * 2; count++)
        {
            bool mixed = count > ScreenLayout.MostPieces;
            int pieces = mixed ? count - ScreenLayout.MostPieces : count;
            var tiles = ScreenTiles.Arrange(Pieces(pieces, mixed), width, height, landscape, false, Gap);
            Assert.Equal(pieces, tiles.Count);
            foreach (var row in tiles.GroupBy(tile => tile.Y))
            {
                Assert.Equal(0, row.Min(tile => tile.X), .01f);
                Assert.Equal(width, row.Max(tile => tile.Right), .01f);
                Assert.Equal(width, row.Sum(tile => tile.Width) + Gap * (row.Count() - 1), .01f);
            }
            Assert.DoesNotContain(tiles, a => tiles.Any(b => a != b && a.X < b.Right - .01f && b.X < a.Right - .01f &&
                a.Y < b.Bottom - .01f && b.Y < a.Bottom - .01f));
            Assert.Equal(height, tiles[^1].Bottom, .05f);
        }
    }

    [Fact]
    public void OnePieceTakesAllAndTwoShareIt()
    {
        Assert.Equal(new Tile(0, 0, 600, 900), Assert.Single(ScreenTiles.Arrange(Pieces(1), 600, 900, false, false, Gap)));
        Assert.Equal([new(0, 0, 448, 500), new(452, 0, 448, 500)],
            ScreenTiles.Arrange(Pieces(2), 900, 500, true, false, Gap));
        Assert.Empty(ScreenTiles.Arrange([], 600, 300, false, false, Gap));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AHeldPieceGoesWhereThePointIsAndStaysThere(bool landscape)
    {
        float width = landscape ? 944 : 584, height = landscape ? 520 : 880;
        for (int count = 0; count < ScreenLayout.MostPieces; count++)
        {
            var others = Pieces(count, mixed: true);
            foreach (string held in new[] { "tool:volume", "program:held" })
            {
                int? now = null;
                for (float y = 5; y < height; y += 97)
                    for (float x = 5; x < width; x += 113)
                    {
                        int at = ScreenTiles.Place(others, held, now, x, y, width, height, landscape, false, Gap);
                        Assert.InRange(at, 0, count);
                        // The page as it now shows gives the same answer, so nothing jumps back and forth.
                        Assert.Equal(at, ScreenTiles.Place(others, held, at, x, y, width, height, landscape, false, Gap));
                        now = at;
                    }
            }
        }
    }

    [Fact]
    public void APointOutsideTakesTheNearestPlaceAndAFullPageKeepsItsSize()
    {
        var others = Pieces(4);
        Assert.Equal(0, ScreenTiles.Place(others, "program:held", null, -50, -50, 600, 900, false, false, Gap));
        Assert.Equal(4, ScreenTiles.Place(others, "program:held", null, 700, 1000, 600, 900, false, false, Gap));
        Assert.Equal(23, ScreenTiles.Place(Pieces(24), "program:held", null, 700, 1000, 600, 900, false, false, Gap));
    }

    [Fact]
    public void UpAndDownGoToThePieceThatIsThere()
    {
        // Rows of 1, 2 and 2.
        var tiles = ScreenTiles.Arrange(Pieces(5), 600, 900, false, false, Gap);
        Assert.Equal([1, 3, 4, 3, 4], Enumerable.Range(0, 5).Select(i => ScreenTiles.Beside(tiles, i, down: true)));
        Assert.Equal([0, 0, 0, 1, 2], Enumerable.Range(0, 5).Select(i => ScreenTiles.Beside(tiles, i, down: false)));
    }
}
