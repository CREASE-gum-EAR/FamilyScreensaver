using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using FamilyScreensaver.Core.Layouts;
using FamilyScreensaver.Core.Media;
using FamilyScreensaver.Media;

namespace FamilyScreensaver.Layouts;

/// <summary>
/// Rows of photos at their natural aspect ratio scrolling slowly right-to-left. New tiles join at the
/// right edge off screen; tiles that scroll off the left edge are removed and their items released.
/// <para>
/// Motion runs on <see cref="CompositionTarget.Rendering"/> and moves one shared transform, so a frame
/// costs a few arithmetic operations and no allocations.
/// </para>
/// </summary>
internal sealed class CollageWallLayout : ILayoutEngine
{
    private const double Gap = 6;
    private const double RebaseThreshold = 100_000;
    private const double HistoryScreens = 1.0;
    private static readonly TimeSpan MaxStartDelay = TimeSpan.FromSeconds(10);
    private static readonly Duration FadeInDuration = new(TimeSpan.FromMilliseconds(700));

    private readonly List<WallTile> _tiles = new();
    private readonly List<ClockTile> _clocks = new();
    private readonly List<WallTile> _videosToStart = new();
    private readonly TranslateTransform _scroll = new();
    private readonly Canvas _content = new();
    private Canvas? _canvas;
    private LayoutServices? _services;
    private CollageWallModel? _model;
    private DecodeAheadQueue? _queue;
    private double _pixelsPerSecond;
    private TimeSpan _lastRenderTime;
    private DateTime _startedAt;
    private bool _moving;
    private bool _paused;
    private bool _subscribed;
    private double _scrubPending;

    public bool HasContent => _tiles.Count > 0;

    public void Initialize(Canvas canvas, Size size, LayoutServices services)
    {
        _canvas = canvas;
        _services = services;
        _model = new CollageWallModel(size.Width, size.Height, Gap, services.Settings.Rows);
        _pixelsPerSecond = CollageWallModel.PixelsPerSecond(services.Settings.ScrollSpeed);

        _content.RenderTransform = _scroll;
        canvas.Children.Add(_content);

        // Tiles vary in width, so decode by height: a 1-pixel width target makes the lane height decide.
        DpiScale dpi = VisualTreeHelper.GetDpi(canvas);
        int pixelHeight = (int)Math.Ceiling(_model.LaneHeight * dpi.DpiScaleY);
        _queue = new DecodeAheadQueue(services.Picker, services.Loader, pixelWidth: 1, pixelHeight, capacity: 10);
    }

    public void Start()
    {
        if (_queue is null)
            return;
        _queue.Start();
        _startedAt = DateTime.UtcNow;
        Subscribe();
    }

    public void Pause() => _paused = true;

    public void Resume()
    {
        _paused = false;
        _lastRenderTime = TimeSpan.Zero; // don't jump by the time spent paused
    }

    public void Stop()
    {
        Unsubscribe();
        _queue?.Dispose();
        _queue = null;
        foreach (WallTile tile in _tiles)
        {
            _services?.Videos.Release(tile.Video);
            _services?.Picker.Release(tile.Media.Item);
        }
        _tiles.Clear();
        _clocks.Clear();
        _videosToStart.Clear();
        _content.Children.Clear();
        _canvas?.Children.Remove(_content);
    }

    public IReadOnlyList<SelectableTile> GetSelectableTiles() =>
        _model is null
            ? Array.Empty<SelectableTile>()
            : _tiles.Where(t => !t.Removing && _model.IsVisible(t.X, t.Width))
                    .Select(t => new SelectableTile(t.Media.Item, t.Element))
                    .ToList();

    public void Dispose() => Stop();

    private void Subscribe()
    {
        if (_subscribed)
            return;
        CompositionTarget.Rendering += OnRendering;
        _subscribed = true;
    }

