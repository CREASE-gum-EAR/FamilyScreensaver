using FamilyScreensaver.Core.Geo;
using FamilyScreensaver.Core.Settings;

namespace FamilyScreensaver.Core.Media;

public sealed class PickerOptions
{
    public int FavoriteBoost { get; init; } = 3;
    public int OnThisDayBoost { get; init; } = 4;
    public int OnThisDayWindowDays { get; init; } = 3;

    /// <summary>Recently shown items are excluded (capped at half the eligible items for small libraries).</summary>
    public int RecentCapacity { get; init; } = 200;

    public static PickerOptions FromSettings(AppSettings settings) => new()
    {
        FavoriteBoost = settings.FavoriteBoost,
        OnThisDayBoost = settings.OnThisDayBoost,
        OnThisDayWindowDays = settings.OnThisDayWindowDays,
    };
}

/// <summary>
/// Chooses what to show next. One instance is shared by every monitor. Thread-safe.
/// <list type="bullet">
/// <item>Hidden items are never picked. Favorites and "on this day" items get weight multipliers.</item>
/// <item>Items are ordered by date taken, and picks follow a <see cref="LowDiscrepancySequence"/> over the
/// cumulative weights, so consecutive picks come from different parts of the timeline.</item>
/// <item>Recently shown items and items currently on screen are skipped. Callers must
/// <see cref="Release"/> an item when its tile goes away, so it can't be on two monitors at once.</item>
/// </list>
/// </summary>
public sealed class MediaPicker
{
    private const int MaxSequenceTries = 32;

    private readonly object _gate = new();
    private readonly PickerOptions _options;
    private readonly UserMarks _marks;
    private readonly Func<DateTime> _clock;
    private readonly LowDiscrepancySequence _pickSequence;
    private readonly LowDiscrepancySequence _clipSequence;

    private MediaItem[] _items = Array.Empty<MediaItem>();
    private double[] _cumulative = Array.Empty<double>();
    private double _totalWeight;
    private int _eligibleCount;
    private int _onThisDayCount;

    private readonly HashSet<string> _inUse = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _recentSet = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> _recentQueue = new();

    private readonly HashSet<string> _unavailable = new(StringComparer.OrdinalIgnoreCase);

    private IReadOnlyList<string> _offlineFolders = Array.Empty<string>();

    private bool _dirty = true;
    private bool _onThisDayOnly;
    private bool _photosOnly;
    private LocationFilter? _location;
    private int _marksVersion = -1;
    private DateOnly _weightsDate;

    public MediaPicker(PickerOptions options, UserMarks marks, Func<DateTime>? clock = null, int? seed = null)
    {
        _options = options;
        _marks = marks;
        _clock = clock ?? (() => DateTime.Now);
        var random = seed is null ? new Random() : new Random(seed.Value);
        _pickSequence = new LowDiscrepancySequence(random.NextDouble());
        _clipSequence = new LowDiscrepancySequence(random.NextDouble());
    }

    /// <summary>Show only "on this day" items. Has no effect on what is already on screen.</summary>
    public bool OnThisDayOnly
    {
        get { lock (_gate) return _onThisDayOnly; }
        set
        {
            lock (_gate)
            {
                if (_onThisDayOnly == value)
                    return;
                _onThisDayOnly = value;
                _dirty = true;
            }
        }
    }

    /// <summary>
    /// Show only items taken inside (or outside) a circle; null shows everything. Combines with
    /// <see cref="OnThisDayOnly"/>. Has no effect on what is already on screen.
    /// </summary>
    public LocationFilter? Location
    {
        get { lock (_gate) return _location; }
        set
        {
            lock (_gate)
            {
                if (_location == value)
                    return;
                _location = value;
                _dirty = true;
            }
        }
    }

    /// <summary>Skip videos (until video tiles exist, or when a layout can't show them).</summary>
    public bool PhotosOnly
    {
        get { lock (_gate) return _photosOnly; }
        set
        {
            lock (_gate)
            {
                if (_photosOnly == value)
                    return;
                _photosOnly = value;
                _dirty = true;
            }
        }
    }

    /// <summary>Raised on the calling thread when an item couldn't be shown: its folder may have gone away.</summary>
    public event EventHandler? ItemFailed;

