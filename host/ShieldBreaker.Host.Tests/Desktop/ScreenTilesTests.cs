using ShieldBreaker.Host.Desktop;

namespace ShieldBreaker.Host.Tests.Desktop;

/// <summary>How the pieces share the page in the editor, as on the tablet.</summary>
public sealed class ScreenTilesTests
{
    private const float Gap = 4;

    [Theory]
    [InlineData(false, 584, 880)]
    [InlineData(true, 944, 520)]
    public void RowsHaveNoHoleAndNeverOverlap(bool landscape, float width, float height)
    {
        for (int count = 1; count <= ScreenLayout.MostPieces; count++)
        {
            var page = ScreenTiles.Arrange(count, width, height, landscape, Gap);
            Assert.Equal(count, page.Tiles.Count);
            foreach (var row in page.Tiles.GroupBy(tile => tile.Y))
            {
                Assert.Equal(0, row.Min(tile => tile.X), .01f);
                Assert.Equal(width, row.Max(tile => tile.Right), .01f);
                Assert.Equal(width, row.Sum(tile => tile.Width) + Gap * (row.Count() - 1), .01f);
                Assert.All(row, tile => Assert.True(tile.Height >= ScreenTiles.LowestRow));
            }
            var tiles = page.Tiles;
            Assert.DoesNotContain(tiles, a => tiles.Any(b => a != b && a.X < b.Right - .01f && b.X < a.Right - .01f &&
                a.Y < b.Bottom - .01f && b.Y < a.Bottom - .01f));
            Assert.Equal(height, page.Height, .01f);
        }
    }

    [Fact]
    public void OnePieceTakesAllAndTwoShareIt()
    {
        Assert.Equal(new Tile(0, 0, 600, 900), Assert.Single(ScreenTiles.Arrange(1, 600, 900, false, Gap).Tiles));
        Assert.Equal([new(0, 0, 600, 448), new(0, 452, 600, 448)], ScreenTiles.Arrange(2, 600, 900, false, Gap).Tiles);
        Assert.Equal([new(0, 0, 448, 500), new(452, 0, 448, 500)], ScreenTiles.Arrange(2, 900, 500, true, Gap).Tiles);
    }

    [Theory]
    [InlineData(false, new[] { 1, 1, 1, 2, 2, 2, 2, 2, 3, 3 })]
    [InlineData(true, new[] { 1, 2, 3, 2, 3, 3, 3, 3, 3, 4 })]
    public void TheCountPicksTheColumns(bool landscape, int[] columns) =>
        Assert.Equal(columns, Enumerable.Range(1, 10).Select(count => ScreenTiles.Columns(count, landscape)));

    [Fact]
    public void APageThatCannotFitKeepsTheRowsHighEnoughToTouch()
    {
        var page = ScreenTiles.Arrange(24, 600, 300, false, Gap);
        Assert.All(page.Tiles, tile => Assert.Equal(ScreenTiles.LowestRow, tile.Height));
        Assert.True(page.Height > 300);
        Assert.Empty(ScreenTiles.Arrange(0, 600, 300, false, Gap).Tiles);
    }

    [Fact]
    public void APointTakesTheTileUnderItOrTheNearest()
    {
        var tiles = ScreenTiles.Arrange(5, 600, 900, false, Gap).Tiles;
        Assert.All(Enumerable.Range(0, 5), i =>
            Assert.Equal(i, ScreenTiles.Nearest(tiles, tiles[i].X + 5, tiles[i].Y + 5)));
        Assert.Equal(0, ScreenTiles.Nearest(tiles, -50, -50));
        Assert.Equal(4, ScreenTiles.Nearest(tiles, 700, 1000));
    }
}
