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

    public IReadOnlyList<string> MissingFolders => _indexer.MissingFolders;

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
    /// Loads the cached index, then (unless <paramref name="rescan"/> is false, as for the little
    /// preview) rescans the folders in the background.
    /// </summary>
    public void Start(bool rescan = true)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                _indexer.LoadCache();
                if (!rescan)
                {
                    SetState(Picker.EligibleCount > 0 ? LibraryState.Ready : LibraryState.Empty);
                    return;
                }
                SetState(Picker.EligibleCount > 0 ? LibraryState.Ready : LibraryState.Scanning);

                ScanResult result = await _indexer.ScanAsync(cancellationToken: _cancellation.Token);
                _scanUnreadable = result.Unreadable;
                if (!result.Cancelled)
                    SetState(Picker.EligibleCount > 0 ? LibraryState.Ready : LibraryState.Empty);

                // Loading and rescanning a large index leaves a lot of short-lived garbage behind. The
                // screensaver may run for hours, so hand that memory back once now rather than holding it.
                System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, blocking: false, compacting: true);
            }
            catch (Exception ex)
            {
                Log.Error("Loading the photo library failed.", ex);
                SetState(Picker.EligibleCount > 0 ? LibraryState.Ready : LibraryState.Empty);
            }
        });
    }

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
