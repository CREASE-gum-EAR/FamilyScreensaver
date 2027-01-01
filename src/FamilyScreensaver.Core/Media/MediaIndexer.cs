using System.Collections.Concurrent;
using System.Diagnostics;
using FamilyScreensaver.Core.Diagnostics;
using FamilyScreensaver.Core.Settings;

namespace FamilyScreensaver.Core.Media;

public sealed class IndexerOptions
{
    public IReadOnlyList<string> Folders { get; init; } = Array.Empty<string>();
    public bool IncludeSubfolders { get; init; } = true;
    public bool IncludeVideos { get; init; } = true;

    /// <summary>Files whose metadata is read at once. Network folders are latency-bound, so &gt; 1 helps.</summary>
    public int MaxParallelReads { get; init; } = 6;

    /// <summary>How often newly read items are published to <see cref="MediaIndexer.Items"/> during a scan.</summary>
    public TimeSpan PublishInterval { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>How often progress is saved to the cache during a long scan.</summary>
    public TimeSpan SaveInterval { get; init; } = TimeSpan.FromSeconds(30);

    public static IndexerOptions FromSettings(AppSettings settings) => new()
    {
        Folders = settings.Folders.ToList(),
        IncludeSubfolders = settings.IncludeSubfolders,
        IncludeVideos = settings.IncludeVideos,
    };
}

public sealed record ScanProgress(int FilesFound, bool EnumerationComplete, int ToRead, int Read, int Unreadable);

public sealed record ScanResult(
    int Total,
    int Added,
    int Updated,
    int Removed,
    int Unchanged,
    int Unreadable,
    int MetadataErrors,
    IReadOnlyList<string> MissingFolders,
    TimeSpan Elapsed,
    bool Cancelled);

/// <summary>
/// Scans the configured folders on a background thread and keeps an index of photos and videos, cached
/// in index.json so the display can start from the cache immediately. Files are matched to cache entries
/// by path + size + last-write time; only new or changed files have their metadata read.
/// <para>
/// Folders that can't be reached (unplugged USB drive, offline network share) keep their cached items and
/// are reported in <see cref="MissingFolders"/>. Files are only ever opened for reading.
/// </para>
/// </summary>
public sealed class MediaIndexer
{
    // Cloud-only placeholders (OneDrive "files on demand"): opening one would download it.
    private const FileAttributes RecallOnOpen = (FileAttributes)0x00040000;
    private const FileAttributes RecallOnDataAccess = (FileAttributes)0x00400000;

    private static readonly FileAttributes SkipAttributes =
        FileAttributes.Hidden | FileAttributes.System | FileAttributes.Offline | RecallOnOpen | RecallOnDataAccess;

    private readonly IndexerOptions _options;
    private readonly IndexCacheStore _cache;
    private readonly IMediaMetadataReader _reader;
    private readonly List<string> _folders;

    private MediaItem[] _items = Array.Empty<MediaItem>();
    private bool _cacheStale;
    private int _cachedReaderVersion;
    private int _scanning;

    public MediaIndexer(IndexerOptions options, IndexCacheStore cache, IMediaMetadataReader reader)
    {
        _options = options;
        _cache = cache;
        _reader = reader;
        _folders = AppSettings.NormalizeFolders(options.Folders);
        _cachedReaderVersion = reader.Version;
    }

    /// <summary>Current snapshot. Replaced (never mutated) when the index changes; safe from any thread.</summary>
    public IReadOnlyList<MediaItem> Items => Volatile.Read(ref _items);

    /// <summary>The folders being indexed, cleaned up (no blanks or duplicates).</summary>
    public IReadOnlyList<string> Folders => _folders;

    /// <summary>Folders that couldn't be reached during the last scan.</summary>
    public IReadOnlyList<string> MissingFolders { get; private set; } = Array.Empty<string>();

    /// <summary>Raised (on a background thread during scans) whenever <see cref="Items"/> is replaced.</summary>
    public event EventHandler? ItemsChanged;

