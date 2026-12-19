using System.Diagnostics;
using FamilyScreensaver.Core;
using FamilyScreensaver.Core.Diagnostics;
using FamilyScreensaver.Core.Media;
using FamilyScreensaver.Core.Settings;
using MetadataExtractor;

// Usage:
//   IndexProbe scan              Scan the folders from settings.json, updating the real index cache.
//   IndexProbe stats             Summarize the cached index (no file access).
//   IndexProbe pick [n]          Show the date taken of n picks (default 30) from the cached index.
//   IndexProbe dump <file>       Print every metadata tag MetadataExtractor finds in a file.
//   IndexProbe sample <ext> [n]  Dump the extracted fields for n (default 5) cached items with an extension.

Log.FilePath = AppPaths.LogFile;
string command = args.Length > 0 ? args[0].ToLowerInvariant() : "stats";

switch (command)
{
    case "scan":
        await Scan();
        break;
    case "stats":
        Stats(LoadCached());
        break;
    case "pick":
        Pick(LoadCached(), args.Length > 1 ? int.Parse(args[1]) : 30);
        break;
    case "mem":
    {
        long before = GC.GetTotalMemory(forceFullCollection: true);
        IReadOnlyList<MediaItem> items = LoadCached();
        long afterLoad = GC.GetTotalMemory(forceFullCollection: true);
        var picker = new MediaPicker(new PickerOptions(), new UserMarks());
        picker.SetItems(items);
        _ = picker.PickNext();
        long afterPicker = GC.GetTotalMemory(forceFullCollection: true);
        Console.WriteLine($"index: {(afterLoad - before) / 1048576.0:0} MB live, picker: +{(afterPicker - afterLoad) / 1048576.0:0} MB, " +
                          $"process working set {Environment.WorkingSet / 1048576.0:0} MB");
        GC.KeepAlive(items);
        GC.KeepAlive(picker);
        break;
    }
    case "dump":
        Dump(args[1]);
        break;
    case "sample":
        Sample(LoadCached(), args[1], args.Length > 2 ? int.Parse(args[2]) : 5);
        break;
    default:
        Console.WriteLine("Commands: scan | stats | pick [n] | dump <file> | sample <ext> [n]");
        break;
}

static AppSettings LoadSettings() => new SettingsStore(AppPaths.SettingsFile).Load();

static MediaIndexer CreateIndexer() => new(
    IndexerOptions.FromSettings(LoadSettings()),
    new IndexCacheStore(AppPaths.IndexFile),
    new MetadataReader());

static IReadOnlyList<MediaItem> LoadCached()
{
    var sw = Stopwatch.StartNew();
    MediaIndexer indexer = CreateIndexer();
    indexer.LoadCache();
    Console.WriteLine($"Loaded {indexer.Items.Count:N0} cached items in {sw.ElapsedMilliseconds} ms " +
                      $"({new FileInfo(AppPaths.IndexFile).Length / 1024.0 / 1024.0:0.0} MB).");
    return indexer.Items;
}

static async Task Scan()
{
    MediaIndexer indexer = CreateIndexer();
    var sw = Stopwatch.StartNew();
    indexer.LoadCache();
    Console.WriteLine($"Cache: {indexer.Items.Count:N0} items, loaded in {sw.ElapsedMilliseconds} ms");

    using var cts = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) =>
    {
        e.Cancel = true;
        cts.Cancel();
        Console.WriteLine("Stopping (progress is saved)...");
    };

    ScanProgress? last = null;
    var progress = new SyncProgress<ScanProgress>(p => Volatile.Write(ref last, p));
    Task<ScanResult> scan = indexer.ScanAsync(progress, cts.Token);
    while (!scan.IsCompleted)
    {
        await Task.WhenAny(scan, Task.Delay(TimeSpan.FromSeconds(15)));
        ScanProgress? p = Volatile.Read(ref last);
        if (p is not null && !scan.IsCompleted)
        {
            string rate = p.Read > 0 ? $", {p.Read / sw.Elapsed.TotalSeconds:0}/s overall" : "";
            Console.WriteLine(p.EnumerationComplete
                ? $"[{sw.Elapsed:mm\\:ss}] read {p.Read:N0} of {p.ToRead:N0} ({p.Unreadable} unreadable){rate}"
                : $"[{sw.Elapsed:mm\\:ss}] found {p.FilesFound:N0} files...");
        }
    }

    ScanResult r = await scan;
    Console.WriteLine();
    Console.WriteLine($"{(r.Cancelled ? "Cancelled" : "Finished")} in {r.Elapsed:hh\\:mm\\:ss}");
    Console.WriteLine($"  total {r.Total:N0}  added {r.Added:N0}  updated {r.Updated:N0}  removed {r.Removed:N0}  unchanged {r.Unchanged:N0}");
    Console.WriteLine($"  unreadable {r.Unreadable:N0}  metadata errors {r.MetadataErrors:N0}");
    foreach (string folder in r.MissingFolders)
        Console.WriteLine($"  MISSING: {folder}");
    Console.WriteLine();
    Stats(indexer.Items);
}

