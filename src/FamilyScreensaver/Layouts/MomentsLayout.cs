using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FamilyScreensaver.Core.Diagnostics;
using FamilyScreensaver.Core.Geo;
using FamilyScreensaver.Core.Layouts;
using FamilyScreensaver.Core.Media;
using FamilyScreensaver.Media;

namespace FamilyScreensaver.Layouts;

/// <summary>
/// "Time &amp; Place Moments": takes the next photo or video the picker offers, gathers the moment it
/// belongs to (taken within 15 miles of it with no gap over 1 hour — the G key's cluster), and fills the
/// screen with that moment, titled with where and when. After <c>MomentSeconds</c> it fades to the moment
/// around the next pick. [ and ] step back and forward through moments.
/// </summary>
internal sealed class MomentsLayout : ILayoutEngine
{
    private static readonly Duration FadeDuration = new(TimeSpan.FromSeconds(1.6));
    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(1);
    private const int SeedTries = 8;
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
                items = PickMoment();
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

    /// <summary>
    /// A seed from the picker and its moment, sampled down to what fits. Prefers a moment not shown recently
    /// (here or on another screen), then one of at least <see cref="SmallMoment"/> photos, then the biggest.
    /// Only the sampled photos are claimed.
    /// </summary>
    private List<MediaItem>? PickMoment()
    {
        MediaPicker picker = _services!.Picker;
        var seeds = new List<MediaItem>();   // PickNext claimed each; all but the chosen one go back
        (MediaItem Seed, List<MediaItem> Items, (bool, bool, int) Rank)? best = null;
        for (int attempt = 0; attempt < SeedTries; attempt++)
        {
            if (picker.PickNext() is not { } seed)
                break;
            seeds.Add(seed);
            bool fresh = !picker.InRecentMoment(seed);
            List<MediaItem> moment = picker.MomentAround(seed);
            var rank = (fresh, moment.Count >= SmallMoment, moment.Count);
            if (best is null || rank.CompareTo(best.Value.Rank) > 0)
                best = (seed, moment, rank);
            if (fresh && moment.Count >= SmallMoment)
                break;
        }
        if (best is not { } chosen)
        {
            ReleaseAll(seeds);
            return null;
        }
        ReleaseAll(seeds.Where(s => !ReferenceEquals(s, chosen.Seed)));

        List<MediaItem> sample = Moments.Sample(chosen.Items, chosen.Seed, Moments.MaxTiles(_services.Settings.Rows), _random);
        picker.Claim(sample);
        picker.NoteMoment(chosen.Items);
        return sample;
    }

    private void ReleaseAll(IEnumerable<MediaItem> items)
    {
        foreach (MediaItem item in items)
            _services!.Picker.Release(item);
    }

    private double Gap => 8 * _scale;
    private double Margin => 24 * _scale;
    private double TitleBand => 108 * _scale;

    /// <summary>Decodes the moment's pictures and builds its layer (not yet on screen). Null if none could be shown.</summary>
    private async Task<Moment?> BuildAsync(List<MediaItem> items)
    {
        LayoutServices services = _services!;
        double areaWidth = _size.Width - Margin * 2;
        double areaHeight = _size.Height - Margin - TitleBand;
        IReadOnlyList<TileRect> rects = Moments.Arrange(items.Select(i => i.AspectRatio ?? 1.5).ToList(), areaWidth, areaHeight, Gap);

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
            FrameworkElement element = BuildTile(image, r.Width, r.Height, out Grid host);
            Canvas.SetLeft(element, Margin + r.X);
            Canvas.SetTop(element, Margin + r.Y);
            layer.Children.Add(element);
            tiles.Add(new Tile(items[i], element, host));
        }
        if (tiles.Count == 0)
            return null;

        layer.Children.Add(BuildTitle(tiles.Select(t => t.Item).ToList()));
        return new Moment(layer, tiles);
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

    private static FrameworkElement BuildTile(BitmapSource image, double width, double height, out Grid host)
    {
        var picture = new Image { Source = image, Stretch = Stretch.UniformToFill, Width = width, Height = height };
        RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
        host = new Grid
        {
            Width = width,
            Height = height,
            Clip = Frozen(new RectangleGeometry(new Rect(0, 0, width, height), 4, 4)),
        };
        host.Children.Add(picture);
        return host;
    }

    /// <summary>"Asheville, NC" over "Saturday, June 14, 2014 · 2:10 – 4:45 PM", centered at the bottom.</summary>
    private FrameworkElement BuildTitle(List<MediaItem> items)
    {
        LayoutServices services = _services!;
        double scale = _scale * services.CaptionScale;
        FontFamily font = Captions.FontFor(services.Settings.CaptionFont) ?? Captions.DefaultFont;
        string? place = items.Select(i => services.Places.Find(i)).FirstOrDefault(p => !string.IsNullOrEmpty(p));

        var panel = new StackPanel { Width = _size.Width, IsHitTestVisible = false };
        if (place is not null)
        {
            panel.Children.Add(new TextBlock
            {
                Text = place,
                FontFamily = font,
                FontSize = 38 * scale,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
            });
        }
        panel.Children.Add(new TextBlock
        {
            Text = WhenText(items),
            FontFamily = font,
            FontSize = (place is null ? 38 : 23) * scale,
            FontWeight = place is null ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = place is null ? Brushes.White : SoftWhite,
            HorizontalAlignment = HorizontalAlignment.Center,
        });
        panel.Loaded += (_, _) => Canvas.SetTop(panel, _size.Height - TitleBand / 2 - panel.ActualHeight / 2 - 4 * _scale);
        Canvas.SetLeft(panel, 0);
        Canvas.SetTop(panel, _size.Height - TitleBand);
        return panel;
    }

    private static string WhenText(List<MediaItem> items)
    {
        DateTime first = items.Min(i => i.Taken), last = items.Max(i => i.Taken);
        CultureInfo c = CultureInfo.CurrentCulture;
        if (first.Date != last.Date)
            return LocationFilter.DateRange(first, last);
        string day = first.ToString("dddd, MMMM d, yyyy", c);
        if (!items.Any(i => i.TakenFromMetadata))
            return day;
        string from = first.ToString("t", c), to = last.ToString("t", c);
        return from == to ? $"{day}  ·  {from}" : $"{day}  ·  {from} – {to}";
    }

    public IReadOnlyList<SelectableTile> GetSelectableTiles() =>
        _current?.Tiles.Select(t => new SelectableTile(t.Item, t.Element)).ToList() ?? (IReadOnlyList<SelectableTile>)Array.Empty<SelectableTile>();

    public void RemoveItem(MediaItem item)
    {
        _removed.Add(item.Path);
        if (_current is not { } moment)
            return;
        Tile? tile = moment.Tiles.FirstOrDefault(t => string.Equals(t.Item.Path, item.Path, StringComparison.OrdinalIgnoreCase));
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

    private static readonly Brush Backdrop = Frozen(new SolidColorBrush(Color.FromRgb(0x0C, 0x0C, 0x0E)));
    private static readonly Brush SoftWhite = Frozen(new SolidColorBrush(Color.FromArgb(0xD8, 0xFF, 0xFF, 0xFF)));

    private static T Frozen<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }

    private sealed record Moment(Canvas Layer, List<Tile> Tiles);

    private sealed class Tile(MediaItem item, FrameworkElement element, Grid host)
    {
        public MediaItem Item { get; } = item;
        public FrameworkElement Element { get; } = element;
        public Grid Host { get; } = host;
        public VideoTile? Video { get; set; }
    }
}