    /// <summary>
    /// Excludes an item because it couldn't be opened or decoded: for the rest of this session, unless its
    /// folder turns out to have been away (<see cref="RetryFolders"/>, <see cref="SetOfflineFolders"/>).
    /// Also releases it.
    /// </summary>
    public void MarkUnavailable(MediaItem item)
    {
        lock (_gate)
        {
            _inUse.Remove(item.Path);
            if (_unavailable.Add(item.Path))
                _dirty = true;
        }
        ItemFailed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Gives items in these folders that couldn't be opened a fresh chance: the folder was away for a moment.</summary>
    public void RetryFolders(IReadOnlyList<string> folders)
    {
        lock (_gate)
        {
            if (_unavailable.RemoveWhere(path => folders.Any(folder => MediaIndexer.IsUnder(path, folder))) > 0)
                _dirty = true;
        }
    }

    /// <summary>
    /// Leaves out everything in these folders (an unplugged drive, an offline server) until a later call
    /// without them. Items from a folder that's back get a fresh chance even if they couldn't be opened before.
    /// </summary>
    public void SetOfflineFolders(IReadOnlyList<string> folders)
    {
        lock (_gate)
        {
            string[] back = _offlineFolders.Except(folders, StringComparer.OrdinalIgnoreCase).ToArray();
            if (back.Length == 0 && folders.Count == _offlineFolders.Count)
                return;
            _unavailable.RemoveWhere(path => back.Any(folder => MediaIndexer.IsUnder(path, folder)));
            _offlineFolders = folders.ToArray();
            _dirty = true;
        }
    }

    /// <summary>Items that can currently be picked (not hidden; "on this day" when that mode is on).</summary>
    public int EligibleCount
    {
        get { lock (_gate) { EnsureWeights(); return _eligibleCount; } }
    }

    /// <summary>Non-hidden items taken around today's date in earlier years (within <see cref="Location"/>, if set).</summary>
    public int OnThisDayCount
    {
        get { lock (_gate) { EnsureWeights(); return _onThisDayCount; } }
    }

    /// <summary>Replaces the library (e.g. when the indexer publishes a new snapshot).</summary>
    public void SetItems(IReadOnlyList<MediaItem> items)
    {
        MediaItem[] sorted = IsSorted(items)
            ? items.ToArray()
            : items.OrderBy(i => i.Taken)
                   .ThenBy(i => i.Path, StringComparer.OrdinalIgnoreCase)
                   .ToArray();

        lock (_gate)
        {
            _items = sorted;
            _dirty = true;
        }
    }

    private static bool IsSorted(IReadOnlyList<MediaItem> items)
    {
        for (int i = 1; i < items.Count; i++)
        {
            int byDate = items[i - 1].Taken.CompareTo(items[i].Taken);
            if (byDate > 0 || (byDate == 0 && string.Compare(items[i - 1].Path, items[i].Path, StringComparison.OrdinalIgnoreCase) > 0))
                return false;
        }
        return true;
    }

    private bool IsOffline(string path)
    {
        foreach (string folder in _offlineFolders)
        {
            if (MediaIndexer.IsUnder(path, folder))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Picks the next item and marks it in use. Returns null when nothing is available (empty library,
    /// everything hidden, or every eligible item already on screen).
    /// </summary>
    public MediaItem? PickNext()
    {
        lock (_gate)
        {
            EnsureWeights();
            if (_totalWeight <= 0)
                return null;

            TrimRecent(Math.Min(_options.RecentCapacity, _eligibleCount / 2));

            int index = -1;
            for (int attempt = 0; attempt < MaxSequenceTries; attempt++)
            {
                int candidate = IndexAt(_pickSequence.Next() * _totalWeight);
                if (!IsBlocked(_items[candidate].Path))
                {
                    index = candidate;
                    break;
                }
                index = -candidate - 1; // remember where we landed for the fallback scan
            }

            if (index < 0)
                index = FallbackScan(-index - 1);
            if (index < 0)
                return null;

            MediaItem item = _items[index];
            _inUse.Add(item.Path);
            if (_recentSet.Add(item.Path))
                _recentQueue.Enqueue(item.Path);
            return item;
        }
    }

    /// <summary>
    /// "Time &amp; Place Moments": the moment around <paramref name="seed"/> (normally just returned by
    /// <see cref="PickNext"/>), in time order — the eligible items taken nearby in one run (see
    /// <see cref="Layouts.Moments.Around"/>), skipping any on screen elsewhere. Nothing is claimed: call
    /// <see cref="Claim(IEnumerable{MediaItem})"/> with the items actually shown. (Claiming a whole
    /// several-hundred-photo moment flooded the recently-shown list, which holds about 200, so every
    /// earlier moment became eligible again at once.)
    /// </summary>
    public List<MediaItem> MomentAround(MediaItem seed)
    {
        lock (_gate)
        {
            EnsureWeights();
            int seedIndex = IndexOf(seed);
            if (seedIndex < 0)
                return new List<MediaItem> { seed };
            return Layouts.Moments.Around(_items, seedIndex, i =>
                Weight(i) > 0 && !_inUse.Contains(_items[i].Path));
        }
    }

    /// <summary>Marks items in use again (e.g. going back to an earlier moment).</summary>
    public void Claim(IEnumerable<MediaItem> items)
    {
        lock (_gate)
        {
            foreach (MediaItem item in items)
                Claim(item);
        }
    }

    /// <summary>
    /// Remembers every item of a moment just shown (not only the sampled ones), so another of its photos
    /// doesn't soon seed the same moment again (see <see cref="InRecentMoment"/>).
    /// </summary>
    public void NoteMoment(IEnumerable<MediaItem> moment)
    {
        lock (_gate)
        {
            foreach (MediaItem item in moment)
            {
                if (_momentSet.Add(item.Path))
                    _momentQueue.Enqueue(item.Path);
            }
            while (_momentQueue.Count > RecentMomentPaths)
                _momentSet.Remove(_momentQueue.Dequeue());
        }
    }

    /// <summary>True if <paramref name="item"/> belongs to a moment shown recently (or on screen now).</summary>
    public bool InRecentMoment(MediaItem item)
    {
        lock (_gate)
            return _momentSet.Contains(item.Path);
    }

    /// <summary>How many photos' worth of recent moments <see cref="InRecentMoment"/> remembers.</summary>
    public const int RecentMomentPaths = 5000;

    private readonly HashSet<string> _momentSet = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> _momentQueue = new();

    private void Claim(MediaItem item)
    {
        _inUse.Add(item.Path);
        if (_recentSet.Add(item.Path))
            _recentQueue.Enqueue(item.Path);
    }

    private double Weight(int i) => _cumulative[i] - (i == 0 ? 0 : _cumulative[i - 1]);

    /// <summary>Index of <paramref name="item"/> in the time-sorted list, or -1.</summary>
    private int IndexOf(MediaItem item)
    {
        int lo = 0, hi = _items.Length - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            if (_items[mid].Taken < item.Taken)
                lo = mid + 1;
            else
                hi = mid - 1;
        }
        for (int i = lo; i < _items.Length && _items[i].Taken == item.Taken; i++)
        {
            if (string.Equals(_items[i].Path, item.Path, StringComparison.OrdinalIgnoreCase))
                return i;
        }
        return -1;
    }

    /// <summary>Call when an item's tile leaves the screen.</summary>
    public void Release(MediaItem item)
    {
        lock (_gate)
            _inUse.Remove(item.Path);
    }

    /// <summary>
    /// Where to start a clip, in seconds: spread evenly over the video with the same low-discrepancy
    /// method, or 0 when the video is no longer than the clip (or its length is unknown).
    /// </summary>
    public double ChooseClipStart(double? durationSeconds, double clipSeconds)
    {
        if (durationSeconds is not { } duration || duration <= clipSeconds)
            return 0;
        lock (_gate)
            return _clipSequence.Next() * (duration - clipSeconds);
    }

    private bool IsBlocked(string path) => _inUse.Contains(path) || _recentSet.Contains(path);

    /// <summary>Nearest eligible item not on screen, ignoring the recent list.</summary>
    private int FallbackScan(int start)
    {
        for (int offset = 0; offset < _items.Length; offset++)
        {
            int i = (start + offset) % _items.Length;
            double weight = _cumulative[i] - (i == 0 ? 0 : _cumulative[i - 1]);
            if (weight > 0 && !_inUse.Contains(_items[i].Path))
                return i;
        }
        return -1;
    }

    /// <summary>First index whose cumulative weight exceeds <paramref name="target"/>.</summary>
    private int IndexAt(double target)
    {
        int index = Array.BinarySearch(_cumulative, target);
        index = index >= 0 ? index + 1 : ~index;
        // Skip zero-weight entries that share the same cumulative value, and guard the upper edge.
        while (index < _cumulative.Length - 1 && _cumulative[index] <= target)
            index++;
        return Math.Min(index, _cumulative.Length - 1);
    }

    private void TrimRecent(int limit)
    {
        while (_recentQueue.Count > limit)
            _recentSet.Remove(_recentQueue.Dequeue());
    }

    private void EnsureWeights()
    {
        DateOnly today = DateOnly.FromDateTime(_clock());
        int marksVersion = _marks.Version;
        if (!_dirty && marksVersion == _marksVersion && today == _weightsDate)
            return;

        var cumulative = new double[_items.Length];
        double total = 0;
        int eligible = 0, onThisDay = 0;

        for (int i = 0; i < _items.Length; i++)
        {
            MediaItem item = _items[i];
            double weight = 0;
            bool excluded = _marks.IsHidden(item.Path) ||
                            _unavailable.Contains(item.Path) ||
                            IsOffline(item.Path) ||
                            (_photosOnly && item.Kind != MediaKind.Photo) ||
                            (_location is not null && !_location.Matches(item));
            if (!excluded)
            {
                bool isOnThisDay = OnThisDay.Matches(item, today, _options.OnThisDayWindowDays);
                if (isOnThisDay)
                    onThisDay++;

                if (!_onThisDayOnly || isOnThisDay)
                {
                    weight = 1;
                    if (_marks.IsFavorite(item.Path))
                        weight *= Math.Max(1, _options.FavoriteBoost);
                    if (isOnThisDay)
                        weight *= Math.Max(1, _options.OnThisDayBoost);
                    eligible++;
                }
            }
            total += weight;
            cumulative[i] = total;
        }

        _cumulative = cumulative;
        _totalWeight = total;
        _eligibleCount = eligible;
        _onThisDayCount = onThisDay;
        _dirty = false;
        _marksVersion = marksVersion;
        _weightsDate = today;
    }
}
