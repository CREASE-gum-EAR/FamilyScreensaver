using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using FamilyScreensaver.Core.Layouts;
using FamilyScreensaver.Core.Media;
using FamilyScreensaver.Media;

namespace FamilyScreensaver.Layouts;

/// <summary>
/// Photo stacks: photos at their own shape, captioned like the other styles, drop one at a time onto a
/// dark backdrop, tilted slightly and casting a shadow. Their size follows the Rows setting (one row's
/// height). When the pile gets too big, the oldest slides off.
/// </summary>
internal sealed class PhotoStackLayout : ILayoutEngine
{
    private const double CornerRadius = 4;
    private static readonly Duration DropDuration = new(TimeSpan.FromMilliseconds(750));
    private static readonly Duration RemoveDuration = new(TimeSpan.FromMilliseconds(1100));

    private readonly Random _random = new();
    private readonly List<Photo> _pile = new();
    private readonly List<(double X, double Y)> _recentCenters = new();
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background);
    private Canvas? _canvas;
    private LayoutServices? _services;
    private DecodeAheadQueue? _queue;
    private Size _size;
    private double _photoHeight;
    private int _maxPile;
    private int _zIndex;
    private bool _paused;

    public bool HasContent => _pile.Count > 0;

    public void Initialize(Canvas canvas, Size size, LayoutServices services)
    {
        _canvas = canvas;
        _services = services;
        _size = size;
        _photoHeight = StackPlacement.PhotoHeight(size.Height, services.Settings.Rows);

        canvas.Background = Backdrop;

        (double typicalWidth, double typicalHeight) = StackPlacement.PhotoSize(1.5, _photoHeight, size.Width);
        _maxPile = StackPlacement.MaxPile(size.Width, size.Height, typicalWidth, typicalHeight);

        // Photos vary in width, so decode by height: a 1-pixel width target makes the height decide.
        DpiScale dpi = VisualTreeHelper.GetDpi(canvas);
        int pixelHeight = (int)Math.Ceiling(_photoHeight * dpi.DpiScaleY);
        _queue = new DecodeAheadQueue(services.Picker, services.Loader, pixelWidth: 1, pixelHeight, capacity: 4);

        _timer.Interval = TimeSpan.FromSeconds(StackPlacement.DropIntervalSeconds(services.Settings.ScrollSpeed));
        _timer.Tick += (_, _) => TryDrop();
    }

    public void Start()
    {
        if (_queue is null)
            return;
        _queue.Start();
        _timer.Start();
        // Get the first photo down quickly instead of waiting a whole interval.
        DispatcherTimer first = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(300) };
        first.Tick += (_, _) =>
        {
            if (TryDrop() || _queue is null)
                first.Stop();
        };
        first.Start();
    }

    public void Pause() => _paused = true;

    public void Resume() => _paused = false;

    public void Stop()
    {
        _timer.Stop();
        _queue?.Dispose();
        _queue = null;
        foreach (Photo photo in _pile)
        {
            _services?.Videos.Release(photo.Video);
            _services?.Picker.Release(photo.Media.Item);
            _canvas?.Children.Remove(photo.Element);
        }
        _pile.Clear();
        if (_canvas is not null)
            _canvas.Background = null;
    }

    public IReadOnlyList<SelectableTile> GetSelectableTiles() =>
        _pile.Select(p => new SelectableTile(p.Media.Item, p.Element)).ToList();

    public void Dispose() => Stop();

    /// <returns>True if a photo was dropped.</returns>
    private bool TryDrop()
    {
        // While paused, only an empty screen gets a photo (e.g. right after "On this day" was switched on).
        if ((_paused && _pile.Count > 0) || _canvas is null || _queue is null || !_queue.TryTake(out LoadedMedia? media) || media is null)
            return false;

        double aspect = media.Image.PixelHeight > 0 ? (double)media.Image.PixelWidth / media.Image.PixelHeight : 1.5;
        (double width, double height) = StackPlacement.PhotoSize(aspect, _photoHeight, _size.Width);

        StackDrop drop = StackPlacement.Choose(_size.Width, _size.Height, width, height, _recentCenters, _random);
        _recentCenters.Add((drop.CenterX, drop.CenterY));
        if (_recentCenters.Count > 6)
            _recentCenters.RemoveAt(0);

        FrameworkElement element = BuildPhoto(media, width, height, out Grid photoHost);
        Canvas.SetLeft(element, drop.CenterX - width / 2);
        Canvas.SetTop(element, drop.CenterY - height / 2);
        Panel.SetZIndex(element, ++_zIndex);
        _canvas.Children.Add(element);

        var rotate = new RotateTransform(drop.Angle + (_random.NextDouble() * 16 - 8));
        var scale = new ScaleTransform(1.35, 1.35);
        var translate = new TranslateTransform(0, -_size.Height * 0.08);
        element.RenderTransformOrigin = new Point(0.5, 0.5);
        element.RenderTransform = new TransformGroup { Children = { scale, rotate, translate } };
        element.Opacity = 0;

        // Drop: shrink onto the stack, settle the tilt, fade in.
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, new Duration(TimeSpan.FromMilliseconds(300))));
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, DropDuration) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, DropDuration) { EasingFunction = ease });
        rotate.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(drop.Angle, DropDuration) { EasingFunction = ease });
        translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, DropDuration) { EasingFunction = ease });

        VideoTile? video = media.Item.Kind == MediaKind.Video ? _services!.Videos.Show(media.Item, photoHost) : null;
        _pile.Add(new Photo(media, element, video));
        while (_pile.Count > _maxPile)
            RemoveAt(0);
        return true;
    }

    public bool Scrub(double screens) => false;

    public void RemoveItem(MediaItem item)
    {
        int index = _pile.FindIndex(p => string.Equals(p.Media.Item.Path, item.Path, StringComparison.OrdinalIgnoreCase));
        if (index >= 0)
            RemoveAt(index);
    }

    private void RemoveAt(int index)
    {
        Photo oldest = _pile[index];
        _pile.RemoveAt(index);
        _services?.Videos.Release(oldest.Video);
        _services?.Picker.Release(oldest.Media.Item);

        // Slide off downward while fading.
        var group = (TransformGroup)oldest.Element.RenderTransform;
        var translate = (TranslateTransform)group.Children[2];
        var ease = new QuadraticEase { EasingMode = EasingMode.EaseIn };
        translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(_size.Height * 0.12, RemoveDuration) { EasingFunction = ease });
        var fade = new DoubleAnimation(0, RemoveDuration) { EasingFunction = ease };
        fade.Completed += (_, _) => _canvas?.Children.Remove(oldest.Element);
        oldest.Element.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    /// <summary>The photo with its caption on it (like the other styles), and a shadow under it.</summary>
    private FrameworkElement BuildPhoto(LoadedMedia media, double width, double height, out Grid photoHost)
    {
        var picture = new Image { Source = media.Image, Stretch = Stretch.UniformToFill, Width = width, Height = height };
        RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
        photoHost = new Grid
        {
            Width = width,
            Height = height,
            Clip = Frozen(new RectangleGeometry(new Rect(0, 0, width, height), CornerRadius, CornerRadius)),
        };
        photoHost.Children.Add(picture);
        if (_services!.CaptionFor(media.Item, width, height) is { } caption)
            photoHost.Children.Add(caption);

        return new Border
        {
            Width = width,
            Height = height,
            CornerRadius = new CornerRadius(CornerRadius),
            Child = photoHost,
            Effect = Shadow,
            // Rasterize once (photo + caption + shadow); after that, moving and rotating it is cheap.
            // A playing video changes every frame, so it skips the cache.
            CacheMode = media.Item.Kind == MediaKind.Video ? null : new BitmapCache { RenderAtScale = 1 },
        };
    }

    /// <summary>A soft charcoal backdrop, lighter in the middle.</summary>
    private static readonly Brush Backdrop = Frozen(new RadialGradientBrush(Color.FromRgb(0x2A, 0x2A, 0x2E), Color.FromRgb(0x0C, 0x0C, 0x0E))
    {
        GradientOrigin = new Point(0.5, 0.45),
        Center = new Point(0.5, 0.45),
        RadiusX = 0.8,
        RadiusY = 0.8,
    });

    private static readonly DropShadowEffect Shadow = Frozen(new DropShadowEffect
    {
        BlurRadius = 18,
        ShadowDepth = 6,
        Direction = 300,
        Opacity = 0.6,
        Color = Colors.Black,
    });

    private static T Frozen<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }

    private sealed record Photo(LoadedMedia Media, FrameworkElement Element, VideoTile? Video);
}
