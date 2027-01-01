using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FamilyScreensaver.Core.Diagnostics;
using FamilyScreensaver.Core.Layouts;
using FamilyScreensaver.Core.Media;
using FamilyScreensaver.Media;

namespace FamilyScreensaver.Layouts;

/// <summary>
/// "Time &amp; Place Moments": takes the next photo or video the picker offers, gathers the moment it
/// belongs to (taken within 15 miles of it with no gap over 1 hour — the G key's cluster), and fills the
/// screen with that moment. Text cards sit among the photos: where and when it was in the shortest row, the time
/// now (if <c>ShowClock</c> is on) last. After <c>MomentSeconds</c> it fades to the moment around the next pick. [ and ]
/// step back and forward through moments.
/// </summary>
internal sealed class MomentsLayout : ILayoutEngine
{
    private static readonly Duration FadeDuration = new(TimeSpan.FromSeconds(1.6));
    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(1);
    private const int SmallMoment = 3;   // fewer than this: try another seed first
    private const int HistoryLength = 30;

    private readonly Random _random = new();
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background);
    private readonly List<List<MediaItem>> _history = new();
    private readonly HashSet<string> _removed = new(StringComparer.OrdinalIgnoreCase);
    private readonly CancellationTokenSource _cancellation = new();
    private Canvas? _canvas;
    private LayoutServices? _services;
    private Size _size;
    private double _scale = 1;
    private Moment? _current;
    private readonly List<Moment> _leaving = new();
    private int _historyIndex = -1;
    private bool _loading;
    private bool _paused;
    private bool _stopped;

    public bool HasContent => _current?.Tiles.Count > 0;

    public void Initialize(Canvas canvas, Size size, LayoutServices services)
    {
        _canvas = canvas;
        _services = services;
        _size = size;
        _scale = Math.Max(1, size.Height / 1080.0);
        canvas.Background = Backdrop;
        _timer.Tick += (_, _) =>
        {
            if (!_paused)
                _ = ShowAsync(next: true);
        };
    }

    public void Start() => _ = ShowAsync(next: true);

    public void Pause()
    {
        _paused = true;
        _timer.Stop();
    }

    public void Resume()
    {
        _paused = false;
        if (!_stopped)
            RestartTimer(HasContent ? HoldTime : RetryInterval);
    }

    private TimeSpan HoldTime => TimeSpan.FromSeconds(_services?.Settings.MomentSeconds ?? 20);

    private void RestartTimer(TimeSpan interval)
    {
        _timer.Stop();
        _timer.Interval = interval;
        if (!_paused && !_stopped)
            _timer.Start();
    }

    public bool Scrub(double screens)
    {
        if (_loading || _stopped)
            return true;
        if (screens > 0)
            _ = ShowAsync(next: true);
        else if (_historyIndex > 0)
            _ = ShowAsync(next: false);
        return true;
    }

    /// <summary>Shows the next moment (a new one, or the next in the history after going back), or the previous one.</summary>
    private async Task ShowAsync(bool next)
    {
        if (_loading || _stopped || _services is null || _canvas is null)
            return;
        _loading = true;
        try
        {
            List<MediaItem>? items;
            int index;
            if (next && _historyIndex < _history.Count - 1)
            {
                index = _historyIndex + 1;
                items = Revisit(index);
            }
            else if (!next)
            {
                index = _historyIndex - 1;
                items = Revisit(index);
            }
            else
            {
                items = Moments.Pick(_services.Picker, Moments.MaxTiles(_services.Settings.Rows), SmallMoment, _random);
                index = -1;
            }

            if (items is null || items.Count == 0)
            {
                RestartTimer(RetryInterval); // nothing to show yet (library loading, or everything filtered out)
                return;
            }

            Moment? moment;
            try
            {
                moment = await BuildAsync(items);
            }
            catch
            {
                ReleaseAll(items); // claimed, but never got on screen
                throw;
            }
            if (_stopped)
            {
                if (moment is not null)
                    ReleaseTiles(moment);
                return;
            }
            if (moment is null)
            {
                RestartTimer(RetryInterval);
                return;
            }

            if (index < 0)
            {
                _history.Add(moment.Tiles.Select(t => t.Item).ToList());
                if (_history.Count > HistoryLength)
                    _history.RemoveAt(0);
                index = _history.Count - 1;
            }
            _historyIndex = index;
            Swap(moment);
            RestartTimer(HoldTime);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Log.Error("Showing a moment failed.", ex);
            RestartTimer(RetryInterval);
        }
        finally
        {
            _loading = false;
        }
    }

    private List<MediaItem>? Revisit(int index)
    {
        if (index < 0 || index >= _history.Count)
            return null;
        List<MediaItem> items = _history[index].Where(i => !_removed.Contains(i.Path)).ToList();
        _services!.Picker.Claim(items);
        return items;
    }

    private void ReleaseAll(IEnumerable<MediaItem> items)
    {
        foreach (MediaItem item in items)
            _services!.Picker.Release(item);
    }

    private double Gap => 8 * _scale;

    /// <summary>Decodes the moment's pictures and builds its layer (not yet on screen). Null if none could be shown.</summary>
    private async Task<Moment?> BuildAsync(List<MediaItem> items)
    {
        LayoutServices services = _services!;
        (TileRect placeRect, IReadOnlyList<TileRect> rects, TileRect clockRect) = Moments.ArrangeWithCards(
            items.Select(i => i.AspectRatio ?? 1.5).ToList(), _size.Width - Gap * 2, _size.Height - Gap * 2, Gap,
            lastCard: services.Settings.ShowClock);

        DpiScale dpi = VisualTreeHelper.GetDpi(_canvas!);
        CancellationToken token = _cancellation.Token;
        Task<BitmapSource?>[] loads = items.Select((item, i) => services.Loader.LoadAsync(item,
            Math.Max(1, (int)Math.Ceiling(rects[i].Width * dpi.DpiScaleX)),
            Math.Max(1, (int)Math.Ceiling(rects[i].Height * dpi.DpiScaleY)), token)).ToArray();
        BitmapSource?[] images = await Task.WhenAll(loads);

        var layer = new Canvas { Width = _size.Width, Height = _size.Height, Opacity = 0 };
        var tiles = new List<Tile>();
        for (int i = 0; i < items.Count; i++)
        {
            if (images[i] is not { } image)
            {
                services.Picker.MarkUnavailable(items[i]);
                continue;
            }
            TileRect r = rects[i];
            Grid host = TileVisual.Create(image, r.Width, r.Height);
            Add(layer, host, r);
            tiles.Add(new Tile(items[i], host, host));
        }
        if (tiles.Count == 0)
            return null;

        List<MediaItem> shown = tiles.Select(t => t.Item).ToList();
        string? place = shown.Select(i => services.Places.Find(i)).FirstOrDefault(p => !string.IsNullOrEmpty(p));
        Add(layer, TextCards.Place(place, shown, placeRect.Width, placeRect.Height, services), placeRect);
        if (services.Settings.ShowClock)
            Add(layer, TextCards.Clock(clockRect.Width, clockRect.Height, services), clockRect);
        return new Moment(layer, tiles);
    }

    private void Add(Canvas layer, FrameworkElement element, TileRect rect)
    {
        Canvas.SetLeft(element, Gap + rect.X);
        Canvas.SetTop(element, Gap + rect.Y);
        layer.Children.Add(element);
    }

    /// <summary>Fades the new moment in over the old one, then lets the old one go.</summary>
    private void Swap(Moment moment)
    {
        Moment? old = _current;
        _current = moment;
        _canvas!.Children.Add(moment.Layer);
        foreach (Tile tile in moment.Tiles)
        {
            if (tile.Item.Kind == MediaKind.Video)
                tile.Video = _services!.Videos.Show(tile.Item, tile.Host);
        }
        moment.Layer.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(1, FadeDuration) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });

        if (old is null)
            return;
        _leaving.Add(old);
        // Its videos stop now; the pictures fade out with the layer.
        foreach (Tile tile in old.Tiles)
        {
            _services!.Videos.Release(tile.Video);
            tile.Video = null;
        }
        var fade = new DoubleAnimation(0, FadeDuration) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
        fade.Completed += (_, _) => Retire(old);
        old.Layer.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    private void Retire(Moment moment)
    {
        if (!_leaving.Remove(moment))
            return;
        ReleaseTiles(moment);
        _canvas?.Children.Remove(moment.Layer);
    }

    private void ReleaseTiles(Moment moment)
    {
        foreach (Tile tile in moment.Tiles)
        {
            _services?.Videos.Release(tile.Video);
            tile.Video = null;
            _services?.Picker.Release(tile.Item);
        }
    }

    public IReadOnlyList<SelectableTile> GetSelectableTiles() =>
        _current?.Tiles.Select(t => new SelectableTile(t.Item, t.Element)).ToList() ?? (IReadOnlyList<SelectableTile>)Array.Empty<SelectableTile>();

    public void RemoveItem(MediaItem item)
    {
        _removed.Add(item.Path);
        if (_current is not { } moment)
            return;
        Tile? tile = moment.Tiles.FirstOrDefault(t => MediaItem.SamePath(t.Item, item));
        if (tile is null)
            return;
        moment.Tiles.Remove(tile);
        _services?.Videos.Release(tile.Video);
        tile.Video = null;
        _services?.Picker.Release(tile.Item);
        var fade = new DoubleAnimation(0, new Duration(TimeSpan.FromMilliseconds(800)));
        fade.Completed += (_, _) => moment.Layer.Children.Remove(tile.Element);
        tile.Element.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    public void Stop()
    {
        if (_stopped)
            return;
        _stopped = true;
        _timer.Stop();
        _cancellation.Cancel();
        if (_current is { } current)
            ReleaseTiles(current);
        foreach (Moment moment in _leaving)
            ReleaseTiles(moment);
        _current = null;
        _leaving.Clear();
        if (_canvas is not null)
        {
            _canvas.Children.Clear();
            _canvas.Background = null;
        }
    }

    public void Dispose()
    {
        Stop();
        _cancellation.Dispose();
    }

    private static readonly Brush Backdrop = WpfHelpers.Freeze(new SolidColorBrush(Color.FromRgb(0x0C, 0x0C, 0x0E)));

    private sealed record Moment(Canvas Layer, List<Tile> Tiles);

    private sealed class Tile(MediaItem item, FrameworkElement element, Grid host)
    {
        public MediaItem Item { get; } = item;
        public FrameworkElement Element { get; } = element;
        public Grid Host { get; } = host;
        public VideoTile? Video { get; set; }
    }
}
