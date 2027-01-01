using FamilyScreensaver.Core.Layouts;
using FamilyScreensaver.Core.Settings;

namespace FamilyScreensaver.Tests;

public class CollageWallModelTests
{
    private static CollageWallModel Create(double w = 1920, double h = 1080, int rows = 3) => new(w, h, gap: 6, rows, new Random(7));

    [Theory]
    [InlineData(1080, 3)]
    [InlineData(2160, 3)]  // 4K at 100%: still the chosen number of rows, just bigger
    [InlineData(2160, 6)]
    [InlineData(400, 2)]
    public void LaneCount_IsTheRowsSetting_OnAnyScreen(double height, int rows)
    {
        CollageWallModel m = Create(1920, height, rows);
        Assert.Equal(rows, m.LaneCount);
        Assert.Equal((height - 6 * (rows + 1)) / rows, m.LaneHeight, 6);
    }

    [Fact]
    public void Lanes_FillTheHeightWithGaps()
    {
        var m = Create();
        Assert.Equal(6, m.LaneTop(0), 6);
        double bottom = m.LaneTop(m.LaneCount - 1) + m.LaneHeight;
        Assert.Equal(1080 - 6, bottom, 6);
    }

    [Fact]
    public void TileWidth_KeepsAspectWithinLimits()
    {
        var m = Create();
        Assert.Equal(m.LaneHeight * 1.5, m.TileWidth(1.5), 6);
        Assert.Equal(m.LaneHeight * CollageWallModel.MaxAspect, m.TileWidth(10), 6);     // panorama
        Assert.Equal(m.LaneHeight * CollageWallModel.MinAspect, m.TileWidth(0.2), 6);    // very tall
        Assert.Equal(m.LaneHeight * 1.5, m.TileWidth(double.NaN), 6);                    // unknown
    }

    [Fact]
    public void Filling_PicksShortestLaneUntilScreenIsCovered()
    {
        var m = Create();
        Assert.False(m.IsFilled);

        int placed = 0;
        int lane;
        while ((lane = m.LaneNeedingTile(lookAhead: 0)) >= 0)
        {
            // The chosen lane is never longer than another lane that still needs tiles.
            for (int other = 0; other < m.LaneCount; other++)
                Assert.True(m.Tail(lane) <= m.Tail(other) || m.Tail(other) >= m.ViewportWidth);
            m.Place(lane, m.TileWidth(1.33));
            placed++;
        }

        Assert.True(m.IsFilled);
        Assert.InRange(placed, 9, 20);
    }

    [Fact]
    public void Place_AddsGapBetweenTiles()
    {
        var m = Create();
        double tail = m.Tail(0);
        double x1 = m.Place(0, 100);
        double x2 = m.Place(0, 100);
        Assert.Equal(tail + 6, x1, 6);
        Assert.Equal(x1 + 100 + 6, x2, 6);
    }

    [Fact]
    public void Scrolling_MakesTilesOffscreenAndLanesNeedMore()
    {
        var m = Create();
        int lane;
        while ((lane = m.LaneNeedingTile(0)) >= 0)
            m.Place(lane, 300);

        Assert.False(m.IsOffscreen(0, 300));
        m.Advance(400);
        Assert.True(m.IsOffscreen(0, 300));
        Assert.False(m.IsVisible(0, 300));
        Assert.True(m.LaneNeedingTile(0) >= 0);
    }

    [Fact]
    public void Rebase_ShiftsOffsetAndTails()
    {
        var m = Create();
        m.Place(0, 500);
        m.Advance(1000);
        double tail = m.Tail(0);
        m.Rebase(800);
        Assert.Equal(200, m.Offset, 6);
        Assert.Equal(tail - 800, m.Tail(0), 6);
    }

    [Theory]
    [InlineData(1, 10)]
    [InlineData(3, 40)]
    [InlineData(10, 145)]
    [InlineData(0, 10)]
    [InlineData(99, 145)]
    public void Speed(int setting, double pixelsPerSecond)
    {
        Assert.Equal(pixelsPerSecond, CollageWallModel.PixelsPerSecond(setting));
    }
}

