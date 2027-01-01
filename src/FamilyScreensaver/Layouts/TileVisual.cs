using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FamilyScreensaver.Core.Media;

namespace FamilyScreensaver.Layouts;

/// <summary>Shared builder for a rounded photo/video tile with an optional caption overlay.</summary>
internal static class TileVisual
{
    public const double CornerRadius = 4;

    public static Grid Create(BitmapSource image, double width, double height, FrameworkElement? caption = null)
    {
        var picture = new Image { Source = image, Stretch = Stretch.UniformToFill, Width = width, Height = height };
        RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
        var host = new Grid
        {
            Width = width,
            Height = height,
            Clip = WpfHelpers.Freeze(new RectangleGeometry(new Rect(0, 0, width, height), CornerRadius, CornerRadius)),
        };
        host.Children.Add(picture);
        if (caption is not null)
            host.Children.Add(caption);
        return host;
    }

    public static Grid Create(MediaItem item, BitmapSource image, double width, double height, LayoutServices services) =>
        Create(image, width, height, services.CaptionFor(item, width, height));
}
