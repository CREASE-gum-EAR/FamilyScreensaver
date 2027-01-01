using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using FamilyScreensaver.Core.Layouts;
using FamilyScreensaver.Core.Media;
using FamilyScreensaver.Media;

namespace FamilyScreensaver.Layouts;

/// <summary>
/// A fixed grid of photos filling the screen. Tiles fill in one by one at start; after that, every
/// <c>MosaicFlipSeconds</c> one of the longest-shown tiles changes with a crossfade or a card flip. With
/// <c>ShowClock</c> on, one landscape cell is split between a portrait clock card and a narrower photo; when
/// its turn to change comes, the clock moves to another cell.
/// </summary>
internal sealed class MosaicGridLayout : ILayoutEngine
{
    private const double Gap = 6;
    private static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan FillStagger = TimeSpan.FromMilliseconds(150);
    private static readonly Duration FadeDuration = new(TimeSpan.FromMilliseconds(1200));
    private static readonly Duration FlipHalfDuration = new(TimeSpan.FromMilliseconds(350));
    private static readonly Brush TileBackground = WpfHelpers.Freeze(new SolidColorBrush(Color.FromRgb(0x14, 0x14, 0x16)));

    private readonly Random _random = new();
    private readonly List<Tile> _tiles = new();
    private readonly DispatcherTimer _timer;
    private Canvas? _canvas;
    private LayoutServices? _services;
    private DecodeAheadQueue? _queue;
    private TimeSpan _flipInterval;
    private DateTime _nextChange;
    private const int MaxShapeWaits = 5; // ticks (1 s) to wait for a photo of the right shape
    private bool _running;
    private bool _paused;
    private int _shapeWaits;

