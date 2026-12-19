using FamilyScreensaver.Core.Settings;

namespace FamilyScreensaver.Core.Layouts;

/// <summary>Which concrete style each monitor shows, for fixed styles and for Rotate.</summary>
public static class StyleRotation
{
    /// <summary>The order Rotate cycles through.</summary>
    public static readonly IReadOnlyList<DisplayStyle> Cycle = new[] { DisplayStyle.Wall, DisplayStyle.Mosaic, DisplayStyle.Polaroid, DisplayStyle.Moments };

    /// <summary>
    /// The style for <paramref name="monitorIndex"/> after <paramref name="step"/> rotations. With Rotate
    /// and <see cref="MultiMonitorMode.Independent"/>, monitors start at different points in the cycle so
    /// neighbouring screens differ; with <see cref="MultiMonitorMode.SameStyle"/> they match.
    /// Fixed styles ignore the step.
    /// </summary>
    public static DisplayStyle StyleFor(DisplayStyle setting, MultiMonitorMode mode, int monitorIndex, int step)
    {
        if (setting != DisplayStyle.Rotate)
            return setting;

        int offset = mode == MultiMonitorMode.Independent ? monitorIndex : 0;
        int index = ((offset + step) % Cycle.Count + Cycle.Count) % Cycle.Count;
        return Cycle[index];
    }

    /// <summary>The style after <paramref name="current"/> in <see cref="Cycle"/> (D key and Rotate); anything else → Wall.</summary>
    public static DisplayStyle Next(DisplayStyle current)
    {
        for (int i = 0; i < Cycle.Count; i++)
        {
            if (Cycle[i] == current)
                return Cycle[(i + 1) % Cycle.Count];
        }
        return Cycle[0];
    }
}