    private void Unsubscribe()
    {
        if (!_subscribed)
            return;
        CompositionTarget.Rendering -= OnRendering;
        _subscribed = false;
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        if (_model is null || _queue is null)
            return;

        // Rendering can fire more than once per frame; only act once per new frame time.
        TimeSpan now = ((RenderingEventArgs)e).RenderingTime;
        if (now == _lastRenderTime)
            return;
        double seconds = _lastRenderTime == TimeSpan.Zero ? 0 : (now - _lastRenderTime).TotalSeconds;
        _lastRenderTime = now;

        // Start moving once the screen is covered (or after a while, so a slow network can't stall it).
        if (!_moving && (_model.IsFilled || DateTime.UtcNow - _startedAt > MaxStartDelay))
            _moving = true;

        // Cap the step so a stalled frame doesn't cause a visible jump.
        double step = _moving && !_paused ? _pixelsPerSecond * Math.Min(seconds, 0.1) : 0;
        step += TakeScrubStep(seconds);
        if (step != 0)
        {
            _model.Advance(step);
            _scroll.X = -_model.Offset;
            RecycleOffscreenTiles();
            StopVideosScrolledOff();
            if (_model.Offset > RebaseThreshold)
                Rebase();
        }

        // Add at most one tile per frame to keep frames even.
        AddTileIfNeeded();
        StartVisibleVideos();
    }

    /// <summary>Part of the pending rewind/fast-forward to apply this frame (eases out smoothly).</summary>
    private double TakeScrubStep(double seconds)
    {
        if (Math.Abs(_scrubPending) < 0.5)
        {
            _scrubPending = 0;
            return 0;
        }

        double step = _scrubPending * Math.Clamp(seconds * 8, 0.05, 1);
        if (step > 0)
        {
            // Don't run ahead of the tiles that have loaded; the rest follows as they arrive.
            double room = Math.Max(0, _model!.MaxCoveredOffset - _model.Offset);
            step = Math.Min(step, room);
        }
        else if (step < 0)
        {
            // Can't rewind past the oldest tiles still kept.
            double floor = RewindLimit();
            if (_model!.Offset + step < floor)
            {
                step = Math.Min(0, floor - _model.Offset);
                _scrubPending = 0;
                return step;
            }
        }
        _scrubPending -= step;
        return step;
    }

    /// <summary>The furthest left the view can go without showing an empty lane.</summary>
    private double RewindLimit()
    {
        Span<double> leftmost = stackalloc double[_model!.LaneCount];
        leftmost.Fill(double.MaxValue);
        foreach (WallTile tile in _tiles)
            leftmost[tile.Lane] = Math.Min(leftmost[tile.Lane], tile.X);
        foreach (ClockTile clock in _clocks)
            leftmost[clock.Lane] = Math.Min(leftmost[clock.Lane], clock.X);

        double limit = double.MinValue;
        foreach (double x in leftmost)
            limit = Math.Max(limit, x == double.MaxValue ? _model.Offset : x);
        return Math.Min(limit, _model.Offset);
    }

    /// <summary>A video that scrolls off the left edge stops; if it's scrolled back, it starts again.</summary>
    private void StopVideosScrolledOff()
    {
        for (int i = 0; i < _tiles.Count; i++)
        {
            WallTile tile = _tiles[i];
            if (tile.Video is null || !_model!.IsOffscreen(tile.X, tile.Width))
                continue;
            _services?.Videos.Release(tile.Video);
            tile.Video = null;
            _videosToStart.Add(tile);
        }
    }

    private void StartVisibleVideos()
    {
        for (int i = _videosToStart.Count - 1; i >= 0; i--)
        {
            WallTile tile = _videosToStart[i];
            if (!_model!.IsVisible(tile.X, tile.Width))
                continue;
            _videosToStart.RemoveAt(i);
            tile.Video = _services!.Videos.Show(tile.Media.Item, tile.Element);
        }
    }

    private void AddTileIfNeeded()
    {
        int lane = _model!.LaneNeedingTile(lookAhead: _model.LaneHeight * 2);
        if (lane < 0)
            return;
        if (_services!.Settings.ShowClock && _tiles.Count > 0 && _model.CardDue(lane))
        {
            AddClock(lane);
            return;
        }
        if (!_queue!.TryTake(out LoadedMedia? media) || media is null)
            return;

        double aspect = media.Image.PixelHeight > 0 ? (double)media.Image.PixelWidth / media.Image.PixelHeight : 1.5;
        double width = _model.TileWidth(aspect);
        double height = _model.LaneHeight;
        double x = _model.Place(lane, width);

        Grid element = TileVisual.Create(media.Item, media.Image, width, height, _services);
        AddElement(element, x, width, lane);
        var tile = new WallTile(media, element, x, width, lane);
        _tiles.Add(tile);
        if (media.Item.Kind == MediaKind.Video)
            _videosToStart.Add(tile); // starts playing once it scrolls into view
    }

