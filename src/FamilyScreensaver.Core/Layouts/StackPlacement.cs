namespace FamilyScreensaver.Core.Layouts;

/// <summary>Where a photo lands on the stacks: its center, and its tilt in degrees.</summary>
public readonly record struct StackDrop(double CenterX, double CenterY, double Angle);

/// <summary>A photo lying on the stacks.</summary>
public readonly record struct StackPhoto(double CenterX, double CenterY, double Width, double Height, double Angle)
{
    /// <summary>True if the (tilted) photo covers this point.</summary>
    public bool Covers(double x, double y)
    {
        (double sin, double cos) = Math.SinCos(Angle * Math.PI / 180);
        double dx = x - CenterX, dy = y - CenterY;
        return Math.Abs(dx * cos + dy * sin) <= Width / 2 && Math.Abs(dy * cos - dx * sin) <= Height / 2;
    }
}

/// <summary>
/// Chooses where the next photo lands on the photo stacks, and which one goes: photos stay on screen, cover
/// as much bare background as they can, and otherwise keep away from the most recent drops so the stacks
/// spread out. UI-free so it can be tested.
/// </summary>
public static class StackPlacement
{
    public const double MaxAngle = 8;

    /// <summary>A photo's height is the height of one row (the Rows setting) times this.</summary>
    public const double RowHeightFactor = 1.1;

    private const int Candidates = 60;

    /// <summary>Photos right at the edge of the screen tilt less, so no background (or cut-off caption) shows there.</summary>
    private const double EdgeTilt = 0.1;

    /// <summary>Background is measured at points this many to the screen's height.</summary>
    private const int PointsDown = 36;

    /// <summary>Height of a photo on screen for the Rows setting: about one row's worth.</summary>
    public static double PhotoHeight(double screenHeight, int rows) =>
        screenHeight / Math.Max(1, rows) * RowHeightFactor;

    /// <summary>
    /// On-screen size of a photo with this aspect ratio: <paramref name="photoHeight"/> tall, unless that
    /// would make it wider than 60% of the screen (a panorama), when it's narrowed to fit.
    /// </summary>
    public static (double Width, double Height) PhotoSize(double aspect, double photoHeight, double screenWidth)
    {
        aspect = Math.Clamp(double.IsFinite(aspect) && aspect > 0 ? aspect : 1.5, 0.4, 3.0);
        double width = photoHeight * aspect;
        double maxWidth = screenWidth * 0.6;
        return width <= maxWidth ? (width, photoHeight) : (maxWidth, maxWidth / aspect);
    }

    /// <param name="width">Screen width.</param>
    /// <param name="height">Screen height.</param>
    /// <param name="photoWidth">Photo width on screen.</param>
    /// <param name="photoHeight">Photo height on screen.</param>
    /// <param name="recentCenters">Centers of recent drops, newest last.</param>
    /// <param name="pile">Photos already down; the new one goes where it covers the most background between them.</param>
    public static StackDrop Choose(double width, double height, double photoWidth, double photoHeight,
        IReadOnlyList<(double X, double Y)> recentCenters, Random random, IReadOnlyList<StackPhoto>? pile = null)
    {
        double marginX = Math.Min(width / 2, photoWidth / 2);
        double marginY = Math.Min(height / 2, photoHeight / 2);
        List<(double X, double Y)> bare = pile is null ? new() : BarePoints(width, height, pile);
        double step = height / PointsDown;
        double photoPoints = Math.Max(1, photoWidth * photoHeight / (step * step));
        double diagonal = Math.Sqrt(width * width + height * height);

        StackDrop best = default;
        double bestScore = double.MinValue;
        for (int i = 0; i < Candidates; i++)
        {
            (double x, bool edgeX) = Spot(width, marginX);
            (double y, bool edgeY) = Spot(height, marginY);
            double angle = (random.NextDouble() * 2 - 1) * MaxAngle * (edgeX || edgeY ? EdgeTilt : 1);

            // Distance to the nearest recent drop, weighting newer drops more.
            double score = recentCenters.Count == 0 ? 0 : double.MaxValue;
            for (int r = 0; r < recentCenters.Count; r++)
            {
                double weight = 1 + (double)r / Math.Max(1, recentCenters.Count); // newest weighs up to 2×
                double dx = x - recentCenters[r].X, dy = y - recentCenters[r].Y;
                score = Math.Min(score, Math.Sqrt(dx * dx + dy * dy) / weight);
            }

            // Covering background matters most: the share of the photo that lands on some.
            if (bare.Count > 0)
            {
                var photo = new StackPhoto(x, y, photoWidth, photoHeight, angle);
                int covered = 0;
                foreach ((double px, double py) in bare)
                    covered += photo.Covers(px, py) ? 1 : 0;
                score = score / diagonal + covered / photoPoints * 4;
            }

            if (score > bestScore)
            {
                bestScore = score;
                best = new StackDrop(x, y, angle);
            }
        }
        return best;

        // A spot along one side of the screen; about a quarter of them are right at an edge.
        (double Position, bool AtEdge) Spot(double length, double margin)
        {
            double room = Math.Max(0, length - 2 * margin);
            double at = random.NextDouble() * 1.3 - 0.15;
            return (margin + Math.Clamp(at, 0, 1) * room, at is < 0 or > 1);
        }
    }

    /// <summary>Share of the screen (0–1) where the background shows.</summary>
    public static double BareShare(double width, double height, IReadOnlyList<StackPhoto> pile) =>
        (double)BarePoints(width, height, pile).Count / BarePoints(width, height, Array.Empty<StackPhoto>()).Count;

    /// <summary>
    /// Which photo to take off a full pile (<paramref name="pile"/> is oldest first): of the older half, the one
    /// that uncovers the least background; the oldest of those if several are equal.
    /// </summary>
    public static int ChooseRemoval(double width, double height, IReadOnlyList<StackPhoto> pile)
    {
        int older = Math.Max(1, pile.Count / 2);
        var uncovers = new int[older];
        foreach ((double x, double y) in BarePoints(width, height, Array.Empty<StackPhoto>()))
        {
            int only = -1, count = 0;
            for (int i = 0; i < pile.Count && count < 2; i++)
            {
                if (!pile[i].Covers(x, y))
                    continue;
                only = i;
                count++;
            }
            if (count == 1 && only < older)
                uncovers[only]++;
        }
        return Array.IndexOf(uncovers, uncovers.Min());
    }

    private static List<(double X, double Y)> BarePoints(double width, double height, IReadOnlyList<StackPhoto> pile)
    {
        var bare = new List<(double, double)>();
        double step = Math.Max(1, height / PointsDown);
        for (double y = step / 2; y < height; y += step)
        {
            for (double x = step / 2; x < width; x += step)
            {
                bool covered = false;
                for (int i = 0; i < pile.Count && !covered; i++)
                    covered = pile[i].Covers(x, y);
                if (!covered)
                    bare.Add((x, y));
            }
        }
        return bare;
    }

    /// <summary>How many photos may pile up before one is removed: about 2.5 screens' worth.</summary>
    public static int MaxPile(double width, double height, double photoWidth, double photoHeight)
    {
        double screens = width * height / Math.Max(1, photoWidth * photoHeight);
        return Math.Clamp((int)Math.Round(screens * 2.5), 4, 60);
    }

    /// <summary>Seconds between drops for scroll speed 1–10 (faster setting → more frequent).</summary>
    public static double DropIntervalSeconds(int scrollSpeed) => Math.Max(2, 8 - Math.Clamp(scrollSpeed, 1, 10));
}
