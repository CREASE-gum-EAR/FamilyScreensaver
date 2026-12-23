using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using FamilyScreensaver.Core.Diagnostics;
using FamilyScreensaver.Core.Media;
using FamilyScreensaver.Media;
using FamilyScreensaver.Windows;

namespace FamilyScreensaver.Interactive;

/// <summary>
/// Shows one photo or video filling a monitor (the F key). Photos are decoded at the screen's
/// resolution; videos play from where their tile was, with sound (M turns it off), looping until closed.
/// One per window. UI thread only.
/// </summary>
internal sealed class FullScreenViewer : IVideoControlsTarget
{
    private static readonly Duration FadeDuration = new(TimeSpan.FromMilliseconds(350));

    private readonly SaverWindow _window;
    private readonly ImageLoader _loader;
    private readonly VideoTileController _videos;
    private CancellationTokenSource? _loading;
    private MediaElement? _player;
    private VideoControls? _controls;
    private bool _playing;
    private Image? _image;

    public FullScreenViewer(SaverWindow window, ImageLoader loader, VideoTileController videos)
    {
        _window = window;
        _loader = loader;
        _videos = videos;
    }

    public MediaItem? Item { get; private set; }

    public bool IsOpen => Item is not null;

    /// <summary>A video is open and hasn't reached its end.</summary>
    public bool IsVideoPlaying { get; private set; }

    public bool HasSound => _player is { IsMuted: false };

    /// <summary>Raised when the video ends or its sound changes.</summary>
    public event EventHandler? StateChanged;

    /// <summary>The control bar's sound button was clicked (handled like M, so only one video has sound).</summary>
    public event EventHandler? SoundRequested;

    /// <summary>A video is open and playing (not paused, not finished).</summary>
    public bool IsPlaying => _player is not null && _playing;

    /// <summary>Plays or pauses the open video (if it failed and stopped, tries again from the start).</summary>
    public void TogglePlay()
    {
        if (_player is not { } player)
            return;
        if (_playing)
        {
            player.Pause();
            _playing = false;
        }
        else
        {
            if (!IsVideoPlaying)
            {
                // Finished: start over.
                player.Position = TimeSpan.Zero;
                IsVideoPlaying = true;
                StateChanged?.Invoke(this, EventArgs.Empty);
            }
            player.Play();
            _playing = true;
        }
        _controls?.Refresh();
    }

    /// <summary>
    /// True: freeze the video so the display can turn off, remembering whether it was playing. False: carry on.
    /// </summary>
    public void Rest(bool rest)
    {
        if (_player is not { } player || !_playing)
            return;
        if (rest)
            player.Pause();
        else
            player.Play();
    }

    /// <summary>Jumps the open video to <paramref name="position"/> (kept inside the video).</summary>
    public void SeekTo(TimeSpan position)
    {
        if (_player is not { } player)
            return;
        TimeSpan end = player.NaturalDuration.HasTimeSpan ? player.NaturalDuration.TimeSpan : TimeSpan.MaxValue;
        if (position < TimeSpan.Zero)
            position = TimeSpan.Zero;
        if (position >= end)
            position = end - TimeSpan.FromMilliseconds(100);
        if (!IsVideoPlaying)
        {
            // Finished: the player ignores seeks until it's restarted. Restart it paused, then seek;
            // it's open and unfinished again (and stays paused).
            player.Stop();
            player.Play();
            player.Pause();
            IsVideoPlaying = true;
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
        player.Position = position;
        _controls?.Refresh();
    }

    /// <summary>Jumps the open video back (negative) or ahead.</summary>
    public void SeekBy(TimeSpan delta)
    {
        if (_player is { } player)
            SeekTo(player.Position + delta);
    }

    public bool HasVideo => _player is not null;

    void IVideoControlsTarget.ToggleSoundFromControls() => SoundRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>
    /// Opens <paramref name="item"/>, replacing what's open. <paramref name="placeholder"/> (the tile's
    /// smaller image) shows at once while the full-size version loads.
    /// </summary>
    public void Show(MediaItem item, BitmapSource? placeholder)
    {
        bool wasOpen = IsOpen;
        ClearContent();
        Item = item;

        Grid layer = _window.FullScreenArea;
        _image = new Image { Source = placeholder, Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);
        layer.Children.Add(_image);
        _window.SetFullScreen(true);
        if (!wasOpen)
        {
            layer.Opacity = 0;
            layer.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, FadeDuration));
        }

