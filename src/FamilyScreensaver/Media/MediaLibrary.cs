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
    private static readonly TimeSpan SourceCheckInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan SourceConfirmDelay = TimeSpan.FromSeconds(1);

    private volatile IReadOnlyList<SourceFolder>? _sources;
    private volatile int _scanUnreadable;
    private readonly SemaphoreSlim _checkNow = new(0, 1);
    private readonly CancellationTokenSource _cancellation = new();
    private Task? _worker;
    private volatile bool _disposed;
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
        Picker.ItemFailed += (_, _) => CheckSourcesNow();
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
    /// The folders from Settings and whether each was found; null until they've been checked. They're checked
    /// again every few seconds for as long as the screensaver runs.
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
        _worker = Task.Run(async () =>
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
                SetSources(await check!, scanning: true);
                Task scan = ScanAsync();
                if (_sources!.Count > 0)
                    await WatchSourcesAsync(scan);
                await scan;
            }
            catch (Exception ex)
            {
                Log.Error("Loading the photo library failed.", ex);
                // Whatever is cached can still be shown; don't keep the screen waiting for the check.
                if (_sources is null)
                    SetSources(Array.Empty<SourceFolder>(), scanning: false);
                else
                    SetState(CurrentState(scanning: false));
            }
        });
    }

    /// <summary>Scans the folders. Never throws: a failed scan leaves the cached index in use.</summary>
    private async Task ScanAsync()
    {
        try
        {
            ScanResult result = await _indexer.ScanAsync(cancellationToken: _cancellation.Token);
            _scanUnreadable = result.Unreadable;
            if (!result.Cancelled)
                SetState(CurrentState(scanning: false));
        }
        catch (Exception ex)
        {
            Log.Error("Scanning the photo folders failed.", ex);
            SetState(CurrentState(scanning: false));
        }

        // Loading and rescanning a large index leaves a lot of short-lived garbage behind. The
        // screensaver may run for hours, so hand that memory back once now rather than holding it.
        System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, blocking: false, compacting: true);
    }

    /// <summary>
    /// Keeps checking the folders until the screensaver closes: every few seconds, and soon after a photo or
    /// video couldn't be opened. A folder that has gone is left out. When it's back, its photos can be picked
    /// again at once (from the cached index) and it's scanned for changes.
    /// </summary>
    private async Task WatchSourcesAsync(Task scan)
    {
        var watch = new FolderWatch(_sources!);
        bool confirm = false, rescan = false;
        while (true)
        {
            try
            {
                // The delay keeps a run of unreadable files from checking over and over.
                await Task.Delay(SourceConfirmDelay, _cancellation.Token);
                if (!confirm)
                    await _checkNow.WaitAsync(SourceCheckInterval - SourceConfirmDelay, _cancellation.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            FolderChanges changes = watch.Update(await SourceFolders.CheckAsync(_indexer.Folders, SourceCheckTimeout));
            confirm = changes.CheckAgainSoon;
            if (changes.Recovered.Count > 0)
                Picker.RetryFolders(changes.Recovered);
            foreach (string folder in changes.Lost)
                Log.Warn($"Folder no longer available: {folder}");
            foreach (string folder in changes.Back)
                Log.Info($"Folder available again: {folder}");
            if (changes.Any)
                SetSources(watch.Sources, scanning: !scan.IsCompleted || changes.Back.Count > 0);

            rescan |= changes.Back.Count > 0;
            if (rescan && scan.IsCompleted)
            {
                rescan = false;
                scan = ScanAsync();
            }
        }
    }

    private void CheckSourcesNow()
    {
        if (_disposed)
            return;
        try
        {
            if (_checkNow.CurrentCount == 0)
                _checkNow.Release();
        }
        catch (Exception ex) when (ex is SemaphoreFullException or ObjectDisposedException)
        {
            // Another thread asked at the same moment, or we're shutting down.
        }
    }

    private void SetSources(IReadOnlyList<SourceFolder> sources, bool scanning)
    {
        if (_disposed)
            return;
        Picker.SetOfflineFolders(NotFound(sources));
        _sources = sources;
        // Before the event, so whoever handles it sees a state that goes with these folders.
        SetState(CurrentState(scanning));
        SourcesChanged?.Invoke(this, EventArgs.Empty);
    }

    private LibraryState CurrentState(bool scanning) =>
        Picker.EligibleCount > 0 ? LibraryState.Ready : scanning ? LibraryState.Scanning : LibraryState.Empty;

    private static IReadOnlyList<string> NotFound(IReadOnlyList<SourceFolder> sources) =>
        sources.Where(s => !s.Found).Select(s => s.Path).ToArray();

    private void SetState(LibraryState state)
    {
        if (_disposed || _state == state)
            return;
        _state = state;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        // A cancelled scan still saves its progress (atomically), so stopping here loses nothing.
        _cancellation.Cancel();
        if (_worker is null)
        {
            _cancellation.Dispose();
            _checkNow.Dispose();
        }
        else
        {
            _ = _worker.ContinueWith(_ =>
            {
                _cancellation.Dispose();
                _checkNow.Dispose();
            }, TaskScheduler.Default);
        }
    }
}
