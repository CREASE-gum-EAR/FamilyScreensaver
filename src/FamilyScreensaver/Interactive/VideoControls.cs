using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using FamilyScreensaver.Windows;

namespace FamilyScreensaver.Interactive;

/// <summary>
/// Connects a window's video control bar (play/pause, time, scrub bar, length, sound) to the full-screen
/// player. Dragging or clicking the scrub bar jumps there; the bar follows playback otherwise.
/// One per open full-screen video; <see cref="Dispose"/> unhooks it. UI thread only.
/// </summary>
internal sealed class VideoControls : IDisposable
{
    private const string PlayGlyph = "", PauseGlyph = "", SoundOnGlyph = "", SoundOffGlyph = "";
    private static readonly TimeSpan SeekEpsilon = TimeSpan.FromMilliseconds(250);

    private readonly SaverWindow _window;
    private readonly MediaElement _player;
    private readonly IVideoControlsTarget _target;
    private readonly DispatcherTimer _timer;
    private bool _updating;   // the timer is moving the slider, not the user
    private bool _dragging;
    private bool _wasPlayingBeforeDrag;

    public VideoControls(SaverWindow window, MediaElement player, IVideoControlsTarget target)
    {
        _window = window;
        _player = player;
        _target = target;

        _window.VideoPlay.Click += OnPlayClick;
        _window.VideoSound.Click += OnSoundClick;
        _window.VideoScrubBar.ValueChanged += OnSliderValueChanged;
        _window.VideoScrubBar.AddHandler(Thumb.DragStartedEvent, (DragStartedEventHandler)OnDragStarted);
        _window.VideoScrubBar.AddHandler(Thumb.DragCompletedEvent, (DragCompletedEventHandler)OnDragCompleted);

        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(200) };
        _timer.Tick += (_, _) => Refresh();
        _timer.Start();

        _window.VideoScrubBar.Value = 0;
        Refresh();
        _window.SetVideoControlsVisible(true);
    }

    /// <summary>Updates the buttons, times and scrub bar from the player.</summary>
    public void Refresh()
    {
        _window.VideoPlayIcon.Text = _target.IsPlaying ? PauseGlyph : PlayGlyph;
        _window.VideoSoundIcon.Text = _player.IsMuted ? SoundOffGlyph : SoundOnGlyph;

        if (!_player.NaturalDuration.HasTimeSpan)
            return;
        TimeSpan duration = _player.NaturalDuration.TimeSpan;
        _window.VideoDurationText.Text = Format(duration);
        if (_dragging)
            return;

        TimeSpan position = _player.Position;
        _window.VideoPositionText.Text = Format(position);
        _updating = true;
        _window.VideoScrubBar.Maximum = Math.Max(0.1, duration.TotalSeconds);
        _window.VideoScrubBar.Value = Math.Clamp(position.TotalSeconds, 0, duration.TotalSeconds);
        _updating = false;
    }

    private void OnPlayClick(object sender, RoutedEventArgs e) => _target.TogglePlay();

    private void OnSoundClick(object sender, RoutedEventArgs e) => _target.ToggleSoundFromControls();

    private void OnDragStarted(object sender, DragStartedEventArgs e)
    {
        // Pause while scrubbing so the picture follows the thumb; carry on afterwards if it was playing.
        _dragging = true;
        _wasPlayingBeforeDrag = _target.IsPlaying;
        if (_wasPlayingBeforeDrag)
            _player.Pause();
    }

    private void OnDragCompleted(object sender, DragCompletedEventArgs e)
    {
        _dragging = false;
        SeekTo(TimeSpan.FromSeconds(_window.VideoScrubBar.Value));
        if (_wasPlayingBeforeDrag)
            _player.Play();
        Refresh();
    }

    private void OnSliderValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updating)
            return;
        // A click on the bar (it jumps there) or a drag in progress (the picture follows the thumb).
        TimeSpan target = TimeSpan.FromSeconds(e.NewValue);
        _window.VideoPositionText.Text = Format(target);
        SeekTo(target);
    }

    private void SeekTo(TimeSpan position)
    {
        if ((_player.Position - position).Duration() > SeekEpsilon)
            _target.SeekTo(position);
    }

    private static string Format(TimeSpan t) =>
        t.TotalHours >= 1
            ? t.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture)
            : t.ToString(@"m\:ss", CultureInfo.InvariantCulture);

    public void Dispose()
    {
        _timer.Stop();
        _window.VideoPlay.Click -= OnPlayClick;
        _window.VideoSound.Click -= OnSoundClick;
        _window.VideoScrubBar.ValueChanged -= OnSliderValueChanged;
        _window.VideoScrubBar.RemoveHandler(Thumb.DragStartedEvent, (DragStartedEventHandler)OnDragStarted);
        _window.VideoScrubBar.RemoveHandler(Thumb.DragCompletedEvent, (DragCompletedEventHandler)OnDragCompleted);
        _window.SetVideoControlsVisible(false);
    }
}

/// <summary>What the control bar asks the full-screen viewer to do.</summary>
internal interface IVideoControlsTarget
{
    /// <summary>Playing, as opposed to paused or finished.</summary>
    bool IsPlaying { get; }

    void TogglePlay();

    void SeekTo(TimeSpan position);

    /// <summary>The sound button: goes through the same path as M, so only one video ever has sound.</summary>
    void ToggleSoundFromControls();
}
