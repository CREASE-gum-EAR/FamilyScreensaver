using FamilyScreensaver.Core.Layouts;
using FamilyScreensaver.Core.Settings;

namespace FamilyScreensaver.Tests;

public class CascadeRoundTests
{
    private const double Gap = 6;

    private static CascadeRound Round(int levels, int maxTiles = int.MaxValue, bool clock = false, int seed = 1, double w = 1920, double h = 1080, bool place = false) =>
        new(w, h, Gap, levels, maxTiles, clock, place, new Random(seed));

    private static int Finish(CascadeRound round)
    {
        int splits = 0;
        while (round.Split() is not null)
            splits++;
        return splits;
    }

    [Theory]
    [InlineData(1920, 1080)]
    [InlineData(1080, 1920)]
    public void Split_LargestFirst_AlternatingShapes_InsideTheParent(double w, double h)
    {
        CascadeRound round = Round(5, w: w, h: h);
        bool rootPortrait = h > w;
        int level = 0;
        while (round.Split() is var (parent, children))
        {
            Assert.True(parent.Level >= level, "a smaller tile split before a larger one");
            level = parent.Level;
            foreach (CascadeTile child in children)
            {
                Assert.Equal(parent.Level + 1, child.Level);
                Assert.Equal(rootPortrait ^ child.Level % 2 == 1, child.IsPortrait);
                Assert.InRange(child.Rect.X, parent.Rect.X, parent.Rect.X + parent.Rect.Width - child.Rect.Width + 0.01);
                Assert.InRange(child.Rect.Y, parent.Rect.Y, parent.Rect.Y + parent.Rect.Height - child.Rect.Height + 0.01);
            }
            (CascadeTile first, CascadeTile second) = (children[0], children[1]);
            Assert.True(second.Rect.X >= first.Rect.X + first.Rect.Width + Gap - 0.01 || second.Rect.Y >= first.Rect.Y + first.Rect.Height + Gap - 0.01);
        }
        Assert.Equal(32, round.Tiles.Count);
        Assert.Equal(0, round.SplitsLeft);
        Assert.True(round.Tiles.Sum(t => t.Rect.Width * t.Rect.Height) > w * h * 0.93);
    }

    [Theory]
    [InlineData(2, 4)]
    [InlineData(4, 16)]
    [InlineData(10, 1024)]
    public void Levels_SetHowManyPhotosItEndsWith(int levels, int tiles)
    {
        CascadeRound round = Round(levels);
        Assert.Equal(tiles, round.TotalTiles);
        Assert.Equal(tiles - CascadeRound.StartTiles, Finish(round));
    }

    [Fact]
    public void Start_IsAPortraitAndTwoLandscapes_OnEitherSide()
    {
        var sides = new HashSet<bool>();
        for (int seed = 0; seed < 20; seed++)
        {
            CascadeRound round = Round(5, clock: true, seed: seed);
            CascadeTile portrait = Assert.Single(round.Tiles, t => t.IsPortrait);
            Assert.Equal(3, round.Tiles.Count);
            sides.Add(portrait.Rect.X == 0);
        }
        Assert.Equal(2, sides.Count);
    }

    [Fact]
    public void Split_OrderVaries()
    {
        var orders = new HashSet<string>();
        for (int seed = 0; seed < 20; seed++)
        {
            CascadeRound round = Round(4, seed: seed);
            var order = new List<string>();
            while (round.Split() is var (parent, _))
                order.Add($"{parent.Rect.X:0},{parent.Rect.Y:0}");
            orders.Add(string.Join(" ", order));
        }
        Assert.True(orders.Count > 15);
    }

    [Fact]
    public void SmallOuting_StopsAtItsNumberOfPhotos()
    {
        for (int photos = 1; photos <= 20; photos++)
        {
            CascadeRound round = Round(4, maxTiles: photos, clock: true);
            Finish(round);
            Assert.Equal(round.TotalTiles, round.Tiles.Count);
            Assert.Equal(Math.Min(photos, 16), round.Tiles.Count);
            Assert.Equal(photos >= 3, round.Tiles.Any(t => t.Card == CascadeCard.Clock));
        }
    }