        if (item.Kind == MediaKind.Video)
            StartVideo(item);
        _ = LoadFullSizeAsync(item);
    }

    /// <summary>Turns the open video's sound on or off. Returns whether it now has sound.</summary>
    public bool ToggleSound()
    {
        if (_player is null)
            return false;
        bool sound = _player.IsMuted;
        _player.IsMuted = !sound;
        _player.Volume = sound ? 1 : 0;
        _controls?.Refresh();
        StateChanged?.Invoke(this, EventArgs.Empty);
        return sound;
    }

    public void Close()
    {
        if (!IsOpen)
            return;
        ClearContent();
        Item = null;
        _window.SetFullScreen(false);
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void StartVideo(MediaItem item)
    {
        TimeSpan? from = _videos.Suspend(item);
        var player = new MediaElement
        {
            LoadedBehavior = MediaState.Manual,
            UnloadedBehavior = MediaState.Manual,
            // Opening a video full screen means you want to watch it: sound on (the controller silences
            // every other video first), and it loops until closed.
            IsMuted = false,
            Volume = 1,
            Stretch = Stretch.Uniform,
            Opacity = 0,
        };
        RenderOptions.SetBitmapScalingMode(player, BitmapScalingMode.HighQuality);
        _player = player;
        IsVideoPlaying = true;
        _playing = true;
        _window.FullScreenArea.Children.Add(player);
        _controls = new VideoControls(_window, player, this);

        player.MediaOpened += (_, _) =>
        {
            if (_player != player)
                return;
            VideoTileController.FixRotation(player, item);
            if (from is { } position && position > TimeSpan.Zero)
                player.Position = position;
            player.BeginAnimation(UIElement.OpacityProperty,
                new DoubleAnimation(1, FadeDuration) { BeginTime = TimeSpan.FromMilliseconds(200) });
        };
        player.MediaEnded += (_, _) =>
        {
            if (_player != player)
                return;
            // Loop: back to the start, keeping the sound as it is.
            player.Position = TimeSpan.Zero;
            player.Play();
            _playing = true;
            _controls?.Refresh();
        };
        player.MediaFailed += (_, e) =>
        {
            Log.Warn($"Could not play '{item.Path}' full screen: {e.ErrorException?.Message ?? "unknown error"}");
            OnVideoEnded(player);
        };

        try
        {
            player.Source = new Uri(item.Path, UriKind.Absolute);
            player.Play();
        }
        catch (Exception ex)
        {
            Log.Warn($"Could not play '{item.Path}' full screen: {ex.GetType().Name}: {ex.Message}");
            OnVideoEnded(player);
        }
    }

    /// <summary>The video couldn't play: keep what's on screen, stop and go quiet.</summary>
    private void OnVideoEnded(MediaElement player)
    {
        if (_player != player)
            return;
        player.Pause();
        player.IsMuted = true;
        player.Volume = 0;
        IsVideoPlaying = false;
        _playing = false;
        _controls?.Refresh();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private async Task LoadFullSizeAsync(MediaItem item)
    {
        var loading = new CancellationTokenSource();
        _loading = loading;
        DpiScale dpi = VisualTreeHelper.GetDpi(_window);
        int width = (int)Math.Ceiling(_window.ActualWidth * dpi.DpiScaleX);
        int height = (int)Math.Ceiling(_window.ActualHeight * dpi.DpiScaleY);
        try
        {
            // Videos get a large poster frame: a backdrop until the player's first frame appears.
            BitmapSource? image = await _loader.LoadFitAsync(item, width, height, loading.Token);
            if (image is not null && !loading.IsCancellationRequested && _image is not null && Item == item)
                _image.Source = image;
        }
        catch (OperationCanceledException)
        {
            // Closed or moved on before it loaded.
        }
    }

    private void ClearContent()
    {
        _loading?.Cancel();
        _loading = null;
        _controls?.Dispose();
        _controls = null;
        _playing = false;
        if (_player is { } player)
        {
            _player = null;
            try
            {
                player.Stop();
                player.Close();
                player.Source = null;
            }
            catch (Exception ex)
            {
                Log.Warn($"Closing the full-screen player failed: {ex.Message}");
            }
        }
        IsVideoPlaying = false;
        _image = null;
        _window.FullScreenArea.Children.Clear();
    }
}
