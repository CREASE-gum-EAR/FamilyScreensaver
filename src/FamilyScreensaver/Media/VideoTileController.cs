using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using FamilyScreensaver.Core.Diagnostics;
using FamilyScreensaver.Core.Media;
using FamilyScreensaver.Core.Settings;

namespace FamilyScreensaver.Media;

/// <summary>
/// One video on screen. Its poster frame is the layout's own image; while it plays, a
/// <see cref="MediaElement"/> sits on top of the poster in <see cref="Host"/>.
/// </summary>
internal sealed class VideoTile
{
    internal VideoTile(MediaItem item, Panel host)
    {
        Item = item;
        Host = host;
    }

    public MediaItem Item { get; }

    public Panel Host { get; }

    /// <summary>True while the video is playing (or opening).</summary>
    public bool IsPlaying => Player is not null && !Ended;

    internal MediaElement? Player { get; set; }
    internal double? ClipStart { get; set; }
    internal double ActiveSeconds { get; set; }
    internal bool Opened { get; set; }

    /// <summary>Stopped for good (it failed, or wouldn't start); the tile shows its poster.</summary>
    internal bool Ended { get; set; }

    internal bool Released { get; set; }
}

/// <summary>
/// Plays video tiles muted for as long as they're on screen: each starts at a spread-out point in the
/// video and loops back to the beginning when it reaches the end. <c>MaxConcurrentVideos</c> can cap
/// how many play at once across all monitors (by default there's no cap); over the cap, a tile shows its
/// poster frame until another video leaves the screen. Players are closed and removed as soon as their
/// tile goes, so decoders and their memory don't pile up.
/// <para>
/// Owns audio focus: at most one tile ever has sound (<see cref="AudioTile"/>). A tile with sound
/// keeps playing while everything else is paused, and goes quiet once it has played to the end.
/// UI thread only.
/// </para>
/// </summary>
internal sealed class VideoTileController : IDisposable
{
    private static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(250);
    private static readonly Duration FadeInDuration = new(TimeSpan.FromMilliseconds(500));
    private static readonly Duration FadeOutDuration = new(TimeSpan.FromMilliseconds(700));

    /// <summary>How long a video may take to open (over the network, say) before it's given up on.</summary>
    private const double StallAllowanceSeconds = 20;

    /// <summary>A random start point leaves at least this much of the video before it loops.</summary>
    private const double MinSecondsBeforeLoop = 10;

    private readonly MediaPicker _picker;
    private readonly VideoSlots<VideoTile> _slots;
    private readonly List<VideoTile> _active = new();
    private readonly List<VideoTile> _shown = new();
    private readonly DispatcherTimer _timer;
    private bool _paused;
    private bool _disposed;
    private int _failedCount;