public class CollageWallClockTests
{
    [Theory]
    [InlineData(1920, 1080, 2)]
    [InlineData(1920, 1080, 3)]
    [InlineData(1920, 1080, 6)]
    public void Clock_ComesBackSoonAfterItLeaves_AndNeverTwice(double width, double height, int rows)
    {
        var random = new Random(3);
        var m = new CollageWallModel(width, height, gap: 6, rows, new Random(7));
        var clocks = new List<(double X, double Width)>();
        void Fill()
        {
            for (int lane; (lane = m.LaneNeedingTile(m.LaneHeight * 2)) >= 0;)
            {
                if (m.CardDue(lane))
                    clocks.Add((m.PlaceCard(lane, m.TileWidth(0.72)), m.TileWidth(0.72)));
                else
                    m.Place(lane, m.TileWidth(0.6 + random.NextDouble() * 1.4));
            }
        }

        int none = 0, several = 0;
        const int Steps = 20_000;
        for (int i = 0; i < Steps; i++)
        {
            Fill();
            int visible = clocks.Count(c => m.IsVisible(c.X, c.Width));
            none += visible == 0 ? 1 : 0;
            several += visible > 1 ? 1 : 0;
            m.Advance(5);
            if (m.Offset > 10_000) // long runs shift the coordinates; clocks must keep coming
            {
                double amount = m.Offset;
                m.Rebase(amount);
                clocks = clocks.Select(c => (c.X - amount, c.Width)).ToList();
            }
        }
        Assert.Equal(0, several);
        Assert.InRange(none, 0, Steps / 5);
    }
}

public class StackPlacementTests
{
    [Fact]
    public void Drops_StayOnScreen_AndTiltWithinLimit()
    {
        var random = new Random(3);
        var recent = new List<(double, double)>();
        for (int i = 0; i < 200; i++)
        {
            StackDrop d = StackPlacement.Choose(1920, 1080, 400, 460, recent, random);
            Assert.InRange(d.CenterX, 200, 1720);
            Assert.InRange(d.CenterY, 230, 850);
            Assert.InRange(d.Angle, -StackPlacement.MaxAngle, StackPlacement.MaxAngle);
            recent.Add((d.CenterX, d.CenterY));
            if (recent.Count > 5)
                recent.RemoveAt(0);
        }
    }

    [Fact]
    public void Drops_AvoidRecentSpots()
    {
        var random = new Random(11);
        var recent = new List<(double X, double Y)> { (500, 500) };
        double total = 0;
        for (int i = 0; i < 100; i++)
        {
            StackDrop d = StackPlacement.Choose(1920, 1080, 400, 460, recent, random);
            total += Math.Sqrt(Math.Pow(d.CenterX - 500, 2) + Math.Pow(d.CenterY - 500, 2));
        }
        // Uniform placement would average roughly 600 px from (500, 500); avoiding it pushes that well up.
        Assert.True(total / 100 > 800, $"average distance {total / 100:0}");
    }

    [Theory]
    [InlineData(1920, 1080, 2)]
    [InlineData(1920, 1080, 3)]
    [InlineData(1920, 1080, 6)]
    [InlineData(1080, 1920, 3)]
    public void Pile_CoversNearlyAllOfTheBackground(double width, double height, int rows)
    {
        var random = new Random(5);
        double[] shapes = { 1.5, 1.5, 0.75, 1.78, 1.33, 0.56 };
        double photoHeight = StackPlacement.PhotoHeight(height, rows);
        (double typicalWidth, double typicalHeight) = StackPlacement.PhotoSize(1.5, photoHeight, width);
        int max = StackPlacement.MaxPile(width, height, typicalWidth, typicalHeight);
        var pile = new List<StackPhoto>();
        var recent = new List<(double, double)>();
        double total = 0, worst = 0;
        for (int i = 0; i < max + 100; i++)
        {
            if (pile.Count >= max)
                pile.RemoveAt(StackPlacement.ChooseRemoval(width, height, pile));
            (double w, double h) = StackPlacement.PhotoSize(shapes[random.Next(shapes.Length)], photoHeight, width);
            StackDrop d = StackPlacement.Choose(width, height, w, h, recent, random, pile);
            pile.Add(new StackPhoto(d.CenterX, d.CenterY, w, h, d.Angle));
            recent.Add((d.CenterX, d.CenterY));
            if (recent.Count > 6)
                recent.RemoveAt(0);
            if (i >= max)
            {
                double bare = StackPlacement.BareShare(width, height, pile);
                total += bare;
                worst = Math.Max(worst, bare);
            }
        }
        Assert.True(total / 100 < 0.03 && worst < 0.06, $"{max} photos: background shows on {total / 100:P1} on average, {worst:P1} at worst");
    }

