using FamilyScreensaver.Core.Layouts;
using FamilyScreensaver.Core.Media;
using FamilyScreensaver.Core.Settings;
using Xunit;

namespace FamilyScreensaver.Tests;

public class MomentsTests
{
    private static readonly DateTime Day = new(2014, 6, 14);

    private static MediaItem Shot(string name, double? lat, double? lon, double hours, string folder = @"C:\p") => new()
    {
        Path = $@"{folder}\{name}.jpg",
        Kind = MediaKind.Photo,
        Latitude = lat,
        Longitude = lon,
        Taken = Day.AddHours(hours),
        TakenFromMetadata = true,
        Width = 4000,
        Height = 3000,
    };

    private static List<MediaItem> ByTime(params MediaItem[] items) => items.OrderBy(i => i.Taken).ToList();

    private static string[] Names(IEnumerable<MediaItem> items) => items.Select(i => Path.GetFileNameWithoutExtension(i.Path)).ToArray();

    [Fact]
    public void Around_IsTheNearbyRunWithNoGapOverAnHour_InTimeOrder()
    {
        var items = ByTime(
            Shot("early", 35.60, -82.55, 7.5),        // 1.5 h before "a": a gap
            Shot("a", 35.60, -82.55, 9),
            Shot("elsewhere", 39.97, -83.00, 9.4),    // same time, another city: skipped, doesn't break the run
            Shot("b", 35.61, -82.56, 9.8),
            Shot("seed", 35.60, -82.55, 10.5),
            Shot("c", 35.59, -82.54, 11.45),          // 57 min after the seed
            Shot("late", 35.60, -82.55, 12.6));       // 69 min after "c": a gap
        int seed = items.FindIndex(i => i.Path.EndsWith("seed.jpg"));

        Assert.Equal(new[] { "a", "b", "seed", "c" }, Names(Moments.Around(items, seed, _ => true)));
    }

    [Fact]
    public void Around_ExcludedItemsStillBridgeGaps()
    {
        var items = ByTime(
            Shot("seed", 35.60, -82.55, 9),
            Shot("hidden", 35.60, -82.55, 9.8),
            Shot("after", 35.60, -82.55, 10.6));      // 1.6 h after the seed, but 48 min after "hidden"
        int hidden = items.FindIndex(i => i.Path.EndsWith("hidden.jpg"));

        Assert.Equal(new[] { "seed", "after" }, Names(Moments.Around(items, 0, i => i != hidden)));
    }

    [Fact]
    public void Around_WithoutGps_UsesTheSeedsFolder()
    {
        var items = ByTime(
            Shot("seed", null, null, 9, @"C:\p\party"),
            Shot("same", null, null, 9.75, @"C:\p\party"),
            Shot("sub", null, null, 9.9, @"C:\p\party\more"),
            Shot("other", 35.60, -82.55, 10, @"C:\p\trip"));

        Assert.Equal(new[] { "seed", "same" }, Names(Moments.Around(items, 0, _ => true)));
    }

    [Fact]
    public void Sample_DrawsOneFromEachTenth_AndKeepsTheSeed()
    {
        List<MediaItem> moment = Enumerable.Range(0, 100).Select(i => Shot($"p{i:00}", 35.6, -82.55, i * 0.005)).ToList();
        var random = new Random(7);
        for (int run = 0; run < 20; run++)
        {
            List<MediaItem> sample = Moments.Sample(moment, moment[37], 10, random);
            Assert.Equal(10, sample.Count);
            Assert.Contains(moment[37], sample);
            for (int k = 0; k < 10; k++)
                Assert.InRange(moment.IndexOf(sample[k]), k * 10, k * 10 + 9); // spans the whole moment, in time order
        }

        Assert.Equal(3, Moments.Sample(moment.Take(3).ToList(), moment[1], 10, random).Count);
    }

    [Theory]
    [InlineData(0)]    // the video is in the seed's stretch
    [InlineData(5)]
    [InlineData(57)]
    [InlineData(99)]
    public void Sample_IncludesAVideo_WhenTheMomentHasOne(int videoIndex)
    {
        List<MediaItem> moment = Enumerable.Range(0, 100).Select(i => Shot($"p{i:00}", 35.6, -82.55, i * 0.005)).ToList();
        moment[videoIndex] = moment[videoIndex] with { Kind = MediaKind.Video };
        MediaItem seed = moment[videoIndex == 0 ? 3 : 0];
        var random = new Random(11);
        for (int run = 0; run < 20; run++)
        {
            List<MediaItem> sample = Moments.Sample(moment, seed, 10, random);
            Assert.Equal(10, sample.Count);
            Assert.Contains(moment[videoIndex], sample);
            Assert.Contains(seed, sample);
            Assert.Equal(10, sample.Distinct().Count());
            Assert.Equal(sample.OrderBy(i => i.Taken), sample);
        }
    }

    [Fact]
    public void Sample_WithSeveralVideos_KeepsAnyAlreadyPicked_AndAddsNoMoreThanOne()
    {
        List<MediaItem> moment = Enumerable.Range(0, 100)
            .Select(i => Shot($"p{i:00}", 35.6, -82.55, i * 0.005) with { Kind = i % 40 == 7 ? MediaKind.Video : MediaKind.Photo })
            .ToList();   // videos at 7, 47, 87
        var random = new Random(2);
        for (int run = 0; run < 30; run++)
        {
            List<MediaItem> sample = Moments.Sample(moment, moment[50], 10, random);
            Assert.InRange(sample.Count(i => i.Kind == MediaKind.Video), 1, 3);
            Assert.Contains(moment[50], sample);
        }
    }