    /// <summary>Publishes cached items that belong to the configured folders and types. Fast; no file access
    /// beyond reading index.json.</summary>
    public void LoadCache()
    {
        IndexCacheFile file = _cache.Load();
        List<MediaItem> items = file.Items;
        int version = file.ReaderVersion;

        // An older reader's entries can sometimes be fixed up without reading the files again.
        if (items.Count > 0 && version != _reader.Version && TryUpgrade(items, version) is { } upgraded)
        {
            items = upgraded;
            version = _reader.Version;
        }

        _cachedReaderVersion = version;
        _cacheStale = items.Count > 0 && version != _reader.Version;
        Publish(items.Where(IsWanted).ToArray());
    }

    /// <summary>Every item upgraded by the reader, or null if any must be read again.</summary>
    private List<MediaItem>? TryUpgrade(List<MediaItem> items, int fromVersion)
    {
        var upgraded = new List<MediaItem>(items.Count);
        foreach (MediaItem item in items)
        {
            if (_reader.Upgrade(item, fromVersion) is not { } fixedItem)
                return null;
            upgraded.Add(fixedItem);
        }
        return upgraded;
    }

    /// <summary>
    /// Scans the folders, reads metadata for new or changed files, drops deleted ones, and saves the cache.
    /// Progress is saved periodically, so a cancelled scan resumes where it left off.
    /// </summary>
    public async Task<ScanResult> ScanAsync(IProgress<ScanProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _scanning, 1) == 1)
            throw new InvalidOperationException("A scan is already running.");

        try
        {
            return await Task.Run(() => ScanCore(progress, cancellationToken), CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            Volatile.Write(ref _scanning, 0);
        }
    }

    private async Task<ScanResult> ScanCore(IProgress<ScanProgress>? progress, CancellationToken ct)
    {
        var stopwatch = Stopwatch.StartNew();
        var cached = new Dictionary<string, MediaItem>(StringComparer.OrdinalIgnoreCase);
        foreach (MediaItem item in Items)
            cached[item.Path] = item;
        bool cacheStale = _cacheStale;

        // 1. Enumerate files.
        var missing = new List<string>();
        var found = new List<FoundFile>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (string folder in _folders)
            {
                ct.ThrowIfCancellationRequested();
                if (!EnumerateFolder(folder, found, seen, progress, ct))
                    missing.Add(folder);
            }
        }
        catch (OperationCanceledException)
        {
            // Nothing changed yet.
            return new ScanResult(Items.Count, 0, 0, 0, Items.Count, 0, 0, MissingFolders, stopwatch.Elapsed, Cancelled: true);
        }
        MissingFolders = missing;
        foreach (string folder in missing)
            Log.Warn($"Folder not available: {folder}");

        // 2. Split into unchanged (reuse cache) and new/changed (read metadata).
        var kept = new List<MediaItem>(found.Count);
        var toRead = new List<FoundFile>();
        int unchanged = 0;
        foreach (FoundFile f in found)
        {
            if (!cacheStale && cached.TryGetValue(f.Path, out MediaItem? item) &&
                item.Size == f.Size && item.LastWriteUtc == f.LastWriteUtc && item.Kind == f.Kind)
            {
                kept.Add(item);
                unchanged++;
            }
            else
            {
                toRead.Add(f);
            }
        }

        // Items in unreachable folders stay as cached; they'll be skipped at display time if unreadable.
        if (missing.Count > 0)
        {
            foreach (MediaItem item in cached.Values)
            {
                if (!seen.Contains(item.Path) && IsWanted(item) && missing.Any(m => IsUnder(item.Path, m)))
                {
                    kept.Add(item);
                    unchanged++;
                }
            }
        }

        int removed = cached.Keys.Count(p => !seen.Contains(p) && !missing.Any(m => IsUnder(p, m)));
        int updated = toRead.Count(f => cached.ContainsKey(f.Path));
        int added = toRead.Count - updated;

        // Publish right away so deleted files disappear before the (possibly long) metadata pass.
        // Changed files keep their old entry until the new one is read.
        var fresh = new ConcurrentQueue<MediaItem>();
        MediaItem[] baseItems = kept
            .Concat(toRead.Where(f => cached.ContainsKey(f.Path)).Select(f => cached[f.Path]))
            .ToArray();
        Publish(baseItems);

        // While re-reading a cache written by an older reader, save under the old version so an interrupted
        // scan still re-reads the remaining old entries next time.
        int saveVersion = cacheStale ? _cachedReaderVersion : _reader.Version;

