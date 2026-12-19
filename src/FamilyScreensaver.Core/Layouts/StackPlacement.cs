namespace FamilyScreensaver.Core.Layouts;

/// <summary>Where a photo lands on the stacks: its center, and its tilt in degrees.</summary>
public readonly record struct StackDrop(double CenterX, double CenterY, double Angle);

/// <summary>
/// Chooses where the next photo lands on the photo stacks: somewhere that keeps it on screen, preferring
/// spots away from the most recent drops so the stacks spread out. UI-free so it can be tested.
/// </summary>
public static class StackPlacement
{
    public const double MaxAngle = 8;

    /// <summary>A photo's height is the height of one row (the Rows setting) times this.</summary>
    public const double RowHeightFactor = 1.1;

    private const int Candidates = 12;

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
    public static StackDrop Choose(double width, double height, double photoWidth, double photoHeight,
        IReadOnlyList<(double X, double Y)> recentCenters, Random random)
    {
        // A tilted photo needs a little more room than its size; keep it fully on screen.
        double marginX = Math.Min(width / 2, photoWidth / 2 * 1.1);
        double marginY = Math.Min(height / 2, photoHeight / 2 * 1.1);

        StackDrop best = default;
        double bestScore = double.MinValue;
        for (int i = 0; i < Candidates; i++)
        {
            double x = marginX + random.NextDouble() * Math.Max(0, width - 2 * marginX);
            double y = marginY + random.NextDouble() * Math.Max(0, height - 2 * marginY);

            // Score: distance to the nearest recent drop, weighting newer drops more.
            double score = double.MaxValue;
            for (int r = 0; r < recentCenters.Count; r++)
            {
                double weight = 1 + (double)r / Math.Max(1, recentCenters.Count); // newest weighs up to 2×
                double dx = x - recentCenters[r].X, dy = y - recentCenters[r].Y;
                score = Math.Min(score, Math.Sqrt(dx * dx + dy * dy) / weight);
            }

            if (score > bestScore)
            {
                bestScore = score;
                best = new StackDrop(x, y, (random.NextDouble() * 2 - 1) * MaxAngle);
            }
        }
        return best;
    }

    /// <summary>How many photos may pile up before the oldest is removed: about 1.6 screens' worth.</summary>
    public static int MaxPile(double width, double height, double photoWidth, double photoHeight)
    {
        double screens = width * height / Math.Max(1, photoWidth * photoHeight);
        return Math.Clamp((int)Math.Round(screens * 1.6), 4, 40);
    }

    /// <summary>Seconds between drops for scroll speed 1–10 (faster setting → more frequent).</summary>
    public static double DropIntervalSeconds(int scrollSpeed) => Math.Max(2, 8 - Math.Clamp(scrollSpeed, 1, 10));
}
