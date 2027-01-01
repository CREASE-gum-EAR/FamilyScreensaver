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
/// "Splitting Cascade": starts with a portrait and two landscapes, then one photo at a time fades into two new
/// ones in its place, every <c>MosaicFlipSeconds</c> at first and <c>CascadeSpeedUpPercent</c> faster at each
/// level, until the screen has halved <c>CascadeLevels</c> times. It holds for a few seconds, then fades to the next round. Photos come from the
/// picker, or each round from one moment (<see cref="Moments.Pick"/>). A moment too small to give every split
/// two new photos keeps the splitting photo in one half instead, so it ends with all its photos on screen. A
/// card says where and when the moment was, so its photos have no captions.
/// </summary>
internal sealed class CascadeLayout(bool moments) : ILayoutEngine
{
    private static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan HoldAtEnd = TimeSpan.FromSeconds(6);
    private static readonly Duration SplitDuration = new(TimeSpan.FromSeconds(1));
    private static readonly Duration FadeDuration = new(TimeSpan.FromSeconds(1.6));
    private static readonly IEasingFunction Ease = new SineEase { EasingMode = EasingMode.EaseInOut };
    private static readonly Brush Backdrop = WpfHelpers.Freeze(new SolidColorBrush(Color.FromRgb(0x0C, 0x0C, 0x0E)));
    private const int StepsAhead = 8;    // splits whose photos are loaded in advance
    private const int ShapeTries = 20;   // items to pick, looking for one that fits a tile's shape
    private const int MaxSpares = 60;    // picked items kept for tiles of the other shape
    private const int LoadTries = 3;
    private const int VideoLevels = 6;   // tiles split more often than this are too small (and many) to play videos
    private const int GoodMoment = 8;    // fewer photos than this: try another moment first