        // 3. Read metadata for new/changed files.
        // Maintain an incremental index dictionary so periodic flushes only touch newly read items
        // instead of re-filtering the full library against every item read so far.
        var working = new Dictionary<string, MediaItem>(baseItems.Length + toRead.Count, StringComparer.OrdinalIgnoreCase);
        foreach (MediaItem item in baseItems)
            working[item.Path] = item;

        int read = 0, unreadable = 0, metadataErrors = 0;
        long lastPublish = stopwatch.ElapsedMilliseconds, lastSave = stopwatch.ElapsedMilliseconds;
        var flushGate = new object();
        bool cancelled = false;

        void Flush(bool save, bool forcePublish = false)
        {
            lock (flushGate)
            {
                bool changed = false;
                while (fresh.TryDequeue(out MediaItem? item))
                {
                    working[item.Path] = item;
                    changed = true;
                }
                if (!changed && !save && !forcePublish)
                    return;

                MediaItem[] snapshot = changed || forcePublish ? working.Values.ToArray() : Items as MediaItem[] ?? working.Values.ToArray();
                if (changed || forcePublish)
                    Publish(snapshot);
                if (save)
                    TrySave(snapshot, saveVersion);
            }
        }

        try
        {
            await Parallel.ForEachAsync(toRead,
                new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, _options.MaxParallelReads), CancellationToken = ct },
                (file, token) =>
                {
                    MediaItem? item = ReadItem(file, ref unreadable, ref metadataErrors);
                    if (item is not null)
                        fresh.Enqueue(item);

                    int n = Interlocked.Increment(ref read);
                    if (n % 100 == 0)
                        progress?.Report(new ScanProgress(found.Count, true, toRead.Count, n, Volatile.Read(ref unreadable)));

                    long now = stopwatch.ElapsedMilliseconds;
                    long published = Interlocked.Read(ref lastPublish);
                    if (now - published >= _options.PublishInterval.TotalMilliseconds &&
                        Interlocked.CompareExchange(ref lastPublish, now, published) == published)
                    {
                        long saved = Interlocked.Read(ref lastSave);
                        bool save = now - saved >= _options.SaveInterval.TotalMilliseconds &&
                                    Interlocked.CompareExchange(ref lastSave, now, saved) == saved;
                        Flush(save);
                    }
                    return ValueTask.CompletedTask;
                }).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }

        // 4. Final publish + save (also after cancellation, so progress isn't lost).
        if (!cancelled)
        {
            saveVersion = _reader.Version;
            _cacheStale = false;
            _cachedReaderVersion = _reader.Version;
        }
        Flush(save: true);
        progress?.Report(new ScanProgress(found.Count, true, toRead.Count, read, unreadable));

        var result = new ScanResult(
            Total: Items.Count,
            Added: added,
            Updated: updated,
            Removed: removed,
            Unchanged: unchanged,
            Unreadable: unreadable,
            MetadataErrors: metadataErrors,
            MissingFolders: missing,
            Elapsed: stopwatch.Elapsed,
            Cancelled: cancelled);

        Log.Info($"Scan {(cancelled ? "cancelled" : "finished")} in {stopwatch.Elapsed.TotalSeconds:0.0} s: " +
                 $"{result.Total} items, {added} added, {updated} updated, {removed} removed, " +
                 $"{unreadable} unreadable, {metadataErrors} without readable metadata, {missing.Count} folder(s) missing.");
        return result;
    }

    private bool EnumerateFolder(string folder, List<FoundFile> found, HashSet<string> seen,
        IProgress<ScanProgress>? progress, CancellationToken ct)
    {
        try
        {
            if (!Directory.Exists(folder))
                return false;

            var options = new EnumerationOptions
            {
                RecurseSubdirectories = _options.IncludeSubfolders,
                IgnoreInaccessible = true,
                AttributesToSkip = SkipAttributes,
                ReturnSpecialDirectories = false,
            };

            foreach (FileInfo info in new DirectoryInfo(folder).EnumerateFiles("*", options))
            {
                MediaKind? kind = MediaTypes.GetKind(info.Name);
                if (kind is null || (kind == MediaKind.Video && !_options.IncludeVideos))
                    continue;
                // macOS "._name.jpg" resource-fork files look like photos but aren't.
                if (info.Name.StartsWith("._", StringComparison.Ordinal))
                    continue;
                if (!seen.Add(info.FullName))
                    continue; // overlapping folders

                found.Add(new FoundFile(info.FullName, kind.Value, info.Length, info.LastWriteTimeUtc, info.CreationTimeUtc));
                if (found.Count % 1000 == 0)
                {
                    ct.ThrowIfCancellationRequested();
                    progress?.Report(new ScanProgress(found.Count, false, 0, 0, 0));
                }
            }
            // Subfolders that vanish are skipped without an error, so make sure the folder itself is still
            // there; otherwise its items would be taken for deleted.
            if (!Directory.Exists(folder))
                throw new DirectoryNotFoundException("The folder went away during the scan.");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // The drive went away mid-scan. Treat the whole folder as missing so its cached items are kept.
            Log.Warn($"Could not finish scanning '{folder}'.", ex);
            seen.RemoveWhere(p => IsUnder(p, folder));
            found.RemoveAll(f => IsUnder(f.Path, folder));
            return false;
        }
    }

    private MediaItem? ReadItem(FoundFile file, ref int unreadable, ref int metadataErrors)
    {
        MediaMetadata metadata;
        try
        {
            metadata = _reader.Read(file.Path, file.Kind);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Interlocked.Increment(ref unreadable);
            Log.Warn($"Skipped unreadable file '{file.Path}': {ex.Message}");
            return null;
        }
        catch (Exception ex)
        {
            Interlocked.Increment(ref metadataErrors);
            Log.Warn($"Metadata reader failed on '{file.Path}'.", ex);
            metadata = new MediaMetadata { Error = true };
        }

        if (metadata.Error)
            Interlocked.Increment(ref metadataErrors);

        return CreateItem(file, metadata);
    }

    private static MediaItem CreateItem(FoundFile file, MediaMetadata metadata)
    {
        DateTime taken;
        bool fromMetadata = metadata.Taken is not null;
        if (fromMetadata)
        {
            taken = metadata.Taken!.Value;
        }
        else
        {
            // Copies often get a new creation time but keep the modified time; the earlier is the better guess.
            DateTime utc = file.CreationUtc < file.LastWriteUtc && file.CreationUtc.Year > 1980 ? file.CreationUtc : file.LastWriteUtc;
            taken = DateTime.SpecifyKind(utc.ToLocalTime(), DateTimeKind.Unspecified);
        }

        return new MediaItem
        {
            Path = file.Path,
            Kind = file.Kind,
            Size = file.Size,
            LastWriteUtc = file.LastWriteUtc,
            Taken = taken,
            TakenFromMetadata = fromMetadata,
            Latitude = metadata.Latitude,
            Longitude = metadata.Longitude,
            Orientation = metadata.Orientation,
            Width = metadata.Width,
            Height = metadata.Height,
            DurationSeconds = metadata.DurationSeconds,
            MetadataError = metadata.Error,
        };
    }

    private void Publish(MediaItem[] items)
    {
        Volatile.Write(ref _items, items);
        ItemsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void TrySave(IReadOnlyCollection<MediaItem> items, int readerVersion)
    {
        try
        {
            _cache.Save(items, readerVersion);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn("Could not save the media index cache.", ex);
        }
    }

    private bool IsWanted(MediaItem item)
    {
        if (item.Kind == MediaKind.Video && !_options.IncludeVideos)
            return false;
        if (MediaTypes.GetKind(item.Path) != item.Kind)
            return false;

        foreach (string folder in _folders)
        {
            if (_options.IncludeSubfolders
                    ? IsUnder(item.Path, folder)
                    : string.Equals(Path.GetDirectoryName(item.Path), folder, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    /// <summary>True if <paramref name="path"/> is inside <paramref name="folder"/> (any depth).</summary>
    public static bool IsUnder(string path, string folder)
    {
        if (!path.StartsWith(folder, StringComparison.OrdinalIgnoreCase))
            return false;
        if (folder.Length > 0 && Path.EndsInDirectorySeparator(folder))
            return path.Length > folder.Length;
        return path.Length > folder.Length + 1 && (path[folder.Length] == '\\' || path[folder.Length] == '/');
    }

    private sealed record FoundFile(string Path, MediaKind Kind, long Size, DateTime LastWriteUtc, DateTime CreationUtc);
}
