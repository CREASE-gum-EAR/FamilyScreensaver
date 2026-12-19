using FamilyScreensaver.Core.Geo;
using FamilyScreensaver.Core.Media;

namespace FamilyScreensaver.Core.Layouts;

/// <summary>A tile's place on screen (DIPs).</summary>
public readonly record struct TileRect(double X, double Y, double Width, double Height);

/// <summary>
/// "Time &amp; Place Moments" style: a moment is the run of photos around a seed photo, by the same rule as
/// the G key — within <see cref="LocationFilter.AroundHereRadiusKm"/> of it, with no gap longer than
/// <see cref="LocationFilter.ClusterGap"/> between one photo and the next. A seed without GPS uses its
/// own folder instead of the radius.
/// </summary>
public static class Moments
{
    /// <summary>Widest / narrowest a tile may be in the arrangement; beyond that the photo is cropped.</summary>
    public const double MinAspect = 0.5, MaxAspect = 2.4;

    /// <summary>Most tiles for a moment, from the Rows setting (3 rows → 12).</summary>
    public static int MaxTiles(int rows) => Math.Clamp(rows * 4, 6, 24);

    /// <summary>
    /// The moment around <paramref name="seedIndex"/> in <paramref name="byTime"/> (sorted by
    /// <see cref="MediaItem.Taken"/>), in time order, seed included. Items that belong to the moment but
    /// fail <paramref name="include"/> (hidden, on another screen…) still bridge gaps; they just aren't
    /// returned. Only looks at items near the seed in time, so it's cheap on a big library.
    /// </summary>
    public static List<MediaItem> Around(IReadOnlyList<MediaItem> byTime, int seedIndex, Func<int, bool> include)
    {
        MediaItem seed = byTime[seedIndex];
        Func<MediaItem, bool> belongs = BelongsWith(seed);

        var before = new List<MediaItem>();
        DateTime edge = seed.Taken;
        for (int i = seedIndex - 1; i >= 0; i--)
        {
            MediaItem item = byTime[i];
            if (edge - item.Taken > LocationFilter.ClusterGap)
                break;
            if (!belongs(item))
                continue;
            edge = item.Taken;
            if (include(i))
                before.Add(item);
        }

        var moment = new List<MediaItem>(before.Count + 8);
        for (int i = before.Count - 1; i >= 0; i--)
            moment.Add(before[i]);
        moment.Add(seed);

        edge = seed.Taken;
        for (int i = seedIndex + 1; i < byTime.Count; i++)
        {
            MediaItem item = byTime[i];
            if (item.Taken - edge > LocationFilter.ClusterGap)
                break;
            if (!belongs(item))
                continue;
            edge = item.Taken;
            if (include(i))
                moment.Add(item);
        }
        return moment;
    }

