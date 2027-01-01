using FamilyScreensaver.Core.Layouts;

namespace FamilyScreensaver.Tests;

public class MosaicGridTests
{
    [Theory]
    [InlineData(1920, 1080, 3, 3, 4)]   // 1080p: 3 rows
    [InlineData(3840, 2160, 3, 3, 4)]   // 4K at 100%: still 3 rows, bigger cells
    [InlineData(1920, 1080, 6, 6, 7)]
    [InlineData(1080, 1920, 3, 3, 1)]   // portrait monitor
    public void Dimensions_FollowTheRowsSetting(double w, double h, int rowsSetting, int rows, int cols)
    {
        Assert.Equal((rows, cols), MosaicGrid.Dimensions(w, h, rowsSetting));
    }

    [Fact]
    public void Dimensions_ZeroSize_IsOneCell()
    {
        Assert.Equal((1, 1), MosaicGrid.Dimensions(0, 0, 3));
    }

    [Theory]
    [InlineData(1920, 1080, 2)]
    [InlineData(1920, 1080, 3)]
    [InlineData(3840, 2160, 4)]
    [InlineData(1920, 1080, 6)]
    public void Cells_CoverTheScreenWithoutOverlapping(double w, double h, int rows)
    {
        const double gap = 6;
        for (int seed = 0; seed < 20; seed++)
        {
            IReadOnlyList<CellRect> cells = MosaicGrid.Cells(w, h, gap, rows, new Random(seed));

            // Every cell stays on screen, inside the outer gap.
            foreach (CellRect c in cells)
            {
                Assert.True(c.X >= gap - 1e-6 && c.Y >= gap - 1e-6);
                Assert.True(c.X + c.Width <= w - gap + 1e-6 && c.Y + c.Height <= h - gap + 1e-6);
            }

            // No two cells overlap.
            for (int i = 0; i < cells.Count; i++)
                for (int j = i + 1; j < cells.Count; j++)
                    Assert.False(Overlap(cells[i], cells[j]), $"cells {i} and {j} overlap (seed {seed})");

            // Together they fill the screen apart from the gaps.
            (int r, int cols) = MosaicGrid.Dimensions(w, h, rows);
            double rowHeight = (h - gap * (r + 1)) / r;
            double cellWidth = (w - gap * (cols + 1)) / cols;
            double expected = cols * r * rowHeight * cellWidth + cells.Count(c => c.IsPortrait) * gap * cellWidth;
            Assert.Equal(expected, cells.Sum(c => c.Width * c.Height), 3);
        }
    }

    [Fact]
    public void Cells_AlwaysIncludeALandscapeOne_ForTheClock()
    {
        for (int rows = 1; rows <= 6; rows++)
        {
            for (int seed = 0; seed < 20; seed++)
            {
                Assert.Contains(MosaicGrid.Cells(1080, 1920, 6, rows, new Random(seed)), c => !c.IsPortrait);
                Assert.Contains(MosaicGrid.Cells(1920, 1080, 6, rows, new Random(seed)), c => !c.IsPortrait);
            }
        }
    }

    [Fact]
    public void Cells_IncludePortraits_ShapedLikePortraitPhotos()
    {
        IReadOnlyList<CellRect> cells = MosaicGrid.Cells(1920, 1080, 6, 3, new Random(3));
        CellRect[] portraits = cells.Where(c => c.IsPortrait).ToArray();
        Assert.InRange(portraits.Length, 2, 3); // every other one of 4 columns

        foreach (CellRect p in portraits)
            Assert.InRange(p.Width / p.Height, 0.65, 0.85);   // ≈ 3:4
        foreach (CellRect l in cells.Where(c => !c.IsPortrait))
            Assert.InRange(l.Width / l.Height, 1.3, 1.7);     // ≈ 3:2
    }

    private static bool Overlap(CellRect a, CellRect b) =>
        a.X < b.X + b.Width - 1e-6 && b.X < a.X + a.Width - 1e-6 &&
        a.Y < b.Y + b.Height - 1e-6 && b.Y < a.Y + a.Height - 1e-6;
}
