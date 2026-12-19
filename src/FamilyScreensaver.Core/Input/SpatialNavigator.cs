using FamilyScreensaver.Core.Layouts;

namespace FamilyScreensaver.Core.Input;

public enum NavDirection
{
    Left,
    Right,
    Up,
    Down,
}

/// <summary>
/// Arrow-key navigation between tiles laid out freely (grids, staggered rows, scattered prints): picks
/// the tile that is most directly in the pressed direction from the current one.
/// </summary>
public static class SpatialNavigator
{
    /// <summary>Sideways offset counts this much more than distance in the pressed direction.</summary>
    private const double SidewaysWeight = 2.0;

    /// <summary>
    /// Index of the best tile in <paramref name="direction"/> from <paramref name="rects"/>[<paramref name="current"/>],
    /// or -1 if there's none that way.
    /// </summary>
    public static int Next(IReadOnlyList<CellRect> rects, int current, NavDirection direction)
    {
        if (current < 0 || current >= rects.Count)
            return -1;

        CellRect from = rects[current];
        (double fx, double fy) = Center(from);
        int best = -1;
        double bestScore = double.MaxValue;

        for (int i = 0; i < rects.Count; i++)
        {
            if (i == current)
                continue;
            CellRect to = rects[i];
            (double tx, double ty) = Center(to);

            // The candidate's center must lie beyond the current tile's center in that direction.
            (double ahead, double sideways) = direction switch
            {
                NavDirection.Left => (fx - tx, Math.Abs(ty - fy)),
                NavDirection.Right => (tx - fx, Math.Abs(ty - fy)),
                NavDirection.Up => (fy - ty, Math.Abs(tx - fx)),
                _ => (ty - fy, Math.Abs(tx - fx)),
            };
            if (ahead <= 1)
                continue;

            double score = ahead + sideways * SidewaysWeight;
            if (score < bestScore)
            {
                bestScore = score;
                best = i;
            }
        }
        return best;
    }

    /// <summary>Index of the tile whose center is nearest the point, or -1 if there are none.</summary>
    public static int Nearest(IReadOnlyList<CellRect> rects, double x, double y)
    {
        int best = -1;
        double bestDistance = double.MaxValue;
        for (int i = 0; i < rects.Count; i++)
        {
            (double cx, double cy) = Center(rects[i]);
            double d = (cx - x) * (cx - x) + (cy - y) * (cy - y);
            if (d < bestDistance)
            {
                bestDistance = d;
                best = i;
            }
        }
        return best;
    }

    /// <summary>
    /// Entering a screen from one side: the tile nearest that edge, preferring ones level with
    /// <paramref name="along"/> (y for left/right, x for up/down).
    /// </summary>
    public static int EnterFrom(IReadOnlyList<CellRect> rects, NavDirection direction, double screenWidth, double screenHeight, double along)
    {
        (double x, double y) = direction switch
        {
            NavDirection.Right => (0.0, along),           // moving right: enter at the left edge
            NavDirection.Left => (screenWidth, along),
            NavDirection.Down => (along, 0.0),
            _ => (along, screenHeight),
        };
        return Nearest(rects, x, y);
    }

    private static (double X, double Y) Center(CellRect r) => (r.X + r.Width / 2, r.Y + r.Height / 2);
}