    private static Func<MediaItem, bool> BelongsWith(MediaItem seed)
    {
        if (seed.Latitude is { } lat && seed.Longitude is { } lon)
        {
            return item => item.Latitude is { } itemLat && item.Longitude is { } itemLon &&
                           ReverseGeocoder.DistanceKm(lat, lon, itemLat, itemLon) <= LocationFilter.AroundHereRadiusKm;
        }
        string folder = Path.GetDirectoryName(seed.Path) ?? "";
        return item => string.Equals(Path.GetDirectoryName(item.Path), folder, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// At most <paramref name="max"/> of <paramref name="moment"/> (time order), always including
    /// <paramref name="seed"/>. Stratified: the moment is cut into <paramref name="max"/> equal runs and one
    /// item is drawn at random from each, so the pick spans the whole moment but differs every time.
    /// (Evenly spaced positions without the random draw gave the exact same photos, and so the exact
    /// same layout, every time a big moment came round.)
    /// </summary>
    public static List<MediaItem> Sample(IReadOnlyList<MediaItem> moment, MediaItem seed, int max, Random random)
    {
        int count = moment.Count;
        if (count <= max)
            return moment.ToList();
        int seedIndex = -1;
        for (int i = 0; i < count; i++)
        {
            if (ReferenceEquals(moment[i], seed) || string.Equals(moment[i].Path, seed.Path, StringComparison.OrdinalIgnoreCase))
            {
                seedIndex = i;
                break;
            }
        }

        var picks = new int[max];
        for (int k = 0; k < max; k++)
        {
            int from = (int)((long)k * count / max), to = (int)((long)(k + 1) * count / max); // [from, to), never empty
            picks[k] = seedIndex >= from && seedIndex < to ? seedIndex : random.Next(from, to);
        }

        // At least one video when the moment has any: a random one takes the place of its stretch's pick
        // (or, if that's the seed, of a neighbouring stretch's), keeping time order.
        if (max > 1 && !picks.Any(i => moment[i].Kind == MediaKind.Video))
        {
            int[] videos = Enumerable.Range(0, count).Where(i => moment[i].Kind == MediaKind.Video).ToArray();
            if (videos.Length > 0)
            {
                int video = videos[random.Next(videos.Length)];
                int k = (int)((long)video * max / count);
                while (k < max - 1 && (long)(k + 1) * count / max <= video)
                    k++; // integer rounding: make sure stretch k really holds the video
                if (picks[k] == seedIndex)
                    k = k > 0 ? k - 1 : k + 1;
                picks[k] = video;
                Array.Sort(picks);
            }
        }
        return picks.Select(i => moment[i]).ToList();
    }

    /// <summary>
    /// Lays out photos of the given aspect ratios (width / height), in order, as justified rows that fill
    /// as much of <paramref name="width"/> × <paramref name="height"/> as possible: every row spans the same
    /// width, and the whole block is centered. Tries every row count and keeps the one covering the most area.
    /// Deliberately not randomized: the other row counts leave 40% or more of the screen empty; variety comes
    /// from <see cref="Sample"/> choosing different photos (different shapes give different rows).
    /// </summary>
    public static IReadOnlyList<TileRect> Arrange(IReadOnlyList<double> aspects, double width, double height, double gap)
    {
        int n = aspects.Count;
        if (n == 0 || width <= 0 || height <= 0)
            return Array.Empty<TileRect>();
        double[] a = aspects.Select(x => double.IsFinite(x) && x > 0 ? Math.Clamp(x, MinAspect, MaxAspect) : 1.5).ToArray();

        IReadOnlyList<TileRect>? best = null;
        double bestArea = -1;
        for (int rows = 1; rows <= Math.Min(n, 8); rows++)
        {
            List<int> breaks = Partition(a, rows);
            IReadOnlyList<TileRect> tiles = Place(a, breaks, width, height, gap, out double area);
            if (area > bestArea * 1.0001)
            {
                bestArea = area;
                best = tiles;
            }
        }
        return best!;
    }

    /// <summary>Row start indices: splits the sequence into <paramref name="rows"/> runs of about equal total aspect.</summary>
    private static List<int> Partition(double[] a, int rows)
    {
        double total = a.Sum();
        var starts = new List<int> { 0 };
        double sum = 0;
        for (int i = 0; i < a.Length && starts.Count < rows; i++)
        {
            int remainingItems = a.Length - i - 1;
            int remainingRows = rows - starts.Count;
            double target = total * starts.Count / rows;
            sum += a[i];
            // Break after i when we've reached the target (or must, to leave one item per remaining row).
            bool reached = sum >= target - a[i] / 2;
            if ((reached && remainingItems >= remainingRows) || remainingItems == remainingRows)
                starts.Add(i + 1);
        }
        return starts;
    }

    private static IReadOnlyList<TileRect> Place(double[] a, List<int> starts, double width, double height, double gap, out double area)
    {
        int rows = starts.Count;
        var rowHeights = new double[rows];
        double total = gap * (rows - 1);
        for (int r = 0; r < rows; r++)
        {
            int from = starts[r], to = r + 1 < rows ? starts[r + 1] : a.Length;
            double sumA = 0;
            for (int i = from; i < to; i++)
                sumA += a[i];
            rowHeights[r] = (width - gap * (to - from - 1)) / sumA;
            total += rowHeights[r];
        }

        // Too tall: shrink the whole block (narrower rows, centered).
        double scale = total > height ? height / total : 1;
        double blockWidth = width * scale;
        double x0 = (width - blockWidth) / 2;
        double y = (height - total * scale) / 2;

        var tiles = new List<TileRect>(a.Length);
        area = 0;
        for (int r = 0; r < rows; r++)
        {
            int from = starts[r], to = r + 1 < rows ? starts[r + 1] : a.Length;
            double h = rowHeights[r] * scale;
            double x = x0;
            for (int i = from; i < to; i++)
            {
                double w = a[i] * h;
                tiles.Add(new TileRect(x, y, w, h));
                area += w * h;
                x += w + gap * scale;
            }
            y += h + gap * scale;
        }
        return tiles;
    }
}
