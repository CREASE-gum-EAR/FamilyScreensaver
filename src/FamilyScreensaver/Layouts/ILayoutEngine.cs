using System.Windows;
using System.Windows.Controls;
using FamilyScreensaver.Core.Geo;
using FamilyScreensaver.Core.Media;
using FamilyScreensaver.Core.Settings;
using FamilyScreensaver.Media;

namespace FamilyScreensaver.Layouts;

/// <summary>Shared services every layout on every monitor uses.</summary>
internal sealed record LayoutServices(MediaPicker Picker, ImageLoader Loader, VideoTileController Videos, PlaceNames Places, AppSettings Settings)
{
    /// <summary>The caption to lay over a tile of this size, or null (see <see cref="Captions.Overlay"/>).</summary>
    public FrameworkElement? CaptionFor(MediaItem item, double width, double height) =>
        Captions.Overlay(item, Settings.ShowCaptions ? Places.Find(item) : null, width, height, Settings.ShowCaptions,
            Captions.FontFor(Settings.CaptionFont), CaptionScale);

    /// <summary>The caption size setting as a multiplier (1 = normal).</summary>
    public double CaptionScale => Settings.CaptionSizePercent / 100.0;
}

/// <summary>A tile the user can select in interactive mode.</summary>
internal sealed record SelectableTile(MediaItem Item, FrameworkElement Element);

/// <summary>
/// A display style. One instance per monitor. All methods are called on the UI thread.
/// </summary>
internal interface ILayoutEngine : IDisposable
{
    /// <summary>Builds the layout on <paramref name="canvas"/>, which is <paramref name="size"/> (DIPs).</summary>
    void Initialize(Canvas canvas, Size size, LayoutServices services);

    void Start();

    /// <summary>Freezes all motion (interactive mode).</summary>
    void Pause();

    void Resume();

    /// <summary>Removes everything from the canvas and gives all items back to the picker.</summary>
    void Stop();

    /// <summary>Tiles currently on screen showing an item, for selection in interactive mode.</summary>
    IReadOnlyList<SelectableTile> GetSelectableTiles();

    /// <summary>Takes <paramref name="item"/> off the screen (it was just hidden), fading it out.</summary>
    void RemoveItem(MediaItem item);

    /// <summary>
    /// Rewind (negative) or fast-forward (positive) by about <paramref name="screens"/> screen widths.
    /// Returns false if this style can't.
    /// </summary>
    bool Scrub(double screens);

    /// <summary>True once at least one item is on screen.</summary>
    bool HasContent { get; }
}
