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

    private const int SeedTries = 8;

    /// <summary>
    /// The next moment to show: a seed from the picker and its moment, sampled down to <paramref name="max"/>
    /// items. Prefers a moment not shown recently (here or on another screen), then one of at least
    /// <paramref name="enough"/> items, then the biggest. Only the sampled items stay claimed. Null if there's
    /// nothing to show.
    /// </summary>
    public static List<MediaItem>? Pick(MediaPicker picker, int max, int enough, Random random)
    {
        var seeds = new List<MediaItem>();   // PickNext claimed each; all but the chosen one go back
        (MediaItem Seed, List<MediaItem> Items, (bool, bool, int) Rank)? best = null;
        for (int attempt = 0; attempt < SeedTries; attempt++)
        {
            if (picker.PickNext() is not { } seed)
                break;
            seeds.Add(seed);
            bool fresh = !picker.InRecentMoment(seed);
            List<MediaItem> moment = picker.MomentAround(seed);
            var rank = (fresh, moment.Count >= enough, moment.Count);
            if (best is null || rank.CompareTo(best.Value.Rank) > 0)
                best = (seed, moment, rank);
            if (fresh && moment.Count >= enough)
                break;
        }
        foreach (MediaItem seed in seeds.Where(s => !ReferenceEquals(s, best?.Seed)))
            picker.Release(seed);
        if (best is not { } chosen)
            return null;

        List<MediaItem> sample = Sample(chosen.Items, chosen.Seed, max, random);
        picker.Claim(sample);
        picker.NoteMoment(chosen.Items);
        return sample;
    }

    /// <summary>Shapes the text cards may take: always portrait, so they take little room from the photos.</summary>
    private static readonly double[] CardAspects = { 0.5, 0.6, 0.7, 0.78 };

    /// <summary>A card narrower than this share of the screen's shorter side would be hard to read.</summary>
    private const double MinCardWidth = 0.12;

    private static readonly double[] NoCard = { 1 };

    /// <summary>How much more (or less) each row holds than the one above it; uneven rows fill gaps even ones leave.</summary>
    private static readonly double[] RowSkews = { 1, 0.85, 1.2, 0.7, 1.45, 0.55, 1.8, 0.45, 2.2, 0.35, 2.9 };

    /// <summary>The shortest row is at least this much of the tallest, so no photo or card gets tiny beside a huge one.</summary>
    public const double MinRowRatio = 0.4;

    /// <summary>Rows may be made this much taller or shorter to fill the screen, which crops the photos by up to a fifth.</summary>
    public const double MaxStretch = 1.25;

    /// <summary>
    /// Lays out the photos (given as width / height, in order) and the text cards as justified rows: every row
    /// spans the same width, and the whole block is centered. The place card (First) is at the left of the
    /// shortest row; the clock card (Last; empty unless <paramref name="lastCard"/>) comes after the last photo.
    /// Photos are cropped by at most <see cref="MaxStretch"/> to close a gap. Of many arrangements, keeps the one
    /// that fills the screen best, varying the cards' shapes too. A card's area counts half as much as a
    /// photo's: otherwise the cards would grow at the photos' expense.
    /// Deliberately not randomized: variety comes from <see cref="Sample"/> choosing different photos
    /// (different shapes give different rows).
    /// </summary>
    public static (TileRect First, IReadOnlyList<TileRect> Photos, TileRect Last) ArrangeWithCards(
        IReadOnlyList<double> photoAspects, double width, double height, double gap, bool lastCard = true)
    {
        List<TileRect>? best = null;
        int bestCard = 0;
        double bestScore = double.NegativeInfinity;
        int count = photoAspects.Count;
        var aspects = new double[count + (lastCard ? 1 : 0)];
        for (int i = 0; i < count; i++)
            aspects[i] = photoAspects[i];
        foreach (double last in lastCard ? CardAspects : NoCard)
        {
            if (lastCard)
                aspects[^1] = last;
            foreach ((List<TileRect> tiles, int card, double stretch) in Arrangements(aspects, width, height, gap))
            {
                double score = tiles.Sum(Area) - (Area(tiles[card]) + (lastCard ? Area(tiles[^1]) : 0)) / 2;
                score *= Math.Sqrt(Math.Min(stretch, 1 / stretch)); // cropping is worse than not, but better than a gap
                double narrowest = Math.Min(tiles[card].Width, lastCard ? tiles[^1].Width : double.MaxValue);
                if (tiles[card].Height < MinRowRatio * tiles.Max(t => t.Height) || narrowest < MinCardWidth * Math.Min(width, height))
                    score -= width * height; // only if there's nothing better
                if (score > bestScore)
                {
                    bestScore = score;
                    best = tiles;
                    bestCard = card;
                }
            }
        }
        if (best is null)
            return (default, Array.Empty<TileRect>(), default);
        TileRect place = best[bestCard];
        best.RemoveAt(bestCard);
        return (place, best.Take(count).ToArray(), lastCard ? best[^1] : default);

        static double Area(TileRect t) => t.Width * t.Height;
    }

    /// <summary>
    /// Arrangements with each sensible number of rows, even and uneven, and the place card (at index Card) at
    /// the start of each row that it makes, or leaves, the shortest.
    /// </summary>
    private static IEnumerable<(List<TileRect> Tiles, int Card, double Stretch)> Arrangements(IReadOnlyList<double> aspects, double width, double height, double gap)
    {
        int n = aspects.Count;
        if (n == 0 || width <= 0 || height <= 0)
            yield break;
        double[] a = aspects.Select(x => double.IsFinite(x) && x > 0 ? Math.Clamp(x, MinAspect, MaxAspect) : 1.5).ToArray();
        for (int rows = 1; rows <= Math.Min(n, 8); rows++)
        {
            foreach (double skew in RowSkews)
            {
                List<int> starts = Partition(a, rows, skew);
                for (int row = 0; row < starts.Count; row++)
                {
                    int card = starts[row];
                    List<int> withCard = starts.Select((s, r) => r > row ? s + 1 : s).ToList();
                    foreach (double shape in CardAspects)
                    {
                        double[] all = a.Take(card).Append(shape).Concat(a.Skip(card)).ToArray();
                        (List<TileRect> tiles, double stretch) = Place(all, withCard, width, height, gap);
                        if (tiles[card].Height <= tiles.Min(t => t.Height) + 0.01)
                            yield return (tiles, card, stretch);
                    }
                }
                if (rows == 1)
                    break;
            }
        }
    }

    /// <summary>Row start indices: splits the sequence into <paramref name="rows"/> runs, each with about <paramref name="skew"/> times the total aspect of the one before.</summary>
    private static List<int> Partition(double[] a, int rows, double skew)
    {
        double total = a.Sum(), shares = 0;
        for (int r = 0; r < rows; r++)
            shares += Math.Pow(skew, r);
        double target = total / shares, share = target; // where the current row should end, and its size
        var starts = new List<int> { 0 };
        double sum = 0;
        for (int i = 0; i < a.Length && starts.Count < rows; i++)
        {
            int remainingItems = a.Length - i - 1;
            int remainingRows = rows - starts.Count;
            sum += a[i];
            // Break after i when we've reached the target (or must, to leave one item per remaining row).
            bool reached = sum >= target - a[i] / 2;
            if ((reached && remainingItems >= remainingRows) || remainingItems == remainingRows)
            {
                starts.Add(i + 1);
                share *= skew;
                target += share;
            }
        }
        return starts;
    }

    private static (List<TileRect> Tiles, double Stretch) Place(double[] a, List<int> starts, double width, double height, double gap)
    {
        int rows = starts.Count;
        var rowHeights = new double[rows];
        double gaps = gap * (rows - 1), total = 0;
        for (int r = 0; r < rows; r++)
        {
            int from = starts[r], to = r + 1 < rows ? starts[r + 1] : a.Length;
            double sumA = 0;
            for (int i = from; i < to; i++)
                sumA += a[i];
            rowHeights[r] = (width - gap * (to - from - 1)) / sumA;
            total += rowHeights[r];
        }

        double stretch = Math.Clamp((height - gaps) / total, 1 / MaxStretch, MaxStretch);
        total = total * stretch + gaps;

        // Still too tall: shrink the whole block (narrower rows, centered).
        double scale = total > height ? height / total : 1;
        double blockWidth = width * scale;
        double x0 = (width - blockWidth) / 2;
        double y = (height - total * scale) / 2;

        var tiles = new List<TileRect>(a.Length);
        for (int r = 0; r < rows; r++)
        {
            int from = starts[r], to = r + 1 < rows ? starts[r + 1] : a.Length;
            double h = rowHeights[r] * scale;
            double x = x0;
            for (int i = from; i < to; i++)
            {
                double w = a[i] * h;
                tiles.Add(new TileRect(x, y, w, h * stretch));
                x += w + gap * scale;
            }
            y += h * stretch + gap * scale;
        }
        return (tiles, stretch);
    }
}
