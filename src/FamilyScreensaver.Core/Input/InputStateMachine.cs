namespace FamilyScreensaver.Core.Input;

public enum SaverKey
{
    Escape,
    Space,
    Left,
    Right,
    Up,
    Down,
    Enter,
    /// <summary>M</summary>
    Mute,
    /// <summary>F</summary>
    FullScreen,
    /// <summary>S</summary>
    Favorite,
    /// <summary>O</summary>
    OnThisDay,
    /// <summary>H</summary>
    Hide,
    /// <summary>Q</summary>
    KeepAwake,
    /// <summary>? or F1</summary>
    Help,
    /// <summary>[ or ,</summary>
    Rewind,
    /// <summary>] or .</summary>
    Forward,
    /// <summary>L</summary>
    Location,
    /// <summary>G</summary>
    AroundHere,
    /// <summary>D</summary>
    DisplayStyle,
    /// <summary>P</summary>
    PlayPause,
    /// <summary>N</summary>
    FlipLocation,
    /// <summary>C</summary>
    Settings,
    /// <summary>K</summary>
    Calendar,
    Other,
}

/// <summary>What an interactive-mode key asks the app to do.</summary>
public enum SaverCommand
{
    None,
    SelectLeft,
    SelectRight,
    SelectUp,
    SelectDown,
    ToggleMute,
    ToggleFullScreen,
    ToggleFavorite,
    ToggleOnThisDay,
    Hide,
    KeepAwake,
    ToggleHelp,
    Rewind,
    Forward,

    /// <summary>Everything → near home → around each saved place → everything.</summary>
    CycleLocation,

    /// <summary>The cluster of items taken around where and when the selected item was (again: back to everything).</summary>
    AroundHere,

    /// <summary>N: flip the current place (near home ↔ away from home, around X ↔ not around X).</summary>
    FlipLocation,

    /// <summary>C: close the screensaver and open its Settings.</summary>
    OpenSettings,

    /// <summary>Wall → Mosaic → Photo stacks → Time &amp; Place Moments → the two Splitting Cascades → Wall, for this session only.</summary>
    NextStyle,

    /// <summary>Play or pause the full-screen video.</summary>
    PlayPause,

    /// <summary>K: show the family calendar, or go back to the photos.</summary>
    ToggleCalendar,
}

public enum SaverMode
{
    /// <summary>Animating, cursor hidden.</summary>
    Normal,

    /// <summary>Animation paused, cursor visible, controls shown.</summary>
    Interactive,
}

/// <summary>
/// UI-free input rules for full-screen mode. The caller feeds input events with a timestamp, calls
/// <see cref="Tick"/> periodically, and reads the public state afterwards.
/// <list type="bullet">
/// <item>The only way to exit is Esc pressed twice within <c>escapeWindow</c>.</item>
/// <item>Any other key, a click, or moving the mouse beyond the threshold (the first move event is
/// ignored and sets the origin) enters interactive mode and shows the exit hint.</item>
/// <item>Space toggles interactive mode.</item>
/// <item>In interactive mode, keys map to <see cref="SaverCommand"/>s for the app to carry out.</item>
/// <item>Interactive mode returns to normal after <c>interactiveTimeout</c> without input, unless
/// <see cref="HoldInteractive"/> is set.</item>
/// </list>
/// </summary>
public sealed class InputStateMachine
{
    public static readonly TimeSpan DefaultEscapeWindow = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan DefaultExitHintDuration = TimeSpan.FromSeconds(4);
    public const double DefaultMoveThreshold = 10;

    private readonly TimeSpan _interactiveTimeout;
    private readonly TimeSpan _escapeWindow;
    private readonly TimeSpan _exitHintDuration;
    private readonly double _moveThresholdSquared;

    private bool _hasMouseOrigin;
    private double _originX;
    private double _originY;
    private DateTime _escapeArmedUntil = DateTime.MinValue;
    private DateTime _exitHintUntil = DateTime.MinValue;
    private DateTime _lastInteractiveInput = DateTime.MinValue;
    private DateTime _ignoreMouseUntil = DateTime.MinValue;

    public InputStateMachine(
        TimeSpan interactiveTimeout,
        TimeSpan? escapeWindow = null,
        TimeSpan? exitHintDuration = null,
        double moveThreshold = DefaultMoveThreshold)
    {
        if (interactiveTimeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(interactiveTimeout));
        if (moveThreshold < 0)
            throw new ArgumentOutOfRangeException(nameof(moveThreshold));

        _interactiveTimeout = interactiveTimeout;
        _escapeWindow = escapeWindow ?? DefaultEscapeWindow;
        _exitHintDuration = exitHintDuration ?? DefaultExitHintDuration;
        _moveThresholdSquared = moveThreshold * moveThreshold;
    }

    /// <summary>
    /// Treats mouse movement before <paramref name="until"/> as settling, not input: the last position
    /// seen becomes the origin for the movement threshold. Keys and clicks still count.
    /// </summary>
    public void IgnoreMouseMovementUntil(DateTime until) => _ignoreMouseUntil = until;

    public SaverMode Mode { get; private set; } = SaverMode.Normal;

    /// <summary>Set once Esc has been pressed twice; all later input is ignored.</summary>
    public bool ExitRequested { get; private set; }

    /// <summary>Esc was pressed once; another press within the window exits.</summary>
    public bool IsEscapeArmed { get; private set; }

    /// <summary>Whether the "press Esc twice to exit" hint should be on screen.</summary>
    public bool IsExitHintVisible { get; private set; }