    [Fact]
    public void Sample_OfABigMoment_DiffersFromTimeToTime()
    {
        // The repeat bug: evenly spaced picks gave the same photos (and layout) every time.
        List<MediaItem> moment = Enumerable.Range(0, 300).Select(i => Shot($"p{i:000}", 35.6, -82.55, i * 0.002)).ToList();
        var random = new Random(3);
        var samples = Enumerable.Range(0, 10)
            .Select(_ => string.Join("|", Moments.Sample(moment, moment[150], 12, random).Select(i => i.Path)))
            .ToHashSet();
        Assert.Equal(10, samples.Count);
    }


    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(12)]
    [InlineData(24)]
    public void Arrange_FitsTheArea_WithoutOverlaps_AndFillsMostOfIt(int count)
    {
        var random = new Random(count);
        double[] aspects = Enumerable.Range(0, count).Select(_ => random.Next(3) switch { 0 => 0.75, 1 => 1.5, _ => 1.33 }).ToArray();
        const double W = 1872, H = 964, Gap = 8;

        IReadOnlyList<TileRect> tiles = Moments.Arrange(aspects, W, H, Gap);

        Assert.Equal(count, tiles.Count);
        foreach (TileRect t in tiles)
        {
            Assert.InRange(t.X, -0.01, W - t.Width + 0.01);
            Assert.InRange(t.Y, -0.01, H - t.Height + 0.01);
        }
        for (int i = 0; i < tiles.Count; i++)
        {
            for (int j = i + 1; j < tiles.Count; j++)
            {
                TileRect a = tiles[i], b = tiles[j];
                bool apart = a.X + a.Width <= b.X + 0.01 || b.X + b.Width <= a.X + 0.01 ||
                             a.Y + a.Height <= b.Y + 0.01 || b.Y + b.Height <= a.Y + 0.01;
                Assert.True(apart, $"tiles {i} and {j} overlap");
            }
        }
        double covered = tiles.Sum(t => t.Width * t.Height) / (W * H);
        Assert.True(covered > (count == 1 ? 0.35 : 0.55), $"only {covered:P0} covered");
    }

    [Fact]
    public void Arrange_KeepsOrder_LeftToRightThenTopToBottom()
    {
        IReadOnlyList<TileRect> tiles = Moments.Arrange(Enumerable.Repeat(1.5, 9).ToArray(), 1800, 1000, 8);
        for (int i = 1; i < tiles.Count; i++)
            Assert.True(tiles[i].Y > tiles[i - 1].Y + 1 || (Math.Abs(tiles[i].Y - tiles[i - 1].Y) < 1 && tiles[i].X > tiles[i - 1].X));
    }

    [Fact]
    public void Picker_MomentAround_ReturnsTheEligibleMoment_WithoutClaimingIt()
    {
        var marks = new UserMarks();
        MediaItem[] items =
        {
            Shot("a", 35.60, -82.55, 9), Shot("hidden", 35.60, -82.55, 10), Shot("seed", 35.60, -82.55, 11),
            Shot("b", 35.60, -82.55, 12), Shot("faraway", 39.97, -83.00, 12),
        };
        marks.SetHidden(items[1].Path, true);
        var picker = new MediaPicker(new PickerOptions(), marks, () => new DateTime(2026, 1, 1), seed: 1);
        picker.SetItems(items);

        List<MediaItem> moment = picker.MomentAround(items[2]);
        Assert.Equal(new[] { "a", "seed", "b" }, Names(moment));
        Assert.Equal(new[] { "a", "seed", "b" }, Names(picker.MomentAround(items[3]))); // nothing was claimed

        // Only what's shown is claimed: another screen's moment then can't have it.
        picker.Claim(new[] { items[0], items[2] });
        Assert.Equal(new[] { "b" }, Names(picker.MomentAround(items[3])));

        foreach (MediaItem item in moment)
            picker.Release(item);
        Assert.Equal(new[] { "a", "seed" }, Names(picker.MomentAround(items[0])).Take(2));
    }

    [Fact]
    public void Picker_RemembersRecentMoments_WholeMomentNotJustTheSample()
    {
        var picker = new MediaPicker(new PickerOptions(), new UserMarks(), seed: 1);
        List<MediaItem> moment = Enumerable.Range(0, 50).Select(i => Shot($"p{i:00}", 35.6, -82.55, i * 0.01)).ToList();
        picker.SetItems(moment);

        Assert.False(picker.InRecentMoment(moment[40]));
        picker.NoteMoment(moment);
        Assert.True(picker.InRecentMoment(moment[40]));

        // Bounded: old moments are forgotten.
        picker.NoteMoment(Enumerable.Range(0, MediaPicker.RecentMomentPaths)
            .Select(i => Shot($"other{i}", 35.6, -82.55, 100 + i * 0.01)));
        Assert.False(picker.InRecentMoment(moment[40]));
    }

    [Fact]
    public void Settings_MomentSeconds_DefaultsAndClamps()
    {
        Assert.Equal(20, new AppSettings().MomentSeconds);
        var s = new AppSettings { MomentSeconds = 1000 };
        s.Normalize();
        Assert.Equal(SettingLimits.MomentSecondsMax, s.MomentSeconds);
    }
}
