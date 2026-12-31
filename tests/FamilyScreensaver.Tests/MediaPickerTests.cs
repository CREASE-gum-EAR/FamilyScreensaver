using FamilyScreensaver.Core.Media;
using FamilyScreensaver.Core.Settings;

namespace FamilyScreensaver.Tests;

public class MediaPickerTests
{
    private static readonly DateTime Today = new(2026, 12, 8, 9, 0, 0);

    private static MediaItem Item(int n, DateTime? taken = null, bool fromMetadata = true) => new()
    {
        Path = $@"C:\Photos\{n:D5}.jpg",
        Taken = taken ?? new DateTime(2000, 1, 1).AddDays(n * 3),
        TakenFromMetadata = fromMetadata,
    };

    private static List<MediaItem> Library(int count) => Enumerable.Range(0, count).Select(n => Item(n)).ToList();

    private static MediaPicker Create(IReadOnlyList<MediaItem> items, UserMarks? marks = null, PickerOptions? options = null)
    {
        var picker = new MediaPicker(options ?? new PickerOptions(), marks ?? new UserMarks(), () => Today, seed: 1234);
        picker.SetItems(items);
        return picker;
    }

    private static MediaItem PickAndRelease(MediaPicker picker)
    {
        MediaItem item = picker.PickNext()!;
        picker.Release(item);
        return item;
    }

    [Fact]
    public void EmptyLibrary_ReturnsNull()
    {
        Assert.Null(Create(Array.Empty<MediaItem>()).PickNext());
    }

    [Fact]
    public void HiddenItems_AreNeverPicked()
    {
        List<MediaItem> items = Library(20);
        var marks = new UserMarks();
        foreach (MediaItem item in items.Take(15))
            marks.SetHidden(item.Path, true);
        var picker = Create(items, marks);

        for (int i = 0; i < 500; i++)
            Assert.DoesNotContain(PickAndRelease(picker), items.Take(15));
        Assert.Equal(5, picker.EligibleCount);
    }

    [Fact]
    public void AllHidden_ReturnsNull()
    {
        List<MediaItem> items = Library(3);
        var marks = new UserMarks(items.Select(i => i.Path), null);
        Assert.Null(Create(items, marks).PickNext());
    }

    [Fact]
    public void HidingLater_TakesEffectImmediately()
    {
        List<MediaItem> items = Library(10);
        var marks = new UserMarks();
        var picker = Create(items, marks);
        PickAndRelease(picker);

        foreach (MediaItem item in items.Skip(1))
            marks.SetHidden(item.Path, true);

        for (int i = 0; i < 20; i++)
            Assert.Equal(items[0], PickAndRelease(picker));
    }

    [Fact]
    public void NoRepeats_WithinRecentWindow()
    {
        var picker = Create(Library(1000));
        var seen = new HashSet<string>();
        for (int i = 0; i < 200; i++)
            Assert.True(seen.Add(PickAndRelease(picker).Path), $"repeat at pick {i}");
    }

    [Fact]
    public void SmallLibrary_StillCycles()
    {
        var picker = Create(Library(3));
        for (int i = 0; i < 30; i++)
            Assert.NotNull(PickAndRelease(picker));
    }

    [Fact]
    public void ItemsInUse_AreNotHandedOutTwice()
    {
        var picker = Create(Library(5));
        var onScreen = new List<MediaItem>();
        for (int i = 0; i < 5; i++)
            onScreen.Add(picker.PickNext()!);

        Assert.Equal(5, onScreen.Select(i => i.Path).Distinct().Count());
        Assert.Null(picker.PickNext()); // everything is on screen

        picker.Release(onScreen[2]);
        Assert.Equal(onScreen[2], picker.PickNext());
    }

    [Fact]
    public void Favorites_ArePickedMoreOften()
    {
        List<MediaItem> items = Library(200);
        var marks = new UserMarks();
        foreach (MediaItem item in items.Where((_, i) => i % 10 == 0)) // 20 favorites, 10% of items
            marks.SetFavorite(item.Path, true);
        var picker = Create(items, marks, new PickerOptions { FavoriteBoost = 3, RecentCapacity = 0 });

        int favorites = 0;
        const int picks = 5000;
        for (int i = 0; i < picks; i++)
            if (marks.IsFavorite(PickAndRelease(picker).Path))
                favorites++;

        // Expected share: 20*3 / (20*3 + 180) = 25%.
        Assert.InRange(favorites / (double)picks, 0.22, 0.28);
    }

