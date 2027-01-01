using FamilyScreensaver.Core.Settings;

namespace FamilyScreensaver.Core.Layouts;

/// <summary>Which style each monitor shows, from the styles chosen in Settings.</summary>
public static class StyleRotation
{
    /// <summary>Every style, in the order Settings lists them, rotation goes through them and D steps through them.</summary>
    public static readonly IReadOnlyList<DisplayStyle> Cycle = new[] { DisplayStyle.Wall, DisplayStyle.Mosaic, DisplayStyle.Polaroid, DisplayStyle.Moments, DisplayStyle.CascadeRandom, DisplayStyle.CascadeMoments };

    /// <summary>
    /// The style <paramref name="monitorIndex"/> starts with. With <see cref="MultiMonitorMode.Independent"/>,
    /// monitors start at different points in <paramref name="chosen"/>, so neighbouring screens differ if
    /// there's more than one.
    /// </summary>
    public static DisplayStyle First(IReadOnlyList<DisplayStyle> chosen, MultiMonitorMode mode, int monitorIndex) =>
        chosen.Count == 0 ? Cycle[0] : chosen[mode == MultiMonitorMode.Independent ? monitorIndex % chosen.Count : 0];

    /// <summary>
    /// The style after <paramref name="current"/> (D key and rotation): the next of the <paramref name="chosen"/>
    /// ones, or of all of them if only one is chosen, so D always does something.
    /// </summary>
    public static DisplayStyle Next(DisplayStyle current, IReadOnlyList<DisplayStyle> chosen)
    {
        IReadOnlyList<DisplayStyle> styles = chosen.Count > 1 ? chosen : Cycle;
        for (int i = 0; i < styles.Count; i++)
        {
            if (styles[i] == current)
                return styles[(i + 1) % styles.Count];
        }
        return styles[0];
    }
}