    public VideoTileController(MediaPicker picker, AppSettings settings)
    {
        _picker = picker;
        _slots = new VideoSlots<VideoTile>(settings.MaxConcurrentVideos);
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TickInterval };
        _timer.Tick += OnTick;
    }

    /// <summary>Videos that couldn't be played this session.</summary>
    public int FailedCount => _failedCount;

    public int PlayingCount => _slots.PlayingCount;

    /// <summary>The one tile playing with sound, if any.</summary>
    public VideoTile? AudioTile { get; private set; }

    /// <summary>Raised when <see cref="AudioTile"/> changes.</summary>
    public event EventHandler? AudioChanged;

    /// <summary>
    /// A video tile is on screen with its poster in <paramref name="host"/>: play it now if a slot is
    /// free, otherwise when one frees up. Call <see cref="Release"/> when the tile leaves the screen.
    /// </summary>
    public VideoTile Show(MediaItem item, Panel host)
    {
        var tile = new VideoTile(item, host);
        _shown.Add(tile);
        if (!_disposed && _slots.Request(tile))
            StartClip(tile);
        return tile;
    }

    /// <summary>The on-screen tile showing <paramref name="item"/>, if any.</summary>
    public VideoTile? Find(MediaItem item)
    {
        foreach (VideoTile tile in _shown)
        {
            if (string.Equals(tile.Item.Path, item.Path, StringComparison.OrdinalIgnoreCase))
                return tile;
        }
        return null;
    }

    /// <summary>The tile is leaving the screen: stop it at once and free its slot.</summary>
    public void Release(VideoTile? tile)
    {
        if (tile is null || tile.Released)
            return;
        tile.Released = true;
        _shown.Remove(tile);
        ClearAudioIf(tile);
        RemovePlayer(tile, fade: false);
        FreeSlot(tile);
    }

    /// <summary>
    /// Turns sound on for <paramref name="tile"/> (muting any other) or off if it already has it.
    /// A tile given sound plays to the end of its video, starting now if it wasn't playing.
    /// Returns whether the tile now has sound.
    /// </summary>
    public bool ToggleAudio(VideoTile tile)
    {
        if (tile.Released || _disposed)
            return false;

        if (AudioTile == tile)
        {
            Mute(tile);
            AudioTile = null;
            if (_paused)
                tile.Player?.Pause();
            AudioChanged?.Invoke(this, EventArgs.Empty);
            return false;
        }

        if (AudioTile is { } previous)
        {
            Mute(previous);
            if (_paused)
                previous.Player?.Pause();
        }

        AudioTile = tile;
        if (tile.IsPlaying)
        {
            tile.Player!.IsMuted = false;
            tile.Player.Volume = 1;
            tile.Player.Play();
        }
        else
        {
            // Waiting for a slot (or it failed earlier): start it now, ahead of the queue.
            RemovePlayer(tile, fade: false);
            tile.Ended = false;
            tile.Opened = false;
            tile.ActiveSeconds = 0;
            _slots.ForceStart(tile);
            StartClip(tile);
        }
        AudioChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>
    /// Another view (full screen) is taking over <paramref name="item"/>: silence and pause its tile.
    /// Returns where the tile's video was, so the other view can carry on from there.
    /// </summary>
    public TimeSpan? Suspend(MediaItem item)
    {
        if (Find(item) is not { } tile)
            return null;
        ClearAudioIf(tile);
        if (!tile.IsPlaying || tile.Player is null)
            return null;
        Mute(tile);
        tile.Player.Pause();
        return tile.Opened ? tile.Player.Position : null;
    }

    /// <summary>Freezes every clip except the one with sound.</summary>
    public void Pause()
    {
        _paused = true;
        foreach (VideoTile tile in _active)
        {
            if (tile != AudioTile)
                tile.Player?.Pause();
        }
    }

    public void Resume()
    {
        _paused = false;
        if (_resting)
            return;
        foreach (VideoTile tile in _active)
            tile.Player?.Play();
    }

    private bool _resting;

    /// <summary>Every clip is frozen so the display can turn off (see <see cref="Rest"/>).</summary>
    public bool IsResting => _resting;

    /// <summary>
    /// <paramref name="rest"/> true: freeze every clip, so Windows' video player stops keeping the display
    /// and computer awake and the power plan's timers can turn the monitor off. False: carry on as before.
    /// </summary>
    public void Rest(bool rest)
    {
        if (_resting == rest || _disposed)
            return;
        _resting = rest;
        foreach (VideoTile tile in _active)
        {
            if (tile.Player is not { } player || tile.Ended)
                continue;
            if (rest)
                player.Pause();
            else if (!_paused || tile == AudioTile)
                player.Play();
        }
    }

    private static void Mute(VideoTile tile)
    {
        if (tile.Player is null)
            return;
        tile.Player.IsMuted = true;
        tile.Player.Volume = 0;
    }

    private void ClearAudioIf(VideoTile tile)
    {
        if (AudioTile != tile)
            return;
        AudioTile = null;
        AudioChanged?.Invoke(this, EventArgs.Empty);
    }

    private void StartClip(VideoTile tile)
    {
        double start = tile.ClipStart ??= _picker.ChooseClipStart(tile.Item.DurationSeconds, MinSecondsBeforeLoop);
        bool withSound = AudioTile == tile;

        var player = new MediaElement
        {
            LoadedBehavior = MediaState.Manual,
            UnloadedBehavior = MediaState.Manual,
            IsMuted = !withSound,
            Volume = withSound ? 1 : 0,
            Stretch = Stretch.UniformToFill,
            Opacity = 0, // the poster shows until the first frame at the start offset is ready
            IsHitTestVisible = false,
        };
        RenderOptions.SetBitmapScalingMode(player, BitmapScalingMode.HighQuality);
        tile.Player = player;
        tile.Host.Children.Add(player);

        player.MediaOpened += (_, _) => OnOpened(tile, player, start);
        player.MediaEnded += (_, _) => Loop(tile, player);
        player.MediaFailed += (_, e) =>
        {
            _failedCount++;
            Log.Warn($"Could not play '{tile.Item.Path}': {e.ErrorException?.Message ?? "unknown error"}");
            _picker.MarkUnavailable(tile.Item);
            EndClip(tile);
        };

        _active.Add(tile);
        if (!_timer.IsEnabled)
            _timer.Start();

        try
        {
            player.Source = new Uri(tile.Item.Path, UriKind.Absolute);
            player.Play();
            if ((_paused && !withSound) || _resting)
                player.Pause();
        }
        catch (Exception ex)
        {
            _failedCount++;
            Log.Warn($"Could not play '{tile.Item.Path}': {ex.GetType().Name}: {ex.Message}");
            _picker.MarkUnavailable(tile.Item);
            EndClip(tile);
        }
    }

    private void OnOpened(VideoTile tile, MediaElement player, double start)
    {
        if (tile.Player != player || tile.Ended)
            return;
        tile.Opened = true;

        FixRotation(player, tile.Item);

        if (start > 0)
            player.Position = TimeSpan.FromSeconds(start);

        // A short delay lets the seek land, so the jump from poster to video is one smooth fade.
        var fade = new DoubleAnimation(1, FadeInDuration) { BeginTime = TimeSpan.FromMilliseconds(250) };
        player.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    /// <summary>
    /// Some files store a rotation flag that the decoder doesn't apply. If the frames come out landscape
    /// for a video the metadata says is sideways, turn the player to match. Call once the media is open.
    /// </summary>
    internal static void FixRotation(MediaElement player, MediaItem item)
    {
        if (item.IsRotated90 && player.NaturalVideoWidth > player.NaturalVideoHeight)
            player.LayoutTransform = new RotateTransform(item.Orientation is 5 or 6 ? 90 : 270);
    }

    private void OnTick(object? sender, EventArgs e)
    {
        for (int i = _active.Count - 1; i >= 0; i--)
        {
            if (i >= _active.Count)
                continue; // the list shrank while ending a clip
            VideoTile tile = _active[i];
            if (tile.Player is null || tile.Ended || _resting || (_paused && tile != AudioTile))
                continue;

            // A video that never opens (unreachable, or a codec that hangs) is given up on.
            tile.ActiveSeconds += TickInterval.TotalSeconds;
            if (!tile.Opened && tile.ActiveSeconds > StallAllowanceSeconds)
            {
                Log.Warn($"Video took too long to open; showing its still frame instead: '{tile.Item.Path}'.");
                EndClip(tile);
            }
        }
    }

    /// <summary>
    /// The video reached its end: start again from the beginning, so it plays for as long as it's on
    /// screen. One that had sound has now been heard all the way through, so it carries on muted.
    /// </summary>
    private void Loop(VideoTile tile, MediaElement player)
    {
        if (tile.Player != player || tile.Ended)
            return;
        if (AudioTile == tile)
        {
            Mute(tile);
            ClearAudioIf(tile);
            if (_paused)
            {
                player.Pause();
                player.Position = TimeSpan.Zero;
                return;
            }
        }
        player.Position = TimeSpan.Zero;
        player.Play();
    }

    /// <summary>The video failed; the tile stays on screen showing its poster.</summary>
    private void EndClip(VideoTile tile)
    {
        if (tile.Ended)
            return;
        tile.Ended = true;
        ClearAudioIf(tile);
        RemovePlayer(tile, fade: true);
        FreeSlot(tile);
    }

    private void FreeSlot(VideoTile tile)
    {
        VideoTile? next = _slots.Finish(tile);
        if (next is not null && !_disposed)
            StartClip(next);
    }

    private void RemovePlayer(VideoTile tile, bool fade)
    {
        _active.Remove(tile);
        if (_active.Count == 0)
            _timer.Stop();

        MediaElement? player = tile.Player;
        tile.Player = null;
        if (player is null)
            return;

        // Stop decoding right away; with a fade, the last frame stays visible as it fades to the poster.
        player.Pause();
        if (!fade)
        {
            Close(tile.Host, player);
            return;
        }

        var fadeOut = new DoubleAnimation(0, FadeOutDuration);
        fadeOut.Completed += (_, _) => Close(tile.Host, player);
        player.BeginAnimation(UIElement.OpacityProperty, fadeOut);
    }

    private static void Close(Panel host, MediaElement player)
    {
        player.BeginAnimation(UIElement.OpacityProperty, null);
        try
        {
            player.Stop();
            player.Close();
            player.Source = null;
        }
        catch (Exception ex)
        {
            Log.Warn($"Closing a video player failed: {ex.Message}");
        }
        host.Children.Remove(player);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _timer.Stop();
        foreach (VideoTile tile in _shown.ToArray())
            Release(tile);
        _slots.Clear();
    }
}