    [Fact]
    public void OnThisDay_IsBoostedAndCounted()
    {
        var items = new List<MediaItem>();
        for (int n = 0; n < 90; n++)
            items.Add(Item(n, new DateTime(2010, 3, 1).AddDays(n % 60)));         // spring: not on this day
        for (int n = 90; n < 100; n++)
            items.Add(Item(n, new DateTime(2012, 12, 5).AddDays(n % 5)));         // Dec 5–9: on this day
        var picker = Create(items, options: new PickerOptions { OnThisDayBoost = 4, RecentCapacity = 0 });

        Assert.Equal(10, picker.OnThisDayCount);

        int hits = 0;
        const int picks = 4000;
        for (int i = 0; i < picks; i++)
            if (PickAndRelease(picker).Taken.Month == 12)
                hits++;

        // Expected share: 10*4 / (10*4 + 90) ≈ 30.8%.
        Assert.InRange(hits / (double)picks, 0.27, 0.35);
    }

    [Fact]
    public void OnThisDayOnly_RestrictsAndCanBeTurnedOff()
    {
        var items = new List<MediaItem>
        {
            Item(1, new DateTime(2019, 12, 10)),
            Item(2, new DateTime(2019, 6, 1)),
            Item(3, new DateTime(2020, 12, 6)),
            Item(4, new DateTime(2018, 12, 8), fromMetadata: false), // file date: never "on this day"
            Item(5, new DateTime(2021, 12, 1)), // a week away: outside the default ±3 days
        };
        var picker = Create(items);
        picker.OnThisDayOnly = true;

        Assert.Equal(2, picker.EligibleCount);
        for (int i = 0; i < 20; i++)
            Assert.Equal(12, PickAndRelease(picker).Taken.Month);

        picker.OnThisDayOnly = false;
        Assert.Equal(5, picker.EligibleCount);
    }

    [Fact]
    public void OnThisDayOnly_WithNoMatches_ReturnsNull()
    {
        var picker = Create(new List<MediaItem> { Item(1, new DateTime(2019, 6, 1)) });
        picker.OnThisDayOnly = true;
        Assert.Equal(0, picker.EligibleCount);
        Assert.Null(picker.PickNext());
    }

    [Fact]
    public void ConsecutivePicks_AreSpreadAcrossTheTimeline()
    {
        // 1000 items in date order; random picks would often land within 1% of each other.
        List<MediaItem> items = Library(1000);
        var index = items.Select((item, i) => (item.Path, i)).ToDictionary(x => x.Path, x => x.i);
        var picker = Create(items, options: new PickerOptions { RecentCapacity = 0 });

        int previous = index[PickAndRelease(picker).Path];
        for (int n = 0; n < 300; n++)
        {
            int current = index[PickAndRelease(picker).Path];
            int distance = Math.Abs(current - previous);
            int circular = Math.Min(distance, 1000 - distance);
            Assert.True(circular >= 300, $"picks {previous} and {current} are too close");
            previous = current;
        }
    }

    [Fact]
    public void Picks_CoverTheWholeLibraryEvenly()
    {
        List<MediaItem> items = Library(100);
        var picker = Create(items, options: new PickerOptions { RecentCapacity = 0 });
        var counts = new Dictionary<string, int>();
        for (int i = 0; i < 10_000; i++)
        {
            string path = PickAndRelease(picker).Path;
            counts[path] = counts.GetValueOrDefault(path) + 1;
        }
        Assert.Equal(100, counts.Count);
        Assert.InRange(counts.Values.Min(), 95, 100);
        Assert.InRange(counts.Values.Max(), 100, 105);
    }

    [Fact]
    public void PhotosOnly_SkipsVideos()
    {
        var items = Library(10).Select((item, i) => i % 2 == 0 ? item with { Kind = MediaKind.Video } : item).ToList();
        var picker = Create(items);
        picker.PhotosOnly = true;

        Assert.Equal(5, picker.EligibleCount);
        for (int i = 0; i < 50; i++)
            Assert.Equal(MediaKind.Photo, PickAndRelease(picker).Kind);
    }

