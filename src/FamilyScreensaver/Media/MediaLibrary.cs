using FamilyScreensaver.Core;
using FamilyScreensaver.Core.Diagnostics;
using FamilyScreensaver.Core.Media;
using FamilyScreensaver.Core.Settings;

namespace FamilyScreensaver.Media;

public enum LibraryState
{
    /// <summary>Reading the cached index.</summary>
    Loading,

    /// <summary>The cache was empty; scanning folders for the first time.</summary>
    Scanning,

    /// <summary>Items are available (a background rescan may still be running).</summary>
    Ready,

    /// <summary>Scanning finished and nothing can be shown.</summary>
    Empty,
}

/// <summary>
/// The content pipeline for full-screen mode: loads the cached index, then rescans in the background,
/// and keeps the shared <see cref="MediaPicker"/> up to date.
/// </summary>
internal sealed class MediaLibrary : IDisposable
{
    private readonly MediaIndexer _indexer;
    private readonly UserMarksStore _marksStore;
    private static readonly TimeSpan SourceCheckTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan SourceRetryInterval = TimeSpan.FromSeconds(5);

    private volatile IReadOnlyList<SourceFolder>? _sources;
    private volatile int _scanUnreadable;
    private readonly CancellationTokenSource _cancellation = new();
    private volatile LibraryState _state = LibraryState.Loading;

    public MediaLibrary(AppSettings settings)
    {
        _marksStore = new UserMarksStore(AppPaths.MarksFile);
        Marks = _marksStore.Load();
        Picker = new MediaPicker(PickerOptions.FromSettings(settings), Marks)
        {
            // The index already leaves videos out when they're turned off; this also covers a cached
            // index from before the setting changed.
            PhotosOnly = !settings.IncludeVideos,
        };
        // Gentle on the network while the screensaver is showing photos.
        var options = IndexerOptions.FromSettings(settings);
        _indexer = new MediaIndexer(
            new IndexerOptions
            {
                Folders = options.Folders,
                IncludeSubfolders = options.IncludeSubfolders,
                IncludeVideos = options.IncludeVideos,
                MaxParallelReads = 2,
            },
            new IndexCacheStore(AppPaths.IndexFile),
            new MetadataReader());
        _indexer.ItemsChanged += (_, _) => Picker.SetItems(_indexer.Items);
    }

    public MediaPicker Picker { get; }

    public UserMarks Marks { get; }

    /// <summary>Everything indexed (before any filter), minus videos when they're turned off.</summary>
    public IEnumerable<MediaItem> AllItems =>
        Picker.PhotosOnly ? _indexer.Items.Where(i => i.Kind != MediaKind.Video) : _indexer.Items;

    public LibraryState State => _state;

    /// <summary>Folders that can't be reached now, or couldn't be during the last scan.</summary>
    public IReadOnlyList<string> MissingFolders =>
        NotFound(_sources ?? Array.Empty<SourceFolder>()).Union(_indexer.MissingFolders, StringComparer.OrdinalIgnoreCase).ToArray();

    /// <summary>
    /// The folders from Settings and whether each was found; null until they've been checked. Folders that
    /// weren't found are checked again every few seconds.
    /// </summary>
    public IReadOnlyList<SourceFolder>? Sources => _sources;

    /// <summary>Raised (on a background thread) when <see cref="Sources"/> changes.</summary>
    public event EventHandler? SourcesChanged;

    /// <summary>Files the scan this session couldn't read.</summary>
    public int ScanUnreadableCount => _scanUnreadable;

    /// <summary>Saves hidden/favorite marks. Returns false (and logs) if that failed.</summary>
    public bool SaveMarks()
    {
        try
        {
            _marksStore.Save(Marks);
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("Saving hidden/favorite marks failed.", ex);
            return false;
        }
    }

    /// <summary>Raised (on a background thread) when <see cref="State"/> changes.</summary>
    public event EventHandler? StateChanged;

    /// <summary>
    /// Loads the cached index and checks that the folders can be reached, then (unless
    /// <paramref name="rescan"/> is false, as for the little preview) rescans them in the background.
    /// </summary>
    public void Start(bool rescan = true)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                Task<IReadOnlyList<SourceFolder>>? check = rescan ? SourceFolders.CheckAsync(_indexer.Folders, SourceCheckTimeout) : null;
                _indexer.LoadCache();
                if (!rescan)
                {
                    SetState(Picker.EligibleCount > 0 ? LibraryState.Ready : LibraryState.Empty);
                    return;
                }
                SetSources(await check!);
                SetState(Picker.EligibleCount > 0 ? LibraryState.Ready : LibraryState.Scanning);

                Task scan = ScanAsync();
                if (NotFound(_sources!).Count > 0)
                    await WatchMissingAsync(scan);
                await scan;

                // Loading and rescanning a large index leaves a lot of short-lived garbage behind. The
                // screensaver may run for hours, so hand that memory back once now rather than holding it.
                System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, blocking: false, compacting: true);
            }
            catch (Exception ex)
            {
                Log.Error("Loading the photo library failed.", ex);
                // Whatever is cached can still be shown; don't keep the screen waiting for the check.
                if (_sources is null)
                    SetSources(Array.Empty<SourceFolder>());
                SetState(Picker.EligibleCount > 0 ? LibraryState.Ready : LibraryState.Empty);
            }
        });
    }

    private async Task ScanAsync()
    {
        ScanResult result = await _indexer.ScanAsync(cancellationToken: _cancellation.Token);
        _scanUnreadable = result.Unreadable;
        if (!result.Cancelled)
            SetState(Picker.EligibleCount > 0 ? LibraryState.Ready : LibraryState.Empty);
    }

    /// <summary>
    /// Keeps checking the folders that weren't found. When one is back, its photos can be picked again at
    /// once (from the cached index) and it's scanned for changes.
    /// </summary>
    private async Task WatchMissingAsync(Task scan)
    {
        while (NotFound(_sources!) is { Count: > 0 } missing)
        {
            try
            {
                await Task.Delay(SourceRetryInterval, _cancellation.Token);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            IReadOnlyList<SourceFolder> now = await SourceFolders.CheckAsync(missing, SourceCheckTimeout);
            string[] back = now.Where(s => s.Found).Select(s => s.Path).ToArray();
            if (back.Length == 0)
                continue;

            foreach (string folder in back)
                Log.Info($"Folder available again: {folder}");
            SetSources(_sources!.Select(s => back.Contains(s.Path) ? s with { Found = true } : s).ToArray());
            SetState(Picker.EligibleCount > 0 ? LibraryState.Ready : LibraryState.Scanning);
            scan = ScanAfterAsync(scan);
        }
        await scan;
    }

    private async Task ScanAfterAsync(Task previous)
    {
        await previous;
        await ScanAsync();
    }

    private void SetSources(IReadOnlyList<SourceFolder> sources)
    {
        Picker.SetOfflineFolders(NotFound(sources));
        _sources = sources;
        SourcesChanged?.Invoke(this, EventArgs.Empty);
    }

    private static IReadOnlyList<string> NotFound(IReadOnlyList<SourceFolder> sources) =>
        sources.Where(s => !s.Found).Select(s => s.Path).ToArray();

    private void SetState(LibraryState state)
    {
        if (_state == state)
            return;
        _state = state;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        // A cancelled scan still saves its progress (atomically), so stopping here loses nothing.
        _cancellation.Cancel();
    }
}
