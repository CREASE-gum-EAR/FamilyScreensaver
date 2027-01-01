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

    /// <summary>
    /// A tile split between a portrait text card (made by <paramref name="card"/> for its width and height), on
    /// either side, and <paramref name="photo"/>.
    /// </summary>
    /// <param name="maxShare">The most of the tile's width that the card may take.</param>
    public static Grid CreateWithCard(Func<double, double, FrameworkElement> card, bool cardFirst, double maxShare,
        double width, double height, double gap, Func<double, Grid> createPhoto, out Grid photo)
    {
        double cardWidth = Math.Min(height * TextCards.ClockAspect, width * maxShare);
        photo = createPhoto(Math.Max(1, width - cardWidth - gap));
        FrameworkElement text = card(cardWidth, height);
        text.HorizontalAlignment = cardFirst ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        photo.HorizontalAlignment = cardFirst ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        return new Grid { Width = width, Height = height, Background = Brushes.Black, Children = { text, photo } };
    }
}