    [Fact]
    public void MarkUnavailable_ExcludesAndReleases()
    {
        List<MediaItem> items = Library(2);
        var picker = Create(items, options: new PickerOptions { RecentCapacity = 0 });
        MediaItem first = picker.PickNext()!;
        MediaItem second = picker.PickNext()!;
        Assert.Null(picker.PickNext());

        picker.MarkUnavailable(first);
        Assert.Equal(1, picker.EligibleCount);
        Assert.Null(picker.PickNext()); // `second` is still on screen

        picker.Release(second);
        Assert.Equal(second, picker.PickNext());
    }

    [Fact]
    public void OfflineFolders_AreLeftOut_UntilTheyAreBack()
    {
        var onDrive = new MediaItem { Path = @"E:\Pictures\1.jpg", Taken = Today.AddYears(-1) };
        var picker = Create(new[] { Item(1), onDrive }, options: new PickerOptions { RecentCapacity = 0 });
        picker.MarkUnavailable(onDrive); // failed as the drive went away

        picker.SetOfflineFolders(new[] { @"E:\Pictures" });
        Assert.Equal(1, picker.EligibleCount);
        Assert.Equal(Item(1).Path, PickAndRelease(picker).Path);

        picker.SetOfflineFolders(new[] { @"C:\Photos", @"E:\Pictures" });
        Assert.Null(picker.PickNext());

        picker.SetOfflineFolders(Array.Empty<string>());
        Assert.Equal(2, picker.EligibleCount);
    }

    [Fact]
    public void RetryFolders_GivesFailedItemsThereAFreshChance()
    {
        var onDrive = new MediaItem { Path = @"E:\Pictures\1.jpg", Taken = Today.AddYears(-1) };
        var picker = Create(new[] { Item(1), onDrive });
        int failed = 0;
        picker.ItemFailed += (_, _) => failed++;
        picker.MarkUnavailable(onDrive);
        picker.MarkUnavailable(Item(1));
        Assert.Equal(2, failed);
        Assert.Equal(0, picker.EligibleCount);

        picker.RetryFolders(new[] { @"E:\Pictures" });
        Assert.Equal(1, picker.EligibleCount);
    }

    [Fact]
    public void ClipStart_IsZeroForShortOrUnknownVideos()
    {
        var picker = Create(Library(1));
        Assert.Equal(0, picker.ChooseClipStart(null, 15));
        Assert.Equal(0, picker.ChooseClipStart(10, 15));
        Assert.Equal(0, picker.ChooseClipStart(15, 15));
    }

    [Fact]
    public void ClipStart_StaysInRangeAndSpreadsOut()
    {
        var picker = Create(Library(1));
        var starts = Enumerable.Range(0, 100).Select(_ => picker.ChooseClipStart(115, 15)).ToList();
        Assert.All(starts, s => Assert.InRange(s, 0, 100));
        // Every tenth of the allowed range gets used.
        Assert.Equal(10, starts.Select(s => Math.Min(9, (int)(s / 10))).Distinct().Count());
    }
}

public class OnThisDayTests
{
    [Theory]
    [InlineData("2015-12-08", "2026-12-08", 7, true)]
    [InlineData("2015-12-15", "2026-12-08", 7, true)]
    [InlineData("2015-12-16", "2026-12-08", 7, false)]
    [InlineData("2026-12-08", "2026-12-08", 7, false)]  // this year doesn't count
    [InlineData("2015-01-02", "2026-12-30", 7, true)]   // wraps forward across New Year
    [InlineData("2015-12-29", "2026-01-03", 7, true)]   // wraps backward
    [InlineData("2016-02-29", "2027-02-28", 0, true)]   // leap day in a non-leap year
    [InlineData("2015-06-01", "2026-12-08", 0, false)]
    [InlineData("2015-12-08", "2026-12-08", 0, true)]
    public void Matches(string taken, string today, int window, bool expected)
    {
        Assert.Equal(expected, OnThisDay.Matches(DateTime.Parse(taken), DateOnly.Parse(today), window));
    }
}

public class LowDiscrepancySequenceTests
{
    [Fact]
    public void FillsUnitIntervalEvenly()
    {
        var sequence = new LowDiscrepancySequence(0.3);
        var buckets = new int[10];
        for (int i = 0; i < 1000; i++)
        {
            double v = sequence.Next();
            Assert.InRange(v, 0, 0.9999999999);
            buckets[(int)(v * 10)]++;
        }
        Assert.All(buckets, b => Assert.InRange(b, 98, 102));
    }
}
