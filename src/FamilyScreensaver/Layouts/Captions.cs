using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FamilyScreensaver.Core.Media;

namespace FamilyScreensaver.Layouts;

/// <summary>
/// Date and place captions ("June 14, 2014" / "Asheville, NC") laid over the bottom of a tile. Text size
/// follows the tile's size; tiles too small to read get no caption.
/// </summary>
internal static class Captions
{
    public const double MinTileWidth = 150;
    public const double MinTileHeight = 110;

    private static readonly Brush Scrim = Frozen(new LinearGradientBrush(
        new GradientStopCollection
        {
            new GradientStop(Color.FromArgb(0, 0, 0, 0), 0),
            new GradientStop(Color.FromArgb(150, 0, 0, 0), 0.55),
            new GradientStop(Color.FromArgb(190, 0, 0, 0), 1),
        },
        new Point(0, 0), new Point(0, 1)));

    private static readonly Brush DateInk = Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF)));
    private static readonly Brush PlaceInk = Frozen(new SolidColorBrush(Color.FromArgb(0xE0, 0xFF, 0xFF, 0xFF)));

    /// <summary>The caption font when none is chosen in settings.</summary>
    public static readonly FontFamily DefaultFont = new("Arial");

    /// <summary>"June 14, 2014", only when the date came from the photo itself (file dates can be copy dates).</summary>
    public static string? DateText(MediaItem item) =>
        item.TakenFromMetadata ? item.Taken.ToString("MMMM d, yyyy", CultureInfo.CurrentCulture) : null;

    /// <summary>
    /// A caption to add on top of a tile's image (it sits above a playing video too), or null when
    /// captions are off, the tile is too small, or there's nothing to say.
    /// </summary>
    public static FrameworkElement? Overlay(MediaItem item, string? place, double tileWidth, double tileHeight, bool enabled,
        FontFamily? font = null, double sizeScale = 1)
    {
        if (!enabled || tileWidth < MinTileWidth || tileHeight < MinTileHeight)
            return null;
        string? date = DateText(item);
        if (date is null && place is null)
            return null;

        font ??= DefaultFont;
        double size = Math.Clamp(tileHeight * 0.046, 11, 26) * sizeScale;
        var lines = new StackPanel();
        if (date is not null)
            lines.Children.Add(Line(date, size, FontWeights.SemiBold, DateInk, font));
        if (place is not null)
            lines.Children.Add(Line(place, size * 0.85, FontWeights.Normal, PlaceInk, font));

        var caption = new Border
        {
            Background = Scrim,
            VerticalAlignment = VerticalAlignment.Bottom,
            Padding = new Thickness(size * 0.7, size * 1.6, size * 0.7, size * 0.55),
            Child = lines,
            IsHitTestVisible = false,
        };
        Panel.SetZIndex(caption, 1); // above the image and any video player added later
        return caption;
    }

    private static TextBlock Line(string text, double size, FontWeight weight, Brush ink, FontFamily? font)
    {
        var line = new TextBlock
        {
            Text = text,
            FontSize = size,
            FontWeight = weight,
            Foreground = ink,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        if (font is not null)
            line.FontFamily = font;
        return line;
    }

    private static readonly Dictionary<string, FontFamily> Fonts = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The font named in settings, or null for the style's own font. UI thread only.</summary>
    public static FontFamily? FontFor(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;
        if (!Fonts.TryGetValue(name, out FontFamily? font))
            Fonts[name] = font = new FontFamily(name); // a font that isn't installed falls back to the default
        return font;
    }

    private static T Frozen<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }
}
