using FamilyScreensaver.Core.Layouts;
using FamilyScreensaver.Core.Media;
using FamilyScreensaver.Core.Settings;
using Xunit;

namespace FamilyScreensaver.Tests;

public class MomentsTests(Xunit.Abstractions.ITestOutputHelper output)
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
    [InlineData(1, 1920, 1080)]
    [InlineData(3, 1920, 1080)]
    [InlineData(8, 1920, 1080)]
    [InlineData(12, 1920, 1080)]
    [InlineData(24, 1920, 1080)]
    [InlineData(12, 1080, 1920)]
    public void ArrangeWithCards_FillsNearlyTheWholeScreen(int count, double width, double height)
    {
        const double Gap = 8;
        double worst = 1;
        double total = 0;
        for (int seed = 0; seed < 40; seed++)
        {
            var random = new Random(seed);
            double[] aspects = Enumerable.Range(0, count).Select(_ => random.Next(3) switch { 0 => 0.75, 1 => 1.5, _ => 1.33 }).ToArray();
            (TileRect first, IReadOnlyList<TileRect> photos, TileRect last) = Moments.ArrangeWithCards(aspects, width, height, Gap);

            Assert.Equal(count, photos.Count);
            // Reading order: the place card comes before the photos of its row.
            TileRect[] all = photos.Append(last).Append(first).OrderBy(t => Math.Round(t.Y)).ThenBy(t => t.X).ToArray();
            Assert.Equal(photos, all.Where(t => t != first && t != last));
            Assert.Equal(last, all[^1]);
            Assert.True(first.Height <= all.Min(t => t.Height) + 0.01, "the place card isn't in the shortest row");
            Assert.True(first.Width < first.Height && last.Width < last.Height, "a card isn't portrait");
            for (int i = 0; i < count; i++)
                Assert.InRange(photos[i].Width / photos[i].Height / aspects[i], 1 / Moments.MaxStretch - 0.001, Moments.MaxStretch + 0.001); // hardly cropped
            Assert.True(all.Min(t => t.Height) >= Moments.MinRowRatio * all.Max(t => t.Height) - 0.01, "rows too uneven");
            foreach (TileRect t in all)
            {
                Assert.InRange(t.X, -0.01, width - t.Width + 0.01);
                Assert.InRange(t.Y, -0.01, height - t.Height + 0.01);
                Assert.True(Math.Min(t.Width, t.Height) > 90, "too small to read");
            }
            for (int i = 1; i < all.Length; i++)
                Assert.True(all[i].Y > all[i - 1].Y + 1 || all[i].X >= all[i - 1].X + all[i - 1].Width, "out of order or overlapping");
            double covered = all.Sum(t => t.Width * t.Height) / (width * height);
            total += covered;
            worst = Math.Min(worst, covered);
        }
        output.WriteLine($"{count} photos on {width} x {height}: at least {worst:P0} covered, {total / 40:P0} on average");
        Assert.True(worst > (count <= 3 ? 0.6 : 0.8) && total / 40 > 0.85, $"only {worst:P0} covered, {total / 40:P0} on average");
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
    public void ArrangeWithCards_WithoutTheClock_HasOnlyTheFirstCard()
    {
        double[] aspects = { 1.5, 0.75, 1.5, 1.33, 0.75, 1.78, 1.5 };
        (TileRect first, IReadOnlyList<TileRect> photos, TileRect last) = Moments.ArrangeWithCards(aspects, 1920, 1080, 8, lastCard: false);

        Assert.Equal(default, last);
        Assert.Equal(aspects.Length, photos.Count);
        for (int i = 0; i < aspects.Length; i++)
            Assert.InRange(photos[i].Width / photos[i].Height / aspects[i], 1 / Moments.MaxStretch - 0.001, Moments.MaxStretch + 0.001);
        double covered = photos.Append(first).Sum(t => t.Width * t.Height) / (1920 * 1080);
        Assert.True(covered > 0.8, $"covers {covered:P0}");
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