    /// <summary>A card with the time now, scrolling past like a photo.</summary>
    private void AddClock(int lane)
    {
        double width = _model!.TileWidth(TextCards.ClockAspect);
        double x = _model.PlaceCard(lane, width);
        FrameworkElement element = TextCards.Clock(width, _model.LaneHeight, _services!);
        AddElement(element, x, width, lane);
        _clocks.Add(new ClockTile(element, width, lane) { X = x });
    }

    private void AddElement(FrameworkElement element, double x, double width, int lane)
    {
        Canvas.SetLeft(element, x);
        Canvas.SetTop(element, _model!.LaneTop(lane));
        _content.Children.Add(element);

        // Tiles that appear on screen (during the initial fill) fade in; ones added off screen don't need to.
        if (_model.IsVisible(x, width))
        {
            var fade = new DoubleAnimation(0, 1, FadeInDuration);
            fade.Completed += (_, _) =>
            {
                element.BeginAnimation(UIElement.OpacityProperty, null);
                element.Opacity = 1;
            };
            element.BeginAnimation(UIElement.OpacityProperty, fade);
        }
    }

    private void RecycleOffscreenTiles()
    {
        // Keep about a screen's worth of tiles that have scrolled off, so the user can rewind to them.
        double keepFrom = _model!.Offset - _model.ViewportWidth * HistoryScreens;

        if (_clocks.Count > 0 && _clocks[0].X + _clocks[0].Width < keepFrom)
        {
            _content.Children.Remove(_clocks[0].Element);
            _clocks.RemoveAt(0);
        }

        // Tiles are added in order, but lanes interleave; check the oldest few each frame.
        for (int i = 0; i < _tiles.Count && i < 8; i++)
        {
            WallTile tile = _tiles[i];
            if (tile.X + tile.Width >= keepFrom)
                continue;
            _services?.Videos.Release(tile.Video);
            _videosToStart.Remove(tile);
            _content.Children.Remove(tile.Element);
            _services?.Picker.Release(tile.Media.Item);
            _tiles.RemoveAt(i);
            i--;
        }
    }

    /// <summary>Keeps coordinates small during very long runs (WPF renders in single precision).</summary>
    private void Rebase()
    {
        double amount = _model!.Offset;
        _model.Rebase(amount);
        for (int i = 0; i < _tiles.Count; i++)
        {
            WallTile tile = _tiles[i];
            tile.X -= amount;
            Canvas.SetLeft(tile.Element, tile.X);
        }
        foreach (ClockTile clock in _clocks)
        {
            clock.X -= amount;
            Canvas.SetLeft(clock.Element, clock.X);
        }
        _scroll.X = -_model.Offset;
    }

    public bool Scrub(double screens)
    {
        if (_model is null)
            return false;
        _scrubPending += screens * _model.ViewportWidth;
        // Don't queue up more than a couple of screens; holding the key keeps it going.
        _scrubPending = Math.Clamp(_scrubPending, -_model.ViewportWidth * 2, _model.ViewportWidth * 2);
        return true;
    }

    public void RemoveItem(MediaItem item)
    {
        WallTile? tile = _tiles.FirstOrDefault(t => MediaItem.SamePath(t.Media.Item, item));
        if (tile is null || tile.Removing)
            return;

        tile.Removing = true;
        _services?.Videos.Release(tile.Video);
        tile.Video = null;
        _videosToStart.Remove(tile);

        // Fade out and leave the gap; it scrolls away with the rest of the wall.
        var fade = new DoubleAnimation(0, FadeInDuration);
        fade.Completed += (_, _) =>
        {
            _content.Children.Remove(tile.Element);
            if (_tiles.Remove(tile))
                _services?.Picker.Release(tile.Media.Item);
        };
        tile.Element.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    private sealed class ClockTile(FrameworkElement element, double width, int lane)
    {
        public FrameworkElement Element { get; } = element;
        public double X { get; set; }
        public double Width { get; } = width;
        public int Lane { get; } = lane;
    }

    private sealed class WallTile(LoadedMedia media, Grid element, double x, double width, int lane)
    {
        public int Lane { get; } = lane;
        public bool Removing { get; set; }
        public LoadedMedia Media { get; } = media;
        public Grid Element { get; } = element;
        public double X { get; set; } = x;
        public double Width { get; } = width;
        public VideoTile? Video { get; set; }
    }
}
