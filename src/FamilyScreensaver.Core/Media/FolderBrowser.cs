namespace FamilyScreensaver.Core.Media;

/// <summary>
/// The photos and videos in one folder, oldest first, for stepping through a full-screen item's folder
/// with ← →: a way to dip into the time around a photo, whatever the screensaver's filters are.
/// Hidden items are skipped (except the one the browsing started from). UI-free so it can be tested.
/// </summary>
public sealed class FolderBrowser
{
    private readonly List<MediaItem> _items;

    private FolderBrowser(string folder, List<MediaItem> items)
    {
        Folder = folder;
        _items = items;
    }

    /// <summary>The folder's full path.</summary>
    public string Folder { get; }

    public int Count => _items.Count;

    /// <summary>Builds the list for the folder <paramref name="start"/> is in.</summary>
    public static FolderBrowser For(MediaItem start, IEnumerable<MediaItem> library, Func<string, bool> isHidden)
    {
        string folder = FolderOf(start.Path);
        var items = new List<MediaItem>();
        bool hasStart = false;
        foreach (MediaItem item in library)
        {
            if (!string.Equals(FolderOf(item.Path), folder, StringComparison.OrdinalIgnoreCase))
                continue;
            bool isStart = SamePath(item, start);
            if (isHidden(item.Path) && !isStart)
                continue;
            hasStart |= isStart;
            items.Add(item);
        }
        if (!hasStart)
            items.Add(start); // not indexed (yet), but it's what's on screen
        items.Sort(Compare);
        return new FolderBrowser(folder, items);
    }

    /// <summary>Same folder as this list (so it can be reused)?</summary>
    public bool Contains(MediaItem item) =>
        string.Equals(FolderOf(item.Path), Folder, StringComparison.OrdinalIgnoreCase) && IndexOf(item) >= 0;

    /// <summary>1-based position of <paramref name="item"/>, or 0 if it isn't in the list.</summary>
    public int PositionOf(MediaItem item) => IndexOf(item) + 1;

    /// <summary>
    /// The item <paramref name="delta"/> steps from <paramref name="current"/> (−1 = earlier, +1 = later),
    /// or null past either end.
    /// </summary>
    public MediaItem? Step(MediaItem current, int delta)
    {
        int index = IndexOf(current);
        if (index < 0)
            return null;
        int next = index + delta;
        return next >= 0 && next < _items.Count ? _items[next] : null;
    }

    private int IndexOf(MediaItem item) => _items.FindIndex(i => SamePath(i, item));

    /// <summary>By date taken, then file name (phone names like IMG_20170618_135004 sort in time order).</summary>
    private static int Compare(MediaItem a, MediaItem b)
    {
        int byDate = a.Taken.CompareTo(b.Taken);
        return byDate != 0 ? byDate : StringComparer.OrdinalIgnoreCase.Compare(Path.GetFileName(a.Path), Path.GetFileName(b.Path));
    }

    private static string FolderOf(string path) => Path.GetDirectoryName(path) ?? "";

    private static bool SamePath(MediaItem a, MediaItem b) => string.Equals(a.Path, b.Path, StringComparison.OrdinalIgnoreCase);
}