    [Fact]
    public void PhotoLargerThanScreen_IsCentered()
    {
        StackDrop d = StackPlacement.Choose(300, 200, 400, 460, Array.Empty<(double, double)>(), new Random(1));
        Assert.Equal(150, d.CenterX, 6);
        Assert.Equal(100, d.CenterY, 6);
    }

    [Theory]
    [InlineData(1920, 1080, 400, 460, 28)]
    [InlineData(300, 200, 400, 460, 4)]
    public void MaxPile_ScalesWithScreen(double w, double h, double cw, double ch, int expected)
    {
        Assert.Equal(expected, StackPlacement.MaxPile(w, h, cw, ch));
    }

    [Theory]
    [InlineData(1080, 3, 396)]
    [InlineData(2160, 3, 792)]  // 4K at 100%: the same share of the screen as 1080p
    [InlineData(1080, 6, 198)]
    public void PhotoHeight_FollowsTheRowsSetting(double screenHeight, int rows, double expected)
    {
        Assert.Equal(expected, StackPlacement.PhotoHeight(screenHeight, rows), 6);
    }

    [Fact]
    public void PhotoSize_KeepsTheAspectRatio_AndNarrowsPanoramas()
    {
        Assert.Equal((600.0, 400.0), StackPlacement.PhotoSize(1.5, 400, 1920));
        Assert.Equal((300.0, 400.0), StackPlacement.PhotoSize(0.75, 400, 1920));
        (double w, double h) = StackPlacement.PhotoSize(3, 400, 1920);   // 1200 wide would be > 60%
        Assert.Equal(1152, w, 6);
        Assert.Equal(384, h, 6);
    }

    [Theory]
    [InlineData(1, 7)]
    [InlineData(3, 5)]
    [InlineData(10, 2)]
    public void DropInterval(int speed, double seconds)
    {
        Assert.Equal(seconds, StackPlacement.DropIntervalSeconds(speed));
    }
}

public class StyleRotationTests
{
    private static readonly DisplayStyle[] Three = { DisplayStyle.Wall, DisplayStyle.Polaroid, DisplayStyle.CascadeRandom };

    [Fact]
    public void Next_StepsThroughTheChosenStyles()
    {
        Assert.Equal(DisplayStyle.Polaroid, StyleRotation.Next(DisplayStyle.Wall, Three));
        Assert.Equal(DisplayStyle.CascadeRandom, StyleRotation.Next(DisplayStyle.Polaroid, Three));
        Assert.Equal(DisplayStyle.Wall, StyleRotation.Next(DisplayStyle.CascadeRandom, Three));
        Assert.Equal(DisplayStyle.Wall, StyleRotation.Next(DisplayStyle.Mosaic, Three)); // not one of them
    }

    [Fact]
    public void Next_WithOneChosen_StepsThroughAllOfThem()
    {
        DisplayStyle style = DisplayStyle.Mosaic;
        var seen = new List<DisplayStyle>();
        for (int i = 0; i < StyleRotation.Cycle.Count; i++)
            seen.Add(style = StyleRotation.Next(style, new[] { DisplayStyle.Mosaic }));
        Assert.Equal(DisplayStyle.Mosaic, style);
        Assert.Equal(StyleRotation.Cycle.Order(), seen.Order());
    }

    [Fact]
    public void Cycle_HasEveryStyleButRotate()
    {
        Assert.Equal(Enum.GetValues<DisplayStyle>().Where(s => s != DisplayStyle.Rotate).Order(), StyleRotation.Cycle.Order());
    }

    [Fact]
    public void First_MatchesOnEveryMonitor_UnlessTheyreIndependent()
    {
        for (int monitor = 0; monitor < 4; monitor++)
        {
            Assert.Equal(DisplayStyle.Wall, StyleRotation.First(Three, MultiMonitorMode.SameStyle, monitor));
            Assert.Equal(Three[monitor % 3], StyleRotation.First(Three, MultiMonitorMode.Independent, monitor));
            Assert.Equal(DisplayStyle.Moments, StyleRotation.First(new[] { DisplayStyle.Moments }, MultiMonitorMode.Independent, monitor));
        }
    }
}