    private readonly Random _random = new();
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TickInterval };
    private readonly List<Round> _leaving = new();
    private readonly List<MediaItem> _spares = new(); // from the picker, claimed, for a later tile or round
    private Canvas? _canvas;
    private LayoutServices? _services;
    private Size _size;
    private double _gap = 6;
    private Round? _round;
    private DateTime _due;
    private TimeSpan _remaining;
    private bool _starting;
    private bool _paused;
    private bool _stopped;

    public bool HasContent => _round?.Tiles.Values.Any(t => t.Media is not null) == true;

    public void Initialize(Canvas canvas, Size size, LayoutServices services)
    {
        _canvas = canvas;
        _services = services;
        _size = size;
        _gap = 6 * Math.Max(1, size.Height / 1080.0);
        canvas.Background = Backdrop;
        _timer.Tick += OnTick;
    }

    public void Start()
    {
        _due = DateTime.UtcNow;
        _timer.Start();
        _ = StartRoundAsync();
    }

    public void Pause()
    {
        if (_paused)
            return;
        _paused = true;
        _remaining = _due - DateTime.UtcNow;
    }

    public void Resume()
    {
        if (!_paused)
            return;
        _paused = false;
        _due = DateTime.UtcNow + (_remaining > TimeSpan.Zero ? _remaining : TimeSpan.Zero);
    }

    public bool Scrub(double screens) => false;

    private void OnTick(object? sender, EventArgs e)
    {
        // The first photo may still come up while paused; after that, nothing changes.
        if (_stopped || _starting || (_paused && HasContent) || DateTime.UtcNow < _due)
            return;
        if (_round is not { } round || round.Done || !HasContent)
        {
            _ = StartRoundAsync();
            return;
        }

        if (round.Steps.Count == 0)
        {
            End(round);
            return;
        }
        Step step = round.Steps.Peek();
        if (!step.Photos.All(p => p.IsCompleted))
            return; // a slow drive: split as soon as the photos are ready
        round.Steps.Dequeue();
        if (!Split(round, step))
        {
            End(round); // no more photos could be loaded
            return;
        }
        PlanAhead(round);
        if (round.Steps.Count == 0)
            End(round);
        else
            _due = DateTime.UtcNow + Wait(round);
    }

    /// <summary>The wait before the next planned split.</summary>
    private TimeSpan Wait(Round round) => round.Steps.Count == 0
        ? HoldAtEnd
        : TimeSpan.FromSeconds(CascadeRound.SecondsBefore(round.Steps.Peek().Split.Parent.Level,
            _services!.Settings.MosaicFlipSeconds, _services.Settings.CascadeSpeedUpPercent));

    private void End(Round round)
    {
        round.Done = true;
        _due = DateTime.UtcNow + HoldAtEnd;
    }

    /// <summary>Loads the next round's first photos, then fades them in over the finished round.</summary>
    private async Task StartRoundAsync()
    {
        if (_starting || _stopped || _services is not { } services || _canvas is null)
            return;
        _starting = true;
        Round? round = null;
        try
        {
            int levels = services.Settings.CascadeLevels;
            List<MediaItem>? items = moments
                ? Moments.Pick(services.Picker, (2 << levels) - 1, Math.Min(GoodMoment, 1 << levels), _random)
                : new List<MediaItem>();
            if (items is not null)
            {
                var model = new CascadeRound(_size.Width, _size.Height, _gap, levels,
                    moments ? items.Count : int.MaxValue, services.Settings.ShowClock, place: moments, _random);
                round = new Round(model, new Canvas { Width = _size.Width, Height = _size.Height, Opacity = 0 }, items);
                CascadeTile[] start = model.Tiles.ToArray();
                foreach (CascadeTile tile in start)
                    round.Media[tile] = LoadNextAsync(round, tile);
                LoadedMedia?[] photos = await Task.WhenAll(start.Select(t => round.Media[t]));
                if (!_stopped && photos.Any(p => p is not null))
                {
                    for (int i = 0; i < start.Length; i++)
                        AddTile(round, start[i], photos[i]);
                    Swap(round);
                    PlanAhead(round);
                    _due = DateTime.UtcNow + Wait(round);
                    _remaining = Wait(round); // if paused meanwhile
                    return;
                }
                foreach (LoadedMedia photo in photos.OfType<LoadedMedia>())
                    services.Picker.Release(photo.Item);
                Abandon(round);
            }
            _due = DateTime.UtcNow + RetryInterval; // nothing to show yet (library loading, or everything filtered out)
        }
        catch (Exception ex)
        {
            Log.Error("Starting a cascade failed.", ex);
            if (round is not null && round != _round)
                Abandon(round);
            _due = DateTime.UtcNow + RetryInterval;
        }
        finally
        {
            _starting = false;
        }
    }

    /// <summary>Decides the next few splits and starts loading their photos.</summary>
    private void PlanAhead(Round round)
    {
        while (round.Steps.Count < StepsAhead)
        {
            int splitsLeft = round.Model.SplitsLeft;
            if (round.Model.Split() is not { } split)
                return;
            bool keep = moments && round.Items.Count < splitsLeft * 2;
            int kept = keep ? _random.Next(split.Children.Count) : -1;
            Task<LoadedMedia?>[] photos = split.Children.Select((child, i) =>
                i == kept ? LoadAgainAsync(round, split.Parent, child) : LoadNextAsync(round, child)).ToArray();
            for (int i = 0; i < photos.Length; i++)
                round.Media[split.Children[i]] = photos[i];
            round.Media.Remove(split.Parent);
            round.Steps.Enqueue(new Step(split, photos));
        }
    }

    /// <summary>
    /// The next item for a tile: one of its shape if at all possible, otherwise the closest. Claimed until released.
    /// </summary>
    private MediaItem? Take(Round round, CascadeTile tile)
    {
        bool portrait = tile.IsPortrait || tile.Card != CascadeCard.None; // a card leaves a narrower space
        List<MediaItem> items = moments ? round.Items : _spares;
        int index = items.FindIndex(i => Fits(i, portrait));
        for (int tries = 0; !moments && index < 0 && tries < ShapeTries && _services!.Picker.PickNext() is { } next; tries++)
        {
            items.Add(next);
            if (Fits(next, portrait))
                index = items.Count - 1;
        }
        if (items.Count == 0)
            return null;
        if (index < 0)
            index = items.IndexOf(portrait ? items.MinBy(i => i.AspectRatio ?? 1)! : items.MaxBy(i => i.AspectRatio ?? 1)!);
        MediaItem item = items[index];
        items.RemoveAt(index);
        while (!moments && items.Count > MaxSpares)
        {
            _services!.Picker.Release(items[0]);
            items.RemoveAt(0);
        }
        return item;
    }

    /// <summary>Portrait in portrait, landscape in landscape, nearly square in either.</summary>
    private static bool Fits(MediaItem item, bool portrait) =>
        item.AspectRatio is { } aspect && (aspect is > 0.9 and < 1.1 || aspect < 1 == portrait);

    private async Task<LoadedMedia?> LoadNextAsync(Round round, CascadeTile tile)
    {
        for (int attempt = 0; attempt < LoadTries && !round.Gone; attempt++)
        {
            if (Take(round, tile) is not { } item)
                return null;
            BitmapSource? image = await DecodeAsync(round, item, tile);
            if (round.Gone)
            {
                _services!.Picker.Release(item);
                return null;
            }
            if (image is not null)
                return new LoadedMedia(item, image);
            _services!.Picker.MarkUnavailable(item);
        }
        return null;
    }

    /// <summary>The splitting tile's own photo, for one of its halves.</summary>
    private async Task<LoadedMedia?> LoadAgainAsync(Round round, CascadeTile parent, CascadeTile tile)
    {
        if (await round.Media[parent] is not { } media || round.Gone)
            return null;
        BitmapSource? image = await DecodeAsync(round, media.Item, tile);
        return round.Gone ? null : new LoadedMedia(media.Item, image ?? media.Image);
    }

    private async Task<BitmapSource?> DecodeAsync(Round round, MediaItem item, CascadeTile tile)
    {
        try
        {
            DpiScale dpi = VisualTreeHelper.GetDpi(_canvas!);
            return await _services!.Loader.LoadAsync(item,
                Math.Max(1, (int)Math.Ceiling(tile.Rect.Width * dpi.DpiScaleX)),
                Math.Max(1, (int)Math.Ceiling(tile.Rect.Height * dpi.DpiScaleY)), round.Cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            return null; // the round is gone
        }
        catch (Exception ex)
        {
            Log.Warn($"Loading a photo for the cascade failed: {ex.Message}");
            return null;
        }
    }

    /// <summary>Puts the new tiles in place and fades the old photo out over them. False if none has a photo.</summary>
    private bool Split(Round round, Step step)
    {
        CascadeTile parent = step.Split.Parent;
        LoadedMedia?[] photos = step.Photos.Select(p => Shown(round, p.Result)).ToArray();
        if (photos.All(p => p is null))
            return false;

        if (round.Tiles.Remove(parent, out Tile? old))
        {
            // One couldn't be loaded: the old photo stays in that part.
            int missing = Array.IndexOf(photos, null);
            if (missing >= 0 && old.Media is { } keep && !photos.Any(p => Same(keep, p)))
                photos[missing] = keep;
            if (old.Media is { } media && photos.Any(p => Same(media, p)))
            {
                Retire(old);      // its video moves to one of the new tiles,
                old.Media = null; // and so does its claim on the item
            }
        }
        for (int i = 0; i < photos.Length; i++)
            AddTile(round, step.Split.Children[i], photos[i]);
        if (old is not null)
            FadeOut(round, old);
        return true;

        static bool Same(LoadedMedia a, LoadedMedia? b) => b is not null && MediaItem.SamePath(a.Item, b.Item);
    }

    /// <summary>The old photo (a video plays on) fades away on top of the two new ones.</summary>
    private void FadeOut(Round round, Tile old)
    {
        round.Fading.Add(old);
        old.Host.IsHitTestVisible = false;
        Panel.SetZIndex(old.Host, 1);
        var fade = new DoubleAnimation(0, SplitDuration) { EasingFunction = Ease };
        fade.Completed += (_, _) =>
        {
            round.Layer.Children.Remove(old.Host);
            if (round.Fading.Remove(old))
                Drop(old);
        };
        old.Host.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    private void Retire(Tile tile)
    {
        _services!.Videos.Release(tile.Video);
        tile.Video = null;
    }

    /// <summary>Stops the tile's video and gives its item back.</summary>
    private void Drop(Tile tile)
    {
        Retire(tile);
        if (tile.Media is { } media)
            _services!.Picker.Release(media.Item);
        tile.Media = null;
    }

    /// <summary>Null for an item that was hidden after it was loaded.</summary>
    private static LoadedMedia? Shown(Round round, LoadedMedia? media) =>
        media is null || round.Hidden.Contains(media.Item.Path) ? null : media;

    private void AddTile(Round round, CascadeTile place, LoadedMedia? media)
    {
        TileRect r = place.Rect;
        var host = new Grid { Width = r.Width, Height = r.Height, ClipToBounds = true };
        Canvas.SetLeft(host, r.X);
        Canvas.SetTop(host, r.Y);
        round.Layer.Children.Add(host);
        var tile = new Tile(host);
        round.Tiles[place] = tile;
        if (media is not null)
            SetMedia(round, tile, place, media);
    }

    private void SetMedia(Round round, Tile tile, CascadeTile place, LoadedMedia media)
    {
        double width = place.Rect.Width, height = place.Rect.Height;
        Grid photo;
        Grid content = place.Card == CascadeCard.None
            ? photo = Picture(width)
            : TileVisual.CreateWithCard(
                (w, h) => place.Card == CascadeCard.Clock ? TextCards.Clock(w, h, _services!) : PlaceCard(round, w, h),
                cardFirst: _random.Next(2) == 0, maxShare: 0.4, width, height, _gap, Picture, out photo);
        tile.Media = media;
        tile.Photo = photo;
        tile.Host.Children.Insert(0, content);
        if (media.Item.Kind == MediaKind.Video && place.Level <= VideoLevels)
            tile.Video = _services!.Videos.Show(media.Item, photo);

        Grid Picture(double w) => moments
            ? TileVisual.Create(media.Image, w, height)
            : TileVisual.Create(media.Item, media.Image, w, height, _services!);
    }

    private FrameworkElement PlaceCard(Round round, double width, double height)
    {
        string? place = round.All.Select(i => _services!.Places.Find(i)).FirstOrDefault(p => !string.IsNullOrEmpty(p));
        return TextCards.Place(place, round.All, width, height, _services!);
    }

    private void Swap(Round round)
    {
        Round? old = _round;
        _round = round;
        _canvas!.Children.Add(round.Layer);
        round.Layer.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, FadeDuration) { EasingFunction = Ease });
        if (old is null)
            return;

        _leaving.Add(old);
        foreach (Tile tile in old.Tiles.Values)
            Retire(tile); // the pictures fade out with the layer
        var fade = new DoubleAnimation(0, FadeDuration) { EasingFunction = Ease };
        fade.Completed += (_, _) =>
        {
            if (!_leaving.Remove(old))
                return;
            Abandon(old);
            _canvas?.Children.Remove(old.Layer);
        };
        old.Layer.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    /// <summary>Gives back everything a round holds: on screen, loaded ahead, and the rest of its moment.</summary>
    private void Abandon(Round round)
    {
        if (round.Gone)
            return;
        round.Gone = true;
        round.Cancellation.Cancel();
        foreach (Tile tile in round.Tiles.Values.Concat(round.Fading))
            Drop(tile);
        foreach (Step step in round.Steps)
        {
            foreach (Task<LoadedMedia?> load in step.Photos)
            {
                if (load.IsCompletedSuccessfully && load.Result is { } media)
                    _services!.Picker.Release(media.Item);
            }
        }
        foreach (MediaItem item in round.Items)
            _services!.Picker.Release(item);
        round.Tiles.Clear();
        round.Fading.Clear();
        round.Steps.Clear();
        round.Items.Clear();
    }

    public IReadOnlyList<SelectableTile> GetSelectableTiles() =>
        _round?.Tiles.Values.Where(t => t.Media is not null).Select(t => new SelectableTile(t.Media!.Item, t.Photo!)).ToList()
        ?? (IReadOnlyList<SelectableTile>)Array.Empty<SelectableTile>();

    /// <summary>Fades the photo out, then fills its place with another (even while paused).</summary>
    public void RemoveItem(MediaItem item)
    {
        if (_round is not { } round)
            return;
        round.Hidden.Add(item.Path);
        (CascadeTile place, Tile? tile) = round.Tiles.FirstOrDefault(t => t.Value.Media is { } m && MediaItem.SamePath(m.Item, item));
        if (tile is null)
            return;
        Drop(tile);
        UIElement content = tile.Host.Children[0];
        var fade = new DoubleAnimation(0, new Duration(TimeSpan.FromMilliseconds(800)));
        fade.Completed += (_, _) => tile.Host.Children.Remove(content);
        content.BeginAnimation(UIElement.OpacityProperty, fade);
        _ = RefillAsync(round, place, tile);
    }

    private async Task RefillAsync(Round round, CascadeTile place, Tile tile)
    {
        try
        {
            if (await LoadNextAsync(round, place) is not { } media)
                return;
            if (round.Gone || round.Tiles.GetValueOrDefault(place) != tile)
                _services!.Picker.Release(media.Item); // it split, or the round ended, meanwhile
            else
                SetMedia(round, tile, place, media);
        }
        catch (Exception ex)
        {
            Log.Error("Replacing a hidden photo failed.", ex);
        }
    }

    public void Stop()
    {
        if (_stopped)
            return;
        _stopped = true;
        _timer.Stop();
        if (_round is not null)
            Abandon(_round);
        foreach (Round round in _leaving)
            Abandon(round);
        _round = null;
        _leaving.Clear();
        foreach (MediaItem item in _spares)
            _services?.Picker.Release(item);
        _spares.Clear();
        if (_canvas is not null)
        {
            _canvas.Children.Clear();
            _canvas.Background = null;
        }
    }

    public void Dispose() => Stop();

    private sealed record Step(CascadeSplit Split, Task<LoadedMedia?>[] Photos);

    private sealed class Round(CascadeRound model, Canvas layer, List<MediaItem> items)
    {
        /// <summary>Runs ahead of the screen by the planned <see cref="Steps"/>.</summary>
        public CascadeRound Model { get; } = model;
        public Canvas Layer { get; } = layer;

        /// <summary>The moment's claimed items not used yet.</summary>
        public List<MediaItem> Items { get; } = items;

        /// <summary>All of the moment's items, for the place card.</summary>
        public IReadOnlyList<MediaItem> All { get; } = items.ToArray();
        public Queue<Step> Steps { get; } = new();
        public Dictionary<CascadeTile, Task<LoadedMedia?>> Media { get; } = new();
        public Dictionary<CascadeTile, Tile> Tiles { get; } = new();

        /// <summary>Tiles that have split and are still fading out.</summary>
        public List<Tile> Fading { get; } = new();
        public HashSet<string> Hidden { get; } = new(StringComparer.OrdinalIgnoreCase);
        public CancellationTokenSource Cancellation { get; } = new();
        public bool Done { get; set; }
        public bool Gone { get; set; }
    }

    private sealed class Tile(Grid host)
    {
        public Grid Host { get; } = host;
        public Grid? Photo { get; set; }
        public LoadedMedia? Media { get; set; }
        public VideoTile? Video { get; set; }
    }
}