    public MosaicGridLayout()
    {
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TickInterval };
        _timer.Tick += OnTick;
    }

    public bool HasContent => _tiles.Any(t => t.Current is not null);

    public void Initialize(Canvas canvas, Size size, LayoutServices services)
    {
        _canvas = canvas;
        _services = services;
        _flipInterval = TimeSpan.FromSeconds(services.Settings.MosaicFlipSeconds);

        DpiScale dpi = VisualTreeHelper.GetDpi(canvas);
        IReadOnlyList<CellRect> cells = MosaicGrid.Cells(size.Width, size.Height, Gap, services.Settings.Rows, _random);
        foreach (CellRect cell in cells)
        {
            var host = new Grid
            {
                Width = cell.Width,
                Height = cell.Height,
                Background = TileBackground,
                ClipToBounds = true,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = new ScaleTransform(1, 1),
                Clip = WpfHelpers.Freeze(new RectangleGeometry(new Rect(0, 0, cell.Width, cell.Height), TileVisual.CornerRadius, TileVisual.CornerRadius)),
            };
            Canvas.SetLeft(host, cell.X);
            Canvas.SetTop(host, cell.Y);
            canvas.Children.Add(host);
            _tiles.Add(new Tile(host, cell.IsPortrait));
        }

        // Every cell is the same width, and a portrait cell is two landscape ones tall. Decoding to cover a
        // landscape cell gives a landscape photo exactly its size and a portrait photo (about 3:4) enough
        // height for a portrait cell, so one decode-ahead queue serves the whole grid.
        CellRect first = cells.FirstOrDefault(c => !c.IsPortrait, cells[0]);
        int pixelWidth = (int)Math.Ceiling(first.Width * dpi.DpiScaleX);
        int pixelHeight = (int)Math.Ceiling((first.IsPortrait ? first.Height / 2 : first.Height) * dpi.DpiScaleY);
        _queue = new DecodeAheadQueue(services.Picker, services.Loader, pixelWidth, pixelHeight,
            capacity: Math.Clamp(cells.Count / 2, 6, 12));
    }

    public void Start()
    {
        _queue?.Start();
        _nextChange = DateTime.UtcNow;
        _running = true;
        _timer.Start();
    }

    /// <summary>Stops tiles from changing. Empty tiles still fill, so pausing early never leaves gaps.</summary>
    public void Pause() => _paused = true;

    public void Resume()
    {
        if (!_paused)
            return;
        _paused = false;
        _nextChange = DateTime.UtcNow + _flipInterval;
    }

    public void Stop()
    {
        _running = false;
        _timer.Stop();
        _queue?.Dispose();
        _queue = null;

        foreach (Tile tile in _tiles)
        {
            _services?.Videos.Release(tile.Video);
            tile.Video = null;
            if (tile.Current is not null)
                _services?.Picker.Release(tile.Current.Item);
            if (tile.Outgoing is not null)
                _services?.Picker.Release(tile.Outgoing.Item);
            tile.Current = tile.Outgoing = null;
        }
        _tiles.Clear();
        _canvas?.Children.Clear();
    }

    public IReadOnlyList<SelectableTile> GetSelectableTiles() =>
        _tiles.Where(t => t.Current is not null)
              .Select(t => new SelectableTile(t.Current!.Item, t.IsClock ? t.PhotoElement! : t.Host))
              .ToList();

    public void Dispose() => Stop();

    public bool Scrub(double screens) => false;

    /// <summary>Fades the tile out; the empty cell then fills with a new item (even while paused).</summary>
    public void RemoveItem(MediaItem item)
    {
        Tile? tile = _tiles.FirstOrDefault(t => t.Current is not null && MediaItem.SamePath(t.Current.Item, item));
        if (tile is null || tile.CurrentElement is not { } element || tile.Animating)
            return;

        _services?.Videos.Release(tile.Video);
        tile.Video = null;
        tile.Animating = true;
        LoadedMedia removed = tile.Current!;
        var fade = new DoubleAnimation(0, FadeDuration);
        fade.Completed += (_, _) =>
        {
            tile.Host.Children.Remove(element);
            tile.Current = null;
            tile.CurrentElement = tile.PhotoElement = null;
            tile.IsClock = false; // dealt again when the cell refills
            tile.Animating = false;
            _services?.Picker.Release(removed.Item);
            _nextChange = DateTime.UtcNow; // refill straight away
        };
        element.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    private void OnTick(object? sender, EventArgs e)
    {
        if (!_running || _queue is null)
            return;

        DateTime now = DateTime.UtcNow;
        if (now < _nextChange)
            return;

        // Fill empty tiles first (staggered so the grid "deals" in), then change one tile per interval.
        List<Tile> empty = _tiles.Where(t => t.Current is null && !t.Animating).OrderBy(_ => _random.Next()).ToList();
        if (empty.Count == 0 && _paused)
            return;
        List<Tile> candidates = empty.Count > 0 ? empty : TilesToChange();

        // The clock is dealt in right after the first photo.
        bool withClock = false;
        if (HasContent && _services!.Settings.ShowClock && !_tiles.Any(t => t.IsClock) &&
            empty.FirstOrDefault(t => !t.IsPortrait) is { } clockCell)
        {
            withClock = true;
            candidates = new List<Tile> { clockCell };
        }
        if (candidates.Count == 0)
            return;

        // A photo goes to a cell of its own shape (portrait or landscape) when one is ready. If none is,
        // wait a moment for one, then crop whatever is ready to fit.
        Tile? target = null;
        LoadedMedia? media = null;
        foreach (Tile tile in candidates)
        {
            if (_queue.TryTake(m => Fits(m, portrait: tile.IsPortrait || withClock), out media))
            {
                target = tile;
                break;
            }
        }
        if (target is null)
        {
            if (++_shapeWaits < MaxShapeWaits || !_queue.TryTake(out media))
                return;
            target = candidates[0];
        }
        _shapeWaits = 0;
        if (media is null)
            return;

        // The clock's turn to change: it moves to the landscape cell that has waited longest, with a photo beside
        // it. If there's no such cell or photo, it stays and only the photo beside it changes.
        if (target.IsClock)
        {
            Tile? next = _tiles.Where(t => t != target && !t.Animating && !t.IsPortrait).MinBy(t => t.ShownAt);
            if (next is not null && (_queue.TryTake(m => Fits(m, portrait: true), out LoadedMedia? beside) || _queue.TryTake(out beside)) && beside is not null)
                Show(next, beside, withClock: true, flip: false);
            else
                withClock = true;
        }

        Show(target, media, withClock, flip: empty.Count == 0 && !withClock && _random.Next(3) == 0);
        _nextChange = now + (empty.Count > 0 ? FillStagger : _flipInterval);
    }

    /// <summary>True if the photo's shape suits the space: portrait in portrait, landscape in landscape, square in either.</summary>
    private static bool Fits(LoadedMedia media, bool portrait)
    {
        int w = media.Image.PixelWidth, h = media.Image.PixelHeight;
        if (w <= 0 || h <= 0)
            return true;
        double aspect = (double)w / h;
        return aspect is > 0.9 and < 1.1 || (aspect < 1) == portrait;
    }

    /// <summary>
    /// The three longest-shown tiles in random order, so every tile changes regularly but not in order.
    /// Videos change like photos; they play for as long as they're showing.
    /// </summary>
    private List<Tile> TilesToChange() =>
        _tiles.Where(t => !t.Animating).OrderBy(t => t.ShownAt).Take(3).OrderBy(_ => _random.Next()).ToList();

    private void Show(Tile tile, LoadedMedia media, bool withClock, bool flip)
    {
        double width = tile.Host.Width, height = tile.Host.Height;

        // The tile's content: the image, a caption on top, and (later) a video player between them.
        Grid photo;
        Grid image = withClock
            ? TileVisual.CreateWithCard((w, h) => TextCards.Clock(w, h, _services!), cardFirst: _random.Next(2) == 0, maxShare: 0.5,
                width, height, Gap, w => TileVisual.Create(media.Item, media.Image, w, height, _services!), out photo)
            : photo = TileVisual.Create(media.Item, media.Image, width, height, _services!);

        // A video that's still waiting for a slot stops here; its poster takes part in the transition.
        _services?.Videos.Release(tile.Video);
        tile.Video = null;

        tile.Outgoing = tile.Current;
        tile.OutgoingElement = tile.CurrentElement;
        tile.Current = media;
        tile.IsClock = withClock;
        tile.CurrentElement = image;
        tile.PhotoElement = photo;
        tile.ShownAt = DateTime.UtcNow;

        tile.Animating = true;
        if (flip && tile.OutgoingElement is not null)
            FlipIn(tile, image);
        else
            FadeIn(tile, image);
    }

    private void FadeIn(Tile tile, Grid image)
    {
        image.Opacity = 0;
        tile.Host.Children.Add(image);
        var fade = new DoubleAnimation(0, 1, FadeDuration) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
        fade.Completed += (_, _) => FinishChange(tile);
        image.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    private void FlipIn(Tile tile, Grid image)
    {
        var scale = (ScaleTransform)tile.Host.RenderTransform;
        var close = new DoubleAnimation(1, 0, FlipHalfDuration) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn } };
        close.Completed += (_, _) =>
        {
            tile.Host.Children.Add(image);
            if (tile.OutgoingElement is not null)
                tile.Host.Children.Remove(tile.OutgoingElement);
            var open = new DoubleAnimation(0, 1, FlipHalfDuration) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
            open.Completed += (_, _) =>
            {
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                scale.ScaleX = 1;
                FinishChange(tile);
            };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, open);
        };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, close);
    }

    private void FinishChange(Tile tile)
    {
        tile.Animating = false;
        if (tile.OutgoingElement is not null)
            tile.Host.Children.Remove(tile.OutgoingElement);
        if (tile.Outgoing is not null)
            _services?.Picker.Release(tile.Outgoing.Item);
        tile.Outgoing = null;
        tile.OutgoingElement = null;

        // Drop the finished animation so the image isn't held by an animation clock.
        tile.CurrentElement?.BeginAnimation(UIElement.OpacityProperty, null);
        if (tile.CurrentElement is not null)
            tile.CurrentElement.Opacity = 1;

        // Start a video once its poster is fully in place, so the player sits on top of it.
        if (_running && tile.Current?.Item.Kind == Core.Media.MediaKind.Video && tile.Video is null)
            tile.Video = _services?.Videos.Show(tile.Current.Item, tile.PhotoElement!);
    }

    private sealed class Tile(Grid host, bool isPortrait)
    {
        public Grid Host { get; } = host;
        public bool IsPortrait { get; } = isPortrait;
        public LoadedMedia? Current { get; set; }
        public bool IsClock { get; set; }
        public Grid? CurrentElement { get; set; }

        /// <summary>The photo itself: all of <see cref="CurrentElement"/>, or the part beside the clock.</summary>
        public Grid? PhotoElement { get; set; }
        public LoadedMedia? Outgoing { get; set; }
        public Grid? OutgoingElement { get; set; }
        public DateTime ShownAt { get; set; } = DateTime.MinValue;
        public bool Animating { get; set; }
        public VideoTile? Video { get; set; }
    }
}
