using System.Collections.Concurrent;
using FamilyScreensaver.Core.Media;

namespace FamilyScreensaver.Tests;

[Collection("Log")]
public sealed class MediaIndexerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "FamilyScreensaverTests", Guid.NewGuid().ToString("N"));
    private readonly string _photos;
    private readonly string _cachePath;

    public MediaIndexerTests()
    {
        _photos = Path.Combine(_root, "Photos");
        Directory.CreateDirectory(_photos);
        _cachePath = Path.Combine(_root, "data", "index.json");
    }

    public void Dispose()
    {
        try
        {
            foreach (string f in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
                File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(_root, recursive: true);
        }
        catch (DirectoryNotFoundException) { }
    }

    private sealed class FakeReader : IMediaMetadataReader
    {
        public int Version { get; set; } = 1;
        public ConcurrentDictionary<string, int> Reads { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> Unreadable { get; } = new(StringComparer.OrdinalIgnoreCase);
        public DateTime? Taken { get; set; } = new DateTime(2015, 7, 4, 10, 0, 0);
        public int Orientation { get; set; } = 1;
        public Func<MediaItem, int, MediaItem?>? Upgrader { get; set; }

        public MediaItem? Upgrade(MediaItem item, int fromVersion) => Upgrader?.Invoke(item, fromVersion);

        public MediaMetadata Read(string path, MediaKind kind)
        {
            Reads.AddOrUpdate(path, 1, (_, n) => n + 1);
            if (Unreadable.Contains(path))
                throw new IOException("locked");
            return new MediaMetadata { Taken = Taken, Width = 4, Height = 3, Orientation = Orientation };
        }
    }

    private string Touch(string relativePath, int size = 10)
    {
        string path = Path.Combine(_photos, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[size]);
        return path;
    }

    private MediaIndexer CreateIndexer(FakeReader reader, bool subfolders = true, bool videos = true, params string[] folders) =>
        new(new IndexerOptions
            {
                Folders = folders.Length > 0 ? folders : new[] { _photos },
                IncludeSubfolders = subfolders,
                IncludeVideos = videos,
                MaxParallelReads = 2,
            },
            new IndexCacheStore(_cachePath),
            reader);

    private static HashSet<string> Names(MediaIndexer indexer) =>
        indexer.Items.Select(i => Path.GetFileName(i.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase);

    [Fact]
    public async Task Scan_FindsSupportedFilesOnly()
    {
        Touch("a.jpg");
        Touch("b.JPEG");
        Touch("c.heic");
        Touch("d.mp4");
        Touch("e.mov");
        Touch("notes.txt");
        Touch("raw.dng");
        Touch("._a.jpg");
        Touch(Path.Combine("2015", "f.png"));

        var indexer = CreateIndexer(new FakeReader());
        ScanResult result = await indexer.ScanAsync();

        Assert.Equal(new HashSet<string> { "a.jpg", "b.JPEG", "c.heic", "d.mp4", "e.mov", "f.png" }, Names(indexer));
        Assert.Equal(6, result.Added);
        Assert.False(result.Cancelled);
        Assert.Contains(indexer.Items, i => i.Path.EndsWith("d.mp4") && i.Kind == MediaKind.Video);
    }

    [Fact]
    public async Task Scan_RespectsVideoAndSubfolderOptions()
    {
        Touch("a.jpg");
        Touch("d.mp4");
        Touch(Path.Combine("sub", "f.jpg"));

        var indexer = CreateIndexer(new FakeReader(), subfolders: false, videos: false);
        await indexer.ScanAsync();

        Assert.Equal(new HashSet<string> { "a.jpg" }, Names(indexer));
    }

    [Fact]
    public async Task Scan_SkipsHiddenAndOfflineFiles()
    {
        Touch("a.jpg");
        File.SetAttributes(Touch("hidden.jpg"), FileAttributes.Hidden);
        File.SetAttributes(Touch("cloud.jpg"), FileAttributes.Offline);

        var indexer = CreateIndexer(new FakeReader());
        await indexer.ScanAsync();

        Assert.Equal(new HashSet<string> { "a.jpg" }, Names(indexer));
    }

    [Fact]
    public async Task SecondRun_UsesCacheForUnchangedFiles()
    {
        string a = Touch("a.jpg");
        string b = Touch("b.jpg");
        string c = Touch("c.jpg");
        await CreateIndexer(new FakeReader()).ScanAsync();

        // Change b, delete c, add d.
        File.WriteAllBytes(b, new byte[99]);
        File.Delete(c);
        string d = Touch("d.jpg");

        var reader = new FakeReader();
        var indexer = CreateIndexer(reader);
        indexer.LoadCache();
        Assert.Equal(3, indexer.Items.Count); // cache available before scanning

        ScanResult result = await indexer.ScanAsync();

        Assert.Equal(new HashSet<string> { "a.jpg", "b.jpg", "d.jpg" }, Names(indexer));
        Assert.False(reader.Reads.ContainsKey(a));
        Assert.True(reader.Reads.ContainsKey(b));
        Assert.True(reader.Reads.ContainsKey(d));
        Assert.Equal((1, 1, 1, 1), (result.Added, result.Updated, result.Removed, result.Unchanged));
        Assert.Equal(99, indexer.Items.Single(i => i.Path == b).Size);
    }

    [Fact]
    public async Task ReaderVersionChange_RereadsEverything()
    {
        string a = Touch("a.jpg");
        await CreateIndexer(new FakeReader { Version = 1 }).ScanAsync();

        var reader = new FakeReader { Version = 2 };
        var indexer = CreateIndexer(reader);
        indexer.LoadCache();
        await indexer.ScanAsync();
        Assert.True(reader.Reads.ContainsKey(a));

        // And the cache is now current.
        var reader3 = new FakeReader { Version = 2 };
        var indexer3 = CreateIndexer(reader3);
        indexer3.LoadCache();
        await indexer3.ScanAsync();
        Assert.Empty(reader3.Reads);
    }

    [Fact]
    public async Task ReaderVersionChange_WithUpgrade_FixesCachedItemsWithoutReading()
    {
        string clip = Touch("clip.mp4");
        string photo = Touch("photo.jpg");
        await CreateIndexer(new FakeReader { Version = 1, Orientation = 8 }).ScanAsync();

        // The real reader's version 1 → 2 upgrade: sideways videos turn the other way.
        var reader = new FakeReader { Version = 2, Upgrader = new MetadataReader().Upgrade };
        var indexer = CreateIndexer(reader);
        indexer.LoadCache();
        Assert.Equal(6, indexer.Items.Single(i => i.Path == clip).Orientation);
        Assert.Equal(8, indexer.Items.Single(i => i.Path == photo).Orientation); // photos were right

        await indexer.ScanAsync();
        Assert.Empty(reader.Reads);

        // Saved as current: the next start neither upgrades nor reads again.
        var next = new FakeReader { Version = 2 };
        var nextIndexer = CreateIndexer(next);
        nextIndexer.LoadCache();
        await nextIndexer.ScanAsync();
        Assert.Empty(next.Reads);
        Assert.Equal(6, nextIndexer.Items.Single(i => i.Path == clip).Orientation);
    }

    [Fact]
    public async Task MissingFolder_KeepsCachedItemsAndReportsIt()
    {
        string usb = Path.Combine(_root, "USB");
        Directory.CreateDirectory(usb);
        File.WriteAllBytes(Path.Combine(usb, "x.jpg"), new byte[5]);
        Touch("a.jpg");
        await CreateIndexer(new FakeReader(), folders: new[] { _photos, usb }).ScanAsync();

        Directory.Delete(usb, recursive: true); // "unplugged"

        var indexer = CreateIndexer(new FakeReader(), folders: new[] { _photos, usb });
        indexer.LoadCache();
        ScanResult result = await indexer.ScanAsync();

        Assert.Equal(new HashSet<string> { "a.jpg", "x.jpg" }, Names(indexer));
        Assert.Equal(new[] { usb }, result.MissingFolders);
        Assert.Equal(new[] { usb }, indexer.MissingFolders);
        Assert.Equal(0, result.Removed);
    }

    [Fact]
    public async Task RemovedFolder_DropsItsItemsFromCache()
    {
        string other = Path.Combine(_root, "Other");
        Directory.CreateDirectory(other);
        File.WriteAllBytes(Path.Combine(other, "x.jpg"), new byte[5]);
        Touch("a.jpg");
        await CreateIndexer(new FakeReader(), folders: new[] { _photos, other }).ScanAsync();

        var indexer = CreateIndexer(new FakeReader()); // only _photos now
        indexer.LoadCache();
        Assert.Equal(new HashSet<string> { "a.jpg" }, Names(indexer));
    }

    [Fact]
    public async Task UnreadableFile_IsSkippedAndCounted()
    {
        Touch("a.jpg");
        string locked = Touch("locked.jpg");
        var reader = new FakeReader();
        reader.Unreadable.Add(locked);

        var indexer = CreateIndexer(reader);
        ScanResult result = await indexer.ScanAsync();

        Assert.Equal(new HashSet<string> { "a.jpg" }, Names(indexer));
        Assert.Equal(1, result.Unreadable);
    }

    [Fact]
    public async Task NoMetadataDate_FallsBackToFileTime()
    {
        string a = Touch("a.jpg");
        var when = new DateTime(2011, 3, 5, 8, 0, 0, DateTimeKind.Local);
        File.SetCreationTime(a, when);
        File.SetLastWriteTime(a, when.AddYears(5));

        var indexer = CreateIndexer(new FakeReader { Taken = null });
        await indexer.ScanAsync();

        MediaItem item = indexer.Items.Single();
        Assert.False(item.TakenFromMetadata);
        Assert.Equal(when, item.Taken);
    }

    [Fact]
    public async Task OverlappingFolders_ListEachFileOnce()
    {
        Touch(Path.Combine("sub", "a.jpg"));
        var indexer = CreateIndexer(new FakeReader(), folders: new[] { _photos, Path.Combine(_photos, "sub") });
        await indexer.ScanAsync();
        Assert.Single(indexer.Items);
    }

    [Fact]
    public async Task CancelledBeforeStart_ReturnsCancelledWithoutChanges()
    {
        Touch("a.jpg");
        var indexer = CreateIndexer(new FakeReader());
        ScanResult result = await indexer.ScanAsync(cancellationToken: new CancellationToken(canceled: true));
        Assert.True(result.Cancelled);
        Assert.Empty(indexer.Items);
    }

    [Fact]
    public async Task CorruptCache_IsIgnored()
    {
        Touch("a.jpg");
        Directory.CreateDirectory(Path.GetDirectoryName(_cachePath)!);
        File.WriteAllText(_cachePath, "{ not json");

        var reader = new FakeReader();
        var indexer = CreateIndexer(reader);
        indexer.LoadCache();
        Assert.Empty(indexer.Items);
        await indexer.ScanAsync();
        Assert.Single(indexer.Items);
    }

    [Fact]
    public async Task Cache_RoundTripsAllFields()
    {
        Touch("a.jpg");
        await CreateIndexer(new FakeReader()).ScanAsync();
        MediaItem original = CreateIndexer(new FakeReader()).Also(i => i.LoadCache()).Items.Single();

        Assert.Equal(new DateTime(2015, 7, 4, 10, 0, 0), original.Taken);
        Assert.True(original.TakenFromMetadata);
        Assert.Equal(4, original.Width);
        Assert.Equal(1, original.Orientation);
        Assert.Equal(MediaKind.Photo, original.Kind);
    }

    [Fact]
    public async Task PublishingWhileReadingInParallel_IsSafe()
    {
        // Regression: publishing copied the shared queue while other threads were still adding to it.
        const int files = 4000;
        for (int i = 0; i < files; i++)
            Touch($"{i:D4}.jpg", size: 1);

        int publishes = 0;
        var indexer = new MediaIndexer(
            new IndexerOptions
            {
                Folders = new[] { _photos },
                MaxParallelReads = 16,
                PublishInterval = TimeSpan.FromMilliseconds(1),
                SaveInterval = TimeSpan.FromDays(1),
            },
            new IndexCacheStore(_cachePath),
            new FakeReader());
        // Slow each publish a little so readers keep adding while a snapshot is being taken.
        indexer.ItemsChanged += (_, _) =>
        {
            Interlocked.Increment(ref publishes);
            Thread.SpinWait(20_000);
        };

        ScanResult result = await indexer.ScanAsync();

        Assert.Equal(files, result.Total);
        Assert.Equal(files, indexer.Items.Select(i => i.Path).Distinct().Count());
        Assert.True(publishes >= 2, $"only {publishes} publishes");
    }

    [Theory]
    [InlineData(@"C:\Photos\a.jpg", @"C:\Photos", true)]
    [InlineData(@"C:\Photos\x\a.jpg", @"C:\Photos", true)]
    [InlineData(@"C:\Photos2\a.jpg", @"C:\Photos", false)]
    [InlineData(@"C:\Photos", @"C:\Photos", false)]
    [InlineData(@"c:\photos\a.jpg", @"C:\Photos", true)]
    [InlineData(@"C:\a.jpg", @"C:\", true)]
    public void IsUnder(string path, string folder, bool expected)
    {
        Assert.Equal(expected, MediaIndexer.IsUnder(path, folder));
    }
}

internal static class TestExtensions
{
    public static T Also<T>(this T value, Action<T> action)
    {
        action(value);
        return value;
    }
}