static void Stats(IReadOnlyList<MediaItem> items)
{
    if (items.Count == 0)
        return;

    void Line(string label, int count, int of) =>
        Console.WriteLine($"  {label,-28} {count,9:N0}  {(of == 0 ? 0 : 100.0 * count / of),5:0.0}%");

    foreach (var group in items.GroupBy(i => i.Kind))
    {
        int n = group.Count();
        Console.WriteLine($"{group.Key}s: {n:N0}");
        Line("date from metadata", group.Count(i => i.TakenFromMetadata), n);
        Line("GPS location", group.Count(i => i.HasLocation), n);
        Line("pixel size known", group.Count(i => i.Width > 0), n);
        Line("rotated (orientation 5-8)", group.Count(i => i.IsRotated90), n);
        Line("metadata error", group.Count(i => i.MetadataError), n);
        if (group.Key == MediaKind.Video)
        {
            Line("duration known", group.Count(i => i.DurationSeconds is not null), n);
            var durations = group.Where(i => i.DurationSeconds is not null).Select(i => i.DurationSeconds!.Value).OrderBy(d => d).ToList();
            if (durations.Count > 0)
                Console.WriteLine($"  duration median {durations[durations.Count / 2]:0} s, longest {durations[^1] / 60:0} min");
        }
    }

    Console.WriteLine("By extension (date from metadata %):");
    foreach (var g in items.GroupBy(i => Path.GetExtension(i.Path).ToLowerInvariant()).OrderByDescending(g => g.Count()))
        Console.WriteLine($"  {g.Key,-6} {g.Count(),9:N0}  {100.0 * g.Count(i => i.TakenFromMetadata) / g.Count(),5:0.0}%");

    Console.WriteLine("By year taken:");
    foreach (var g in items.GroupBy(i => i.Taken.Year).OrderBy(g => g.Key))
        Console.WriteLine($"  {g.Key}  {g.Count(),8:N0}  {new string('#', Math.Max(1, g.Count() * 60 / items.Count))}");

    var otd = items.Count(i => OnThisDay.Matches(i, DateOnly.FromDateTime(DateTime.Now), 7));
    Console.WriteLine($"\"On this day\" (±7 days) right now: {otd:N0}");
}

static void Pick(IReadOnlyList<MediaItem> items, int n)
{
    var sw = Stopwatch.StartNew();
    var picker = new MediaPicker(PickerOptions.FromSettings(LoadSettings()), new UserMarksStore(AppPaths.MarksFile).Load());
    picker.SetItems(items);
    Console.WriteLine($"Eligible {picker.EligibleCount:N0}, on this day {picker.OnThisDayCount:N0} (weights built in {sw.ElapsedMilliseconds} ms)");
    for (int i = 0; i < n; i++)
    {
        MediaItem? item = picker.PickNext();
        if (item is null)
            break;
        picker.Release(item);
        Console.WriteLine($"  {item.Taken:yyyy-MM-dd}{(item.TakenFromMetadata ? "" : " (file date)")}  {item.Kind}");
    }
}

static void Dump(string path)
{
    foreach (MetadataExtractor.Directory d in ImageMetadataReader.ReadMetadata(path))
    {
        Console.WriteLine($"[{d.Name}] ({d.GetType().Name})");
        foreach (Tag t in d.Tags)
            Console.WriteLine($"  {t.Name} = {t.Description}  <{d.GetObject(t.Type)?.GetType().Name}>");
    }
    Console.WriteLine();
    Console.WriteLine(new MetadataReader().Read(path, MediaTypes.GetKind(path) ?? MediaKind.Photo));
}

static void Sample(IReadOnlyList<MediaItem> items, string extension, int n)
{
    string ext = extension.StartsWith('.') ? extension : "." + extension;
    foreach (MediaItem item in items.Where(i => i.Path.EndsWith(ext, StringComparison.OrdinalIgnoreCase)).Take(n))
        Console.WriteLine(item with { Path = Path.GetFileName(item.Path) });
}

/// <summary>Progress that runs callbacks inline (a console app has no synchronization context).</summary>
sealed class SyncProgress<T>(Action<T> handler) : IProgress<T>
{
    public void Report(T value) => handler(value);
}
