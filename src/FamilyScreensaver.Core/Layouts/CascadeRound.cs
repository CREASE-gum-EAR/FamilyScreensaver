namespace FamilyScreensaver.Core.Layouts;

/// <summary>A text card that shares a tile with its photo.</summary>
public enum CascadeCard
{
    None,
    Clock,

    /// <summary>Where and when the round's photos were taken.</summary>
    Place,
}

/// <summary>A space on screen in a <see cref="CascadeRound"/>. Level 0 is the whole screen; each split adds one.</summary>
public sealed record CascadeTile(TileRect Rect, int Level, CascadeCard Card = CascadeCard.None)
{
    public bool IsPortrait => Rect.Height > Rect.Width;
}

/// <summary>A tile and the two or three that take its place.</summary>
public sealed record CascadeSplit(CascadeTile Parent, IReadOnlyList<CascadeTile> Children);

/// <summary>
/// One round of the "Splitting Cascade" styles. Tiles split in two across their longer side, so landscape and
/// portrait alternate, the largest first, in random order. The screen starts already split twice: a portrait
/// and two landscapes (on an upright screen, a landscape and two portraits). Text cards sit beside the photo
/// in a landscape tile. The clock comes in at the last landscape level that's big enough, and its tile doesn't
/// split again. The place card is there from the start: its tile splits into a portrait and two landscapes,
/// one of them with the card, for as long as they're big enough.
/// </summary>
public sealed class CascadeRound
{
    /// <summary>Tiles at the start of a round.</summary>
    public const int StartTiles = 3;

    /// <summary>The shortest wait between splits.</summary>
    public const double ShortestSeconds = 0.25;

    /// <summary>A card's tile is at least this much of the screen's shorter side tall, so it can be read.</summary>
    private const double MinCardHeight = 0.15;

    private readonly double _gap;
    private readonly int _levels;
    private readonly int _clockLevel;
    private readonly int _placeLevel;
    private readonly Random _random;
    private readonly List<CascadeTile> _tiles = new();

    /// <param name="maxTiles">Stop at this many tiles (an outing with few photos), even if more splits are allowed.</param>
    public CascadeRound(double width, double height, double gap, int levels, int maxTiles, bool clock, bool place, Random random)
    {
        _gap = gap;
        _levels = levels;
        _random = random;
        var screen = new TileRect(0, 0, width, height);
        _tiles.Add(new CascadeTile(screen, 0));

        int all = 1 << levels, most = Math.Clamp(maxTiles, 1, all);
        _clockLevel = clock ? CardLevel(screen, gap, levels, place ? most - 1 : most) : 0;
        _placeLevel = place ? Math.Max(CardLevel(screen, gap, levels, all), width >= height ? 2 : 1) : 0; // at least where it starts
        foreach (int level in new[] { _clockLevel, _placeLevel })
        {
            if (level > 0)
                all -= (1 << (levels - level)) - 1; // what that tile would have split into
        }
        TotalTiles = Math.Min(most, all);

        while (_tiles.Count < StartTiles && Split() is not null)
        {
        }
        if (place && _tiles.FindIndex(t => !t.IsPortrait && t.Card == CascadeCard.None) is var i and >= 0)
            _tiles[i] = _tiles[i] with { Card = CascadeCard.Place };
    }

    /// <summary>How many tiles there are once the round is complete.</summary>
    public int TotalTiles { get; }

    public int SplitsLeft => TotalTiles - _tiles.Count;

    public IReadOnlyList<CascadeTile> Tiles => _tiles;

    /// <summary>Splits the next tile. Null when the round is complete.</summary>
    public CascadeSplit? Split()
    {
        if (SplitsLeft <= 0)
            return null;
        List<CascadeTile> open = _tiles.Where(CanSplit).ToList();
        if (open.Count == 0)
            return null;
        int level = open.Min(t => t.Level);
        open.RemoveAll(t => t.Level > level);
        CascadeTile parent = open[_random.Next(open.Count)];

        List<CascadeTile> children = Halve(parent);
        if (parent.Card == CascadeCard.Place)
        {
            // Portraits have no room for the card, so one of them splits at once.
            int split = _random.Next(2);
            List<CascadeTile> landscapes = Halve(children[split]);
            int card = _random.Next(2);
            landscapes[card] = landscapes[card] with { Card = CascadeCard.Place };
            children.RemoveAt(split);
            children.AddRange(landscapes);
        }
        else if (parent.Level + 1 == _clockLevel && _tiles.All(t => t.Card != CascadeCard.Clock))
        {
            int clock = _random.Next(2);
            children[clock] = children[clock] with { Card = CascadeCard.Clock };
        }
        _tiles.Remove(parent);
        _tiles.AddRange(children);
        return new CascadeSplit(parent, children);
    }

    private bool CanSplit(CascadeTile tile) => tile.Card switch
    {
        CascadeCard.Clock => false,
        CascadeCard.Place => tile.Level + 2 <= _placeLevel && SplitsLeft >= 2,
        _ => tile.Level < _levels,
    };

    private List<CascadeTile> Halve(CascadeTile tile)
    {
        (TileRect a, TileRect b) = Halves(tile.Rect, _gap);
        return new List<CascadeTile> { new(a, tile.Level + 1), new(b, tile.Level + 1) };
    }

    /// <summary>
    /// Seconds to wait before splitting a tile of <paramref name="level"/>. The first tiles to split (level 1)
    /// wait <paramref name="firstSeconds"/>; at each level after that the wait is
    /// <paramref name="speedUpPercent"/> shorter, down to <see cref="ShortestSeconds"/>.
    /// </summary>
    public static double SecondsBefore(int level, double firstSeconds, int speedUpPercent) =>
        Math.Max(ShortestSeconds, firstSeconds * Math.Pow(1 - Math.Clamp(speedUpPercent, 0, 99) / 100.0, Math.Max(0, level - 1)));

    private static (TileRect, TileRect) Halves(TileRect r, double gap)
    {
        if (r.Width >= r.Height)
        {
            double w = Math.Max(1, (r.Width - gap) / 2);
            return (new TileRect(r.X, r.Y, w, r.Height), new TileRect(r.X + w + gap, r.Y, w, r.Height));
        }
        double h = Math.Max(1, (r.Height - gap) / 2);
        return (new TileRect(r.X, r.Y, r.Width, h), new TileRect(r.X, r.Y + h + gap, r.Width, h));
    }

    /// <summary>The last level the round reaches with landscape tiles that aren't tiny; 0 if that would make the card huge.</summary>
    private static int CardLevel(TileRect rect, double gap, int levels, int tiles)
    {
        int found = 0;
        double shortest = Math.Min(rect.Width, rect.Height) * MinCardHeight;
        for (int level = 1; level <= levels && tiles > 1 << (level - 1); level++)
        {
            rect = Halves(rect, gap).Item1;
            if (level >= 2 && rect.Width >= rect.Height && rect.Height >= shortest)
                found = level;
        }
        return found;
    }
}
