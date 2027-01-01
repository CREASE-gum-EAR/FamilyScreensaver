namespace FamilyScreensaver.Core.Layouts;

/// <summary>
/// Geometry for the scrolling collage wall: horizontal lanes (rows) of equal height whose tiles keep
/// their photo's aspect ratio, scrolling right-to-left. Content coordinates grow to the right; the
/// view shows [Offset, Offset + ViewportWidth). UI-free so it can be tested.
/// </summary>
public sealed class CollageWallModel
{
    public const double MinAspect = 0.5, MaxAspect = 2.4;

    private readonly double[] _tails;
    private double _nextCard;

    /// <param name="rows">Number of lanes (the Rows setting), whatever the screen's resolution.</param>
    public CollageWallModel(double viewportWidth, double viewportHeight, double gap, int rows, Random? random = null)
    {
        ViewportWidth = Math.Max(1, viewportWidth);
        ViewportHeight = Math.Max(1, viewportHeight);
        Gap = gap;
        LaneCount = Math.Max(1, rows);
        LaneHeight = Math.Max(1, (ViewportHeight - gap * (LaneCount + 1)) / LaneCount);

        // Stagger where each lane starts so tile edges don't line up into columns.
        random ??= new Random();
        _tails = new double[LaneCount];
        for (int i = 0; i < LaneCount; i++)
            _tails[i] = -random.NextDouble() * LaneHeight * 0.8;
        _nextCard = ViewportWidth * 0.5;
    }

    public double ViewportWidth { get; }
    public double ViewportHeight { get; }
    public double Gap { get; }
    public int LaneCount { get; }
    public double LaneHeight { get; }

    /// <summary>How far the content has scrolled left.</summary>
    public double Offset { get; private set; }

    public double LaneTop(int lane) => Gap + lane * (LaneHeight + Gap);

    /// <summary>Right edge of the last tile in a lane (content coordinates).</summary>
    public double Tail(int lane) => _tails[lane];

    /// <summary>
    /// The furthest right the view can scroll and still be covered in every lane (fast-forward stops
    /// here until more tiles arrive).
    /// </summary>
    public double MaxCoveredOffset => _tails.Min() - ViewportWidth;

    /// <summary>True once every lane reaches past the right edge of the screen.</summary>
    public bool IsFilled => _tails.All(t => t >= Offset + ViewportWidth);

    /// <summary>
    /// The lane that most needs another tile (shortest), or -1 if every lane already extends at least
    /// <paramref name="lookAhead"/> past the right edge of the screen.
    /// </summary>
    public int LaneNeedingTile(double lookAhead)
    {
        int best = -1;
        double limit = Offset + ViewportWidth + lookAhead;
        for (int i = 0; i < _tails.Length; i++)
        {
            if (_tails[i] < limit && (best < 0 || _tails[i] < _tails[best]))
                best = i;
        }
        return best;
    }

    /// <summary>Width of a tile in a lane for a photo with the given aspect ratio (clamped).</summary>
    public double TileWidth(double aspectRatio) =>
        LaneHeight * Math.Clamp(double.IsFinite(aspectRatio) && aspectRatio > 0 ? aspectRatio : 1.5, MinAspect, MaxAspect);

    /// <summary>Appends a tile to a lane; returns its left edge (content coordinates).</summary>
    public double Place(int lane, double width)
    {
        double x = _tails[lane] + Gap;
        _tails[lane] = x + width;
        return x;
    }

    /// <summary>True if the clock card, rather than a photo, should go next in this lane.</summary>
    public bool CardDue(int lane) => _tails[lane] >= _nextCard;

    /// <summary>
    /// <see cref="Place"/> for the clock card. The next one is due a screen further on, so it only starts to
    /// scroll in once this one has scrolled off: there are never two.
    /// </summary>
    public double PlaceCard(int lane, double width)
    {
        double x = Place(lane, width);
        _nextCard = x + width + ViewportWidth;
        return x;
    }

    public void Advance(double distance) => Offset += distance;

    /// <summary>True once a tile has scrolled fully off the left edge.</summary>
    public bool IsOffscreen(double x, double width) => x + width < Offset;

    /// <summary>True if any part of the tile is on screen.</summary>
    public bool IsVisible(double x, double width) => x + width > Offset && x < Offset + ViewportWidth;

    /// <summary>
    /// Shifts the coordinate system left by <paramref name="amount"/> so numbers stay small during very
    /// long runs. The caller must move every tile left by the same amount.
    /// </summary>
    public void Rebase(double amount)
    {
        Offset -= amount;
        _nextCard -= amount;
        for (int i = 0; i < _tails.Length; i++)
            _tails[i] -= amount;
    }

    /// <summary>Scroll speed setting 1–10 → device-independent pixels per second.</summary>
    public static double PixelsPerSecond(int scrollSpeed) => 10 + (Math.Clamp(scrollSpeed, 1, 10) - 1) * 15;
}