    [Theory]
    [InlineData(1920, 1080)]
    [InlineData(1080, 1920)]
    public void Clock_IsInOneLandscapeTile_ThatStays(double w, double h)
    {
        for (int levels = 3; levels <= SettingLimits.CascadeLevelsMax; levels++)
        {
            for (int seed = 0; seed < 20; seed++)
            {
                CascadeRound round = Round(levels, clock: true, seed: seed, w: w, h: h);
                while (round.Split() is var (parent, _))
                    Assert.False(parent.Card == CascadeCard.Clock);
                CascadeTile clock = Assert.Single(round.Tiles, t => t.Card == CascadeCard.Clock);
                Assert.False(clock.IsPortrait);
                Assert.True(clock.Rect.Height > 150, "too small to read");
                Assert.Equal(round.TotalTiles, round.Tiles.Count);
            }
        }
    }

    [Theory]
    [InlineData(1920, 1080)]
    [InlineData(1080, 1920)]
    public void PlaceCard_IsAlwaysOnScreen_InALandscapeTile(double w, double h)
    {
        for (int levels = 2; levels <= 7; levels++)
        {
            foreach (int photos in new[] { 3, 4, 5, 6, 7, 8, 9, 10, 13, 20, 1000 })
            {
                for (int seed = 0; seed < 10; seed++)
                {
                    CascadeRound round = Round(levels, photos, clock: true, seed: seed, w: w, h: h, place: true);
                    CascadeTile card = Assert.Single(round.Tiles, t => t.Card == CascadeCard.Place);
                    double startHeight = card.Rect.Height;
                    while (round.Split() is not null)
                    {
                        card = Assert.Single(round.Tiles, t => t.Card == CascadeCard.Place);
                        Assert.False(card.IsPortrait);
                        Assert.True(card.Rect.Height > 150, "too small to read");
                        Assert.True(round.Tiles.Count(t => t.Card == CascadeCard.Clock) <= 1);
                    }
                    Assert.Equal(round.TotalTiles, round.Tiles.Count); // every photo of a small outing gets a place
                    if (photos < 1 << levels && levels < 4)
                        Assert.InRange(round.TotalTiles, Math.Min(photos, 3), photos);
                    if (levels >= 5 && photos == 1000)
                        Assert.True(card.Rect.Height < startHeight * 0.6, "the card's tile never split");
                    double covered = round.Tiles.Sum(t => t.Rect.Width * t.Rect.Height);
                    Assert.True(covered > w * h * 0.88);
                }
            }
        }
    }

    [Fact]
    public void Waits_GetShorterWithEachLevel_NotEachSplit()
    {
        Assert.Equal(4, CascadeRound.SecondsBefore(1, 4, 10)); // the first split
        Assert.Equal(3.6, CascadeRound.SecondsBefore(2, 4, 10), 6);
        Assert.Equal(3.24, CascadeRound.SecondsBefore(3, 4, 10), 6);
        Assert.Equal(CascadeRound.ShortestSeconds, CascadeRound.SecondsBefore(9, 4, 50));
        Assert.Equal(4, CascadeRound.SecondsBefore(9, 4, 0)); // 0 = a steady pace
    }

    [Fact]
    public void Settings_DefaultAndClamp()
    {
        var s = new AppSettings();
        Assert.Equal((5, 15), (s.CascadeLevels, s.CascadeSpeedUpPercent));
        s.CascadeLevels = 50;
        s.CascadeSpeedUpPercent = -5;
        s.Normalize();
        Assert.Equal((SettingLimits.CascadeLevelsMax, 0), (s.CascadeLevels, s.CascadeSpeedUpPercent));
    }
}