    /// <summary>
    /// While true, interactive mode doesn't time out (e.g. something is full screen or a video has
    /// sound). The timeout counts from the last input once this is cleared.
    /// </summary>
    public bool HoldInteractive { get; set; }

    /// <summary>
    /// Handles a key press. Returns the command to carry out, if any. In normal mode a key only brings
    /// up interactive mode (so a stray key never hides a photo), except the arrow keys, which also
    /// select a tile straight away, and K, which also shows the calendar.
    /// </summary>
    public SaverCommand OnKey(SaverKey key, DateTime now)
    {
        if (ExitRequested)
            return SaverCommand.None;
        Expire(now);

        if (key == SaverKey.Escape)
        {
            if (IsEscapeArmed)
            {
                IsEscapeArmed = false;
                ExitRequested = true;
                return SaverCommand.None;
            }

            IsEscapeArmed = true;
            _escapeArmedUntil = now + _escapeWindow;
            ShowExitHint(now, _escapeWindow > _exitHintDuration ? _escapeWindow : _exitHintDuration);
            _lastInteractiveInput = now;
            return SaverCommand.None;
        }

        // Escapes must be consecutive.
        IsEscapeArmed = false;

        if (Mode == SaverMode.Normal)
        {
            EnterInteractive(now);
            return IsArrow(key) || key == SaverKey.Calendar ? CommandFor(key) : SaverCommand.None;
        }

        _lastInteractiveInput = now;
        if (key == SaverKey.Space)
        {
            LeaveInteractive();
            return SaverCommand.None;
        }
        return CommandFor(key);
    }

    private static bool IsArrow(SaverKey key) => key is SaverKey.Left or SaverKey.Right or SaverKey.Up or SaverKey.Down;

    private static SaverCommand CommandFor(SaverKey key) => key switch
    {
        SaverKey.Left => SaverCommand.SelectLeft,
        SaverKey.Right => SaverCommand.SelectRight,
        SaverKey.Up => SaverCommand.SelectUp,
        SaverKey.Down => SaverCommand.SelectDown,
        SaverKey.Enter or SaverKey.FullScreen => SaverCommand.ToggleFullScreen,
        SaverKey.Mute => SaverCommand.ToggleMute,
        SaverKey.Favorite => SaverCommand.ToggleFavorite,
        SaverKey.OnThisDay => SaverCommand.ToggleOnThisDay,
        SaverKey.Hide => SaverCommand.Hide,
        SaverKey.KeepAwake => SaverCommand.KeepAwake,
        SaverKey.Help => SaverCommand.ToggleHelp,
        SaverKey.Rewind => SaverCommand.Rewind,
        SaverKey.Forward => SaverCommand.Forward,
        SaverKey.Location => SaverCommand.CycleLocation,
        SaverKey.AroundHere => SaverCommand.AroundHere,
        SaverKey.FlipLocation => SaverCommand.FlipLocation,
        SaverKey.Settings => SaverCommand.OpenSettings,
        SaverKey.DisplayStyle => SaverCommand.NextStyle,
        SaverKey.PlayPause => SaverCommand.PlayPause,
        SaverKey.Calendar => SaverCommand.ToggleCalendar,
        _ => SaverCommand.None,
    };

    /// <summary>Mouse position in screen coordinates (any consistent unit, e.g. physical pixels).</summary>
    public void OnMouseMove(double x, double y, DateTime now)
    {
        if (ExitRequested)
            return;
        Expire(now);

        if (now < _ignoreMouseUntil)
        {
            // Settling period: windows are still appearing and moving under the cursor.
            _hasMouseOrigin = true;
            _originX = x;
            _originY = y;
            return;
        }

        if (!_hasMouseOrigin)
        {
            // The first move event arrives when the window appears even if the mouse never moved.
            _hasMouseOrigin = true;
            _originX = x;
            _originY = y;
            return;
        }

        if (Mode == SaverMode.Interactive)
        {
            _lastInteractiveInput = now;
            return;
        }

        double dx = x - _originX;
        double dy = y - _originY;
        if (dx * dx + dy * dy > _moveThresholdSquared)
            EnterInteractive(now);
    }

    /// <summary>A mouse button press or wheel turn.</summary>
    public void OnMouseButton(DateTime now)
    {
        if (ExitRequested)
            return;
        Expire(now);

        if (Mode == SaverMode.Normal)
            EnterInteractive(now);
        else
            _lastInteractiveInput = now;
    }

    public void Tick(DateTime now)
    {
        if (ExitRequested)
            return;
        Expire(now);

        if (Mode != SaverMode.Interactive)
            return;
        if (HoldInteractive)
            _lastInteractiveInput = now; // the timeout starts once the hold ends
        else if (now - _lastInteractiveInput >= _interactiveTimeout)
            LeaveInteractive();
    }

    private void EnterInteractive(DateTime now)
    {
        Mode = SaverMode.Interactive;
        _lastInteractiveInput = now;
        ShowExitHint(now, _exitHintDuration);
    }

    private void LeaveInteractive()
    {
        Mode = SaverMode.Normal;
        // Require a fresh threshold-crossing move (and ignore the next move event) before re-entering.
        _hasMouseOrigin = false;
    }

    private void ShowExitHint(DateTime now, TimeSpan duration)
    {
        DateTime until = now + duration;
        if (until > _exitHintUntil)
            _exitHintUntil = until;
        IsExitHintVisible = true;
    }

    private void Expire(DateTime now)
    {
        if (IsEscapeArmed && now >= _escapeArmedUntil)
            IsEscapeArmed = false;
        IsExitHintVisible = now < _exitHintUntil;
    }
}
