using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using FamilyScreensaver.Core.Input;
using FamilyScreensaver.Interop;
using FamilyScreensaver.Windows;

namespace FamilyScreensaver.Input;

/// <summary>What every saver window should currently show.</summary>
internal readonly record struct OverlayState(SaverMode Mode, bool ExitHintVisible, bool EscapeArmed);

internal enum PointerAction
{
    Move,
    Click,
    DoubleClick,
    Wheel,
}

/// <summary>Mouse input in interactive mode, in the window's own coordinates (DIPs).</summary>
internal sealed class PointerEventArgs(SaverWindow window, Point position, PointerAction action, int wheelDelta) : EventArgs
{
    public SaverWindow Window { get; } = window;
    public Point Position { get; } = position;
    public PointerAction Action { get; } = action;

    /// <summary>For <see cref="PointerAction.Wheel"/>: positive away from the user.</summary>
    public int WheelDelta { get; } = wheelDelta;
}

/// <summary>
/// WPF glue around <see cref="InputStateMachine"/>: one instance shared by all monitors' windows.
/// Routes their input into the state machine, pushes the resulting state back to them, and passes
/// interactive-mode commands and mouse input on to whoever handles them.
/// </summary>
internal sealed class InputController : IDisposable
{
    /// <summary>Windows appear, move and rescale during the first moments; mouse movement then isn't input.</summary>
    private static readonly TimeSpan StartupSettleTime = TimeSpan.FromSeconds(1.5);

    private readonly InputStateMachine _state;
    private readonly List<SaverWindow> _windows = new();
    private readonly DispatcherTimer _timer;
    private OverlayState? _lastOverlay;
    private bool _exitRaised;

    public InputController(TimeSpan interactiveTimeout)
    {
        _state = new InputStateMachine(interactiveTimeout);
        _state.IgnoreMouseMovementUntil(DateTime.UtcNow + StartupSettleTime);
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
        _timer.Tick += (_, _) =>
        {
            _state.Tick(DateTime.UtcNow);
            Apply();
        };
        _timer.Start();
        Apply();
    }

    /// <summary>Raised once, when Esc has been pressed twice.</summary>
    public event EventHandler? ExitRequested;

    /// <summary>Raised when switching between normal and interactive mode.</summary>
    public event EventHandler? ModeChanged;

    /// <summary>An interactive-mode key command, with the window that had keyboard focus.</summary>
    public event EventHandler<SaverCommand>? CommandReceived;

    /// <summary>Mouse input while in interactive mode.</summary>
    public event EventHandler<PointerEventArgs>? Pointer;

    public SaverMode Mode => _state.Mode;

    /// <summary>Keeps interactive mode from timing out (see <see cref="InputStateMachine.HoldInteractive"/>).</summary>
    public bool HoldInteractive
    {
        get => _state.HoldInteractive;
        set => _state.HoldInteractive = value;
    }

    public void Attach(SaverWindow window)
    {
        _windows.Add(window);
        window.PreviewKeyDown += OnKeyDown;
        window.PreviewMouseMove += OnMouseMove;
        window.PreviewMouseDown += OnMouseDown;
        window.PreviewMouseWheel += OnMouseWheel;
        if (_lastOverlay is { } overlay)
            window.UpdateOverlay(overlay);
    }

    /// <summary>Leaves interactive mode as if Space had been pressed.</summary>
    public void Resume()
    {
        if (_state.Mode == SaverMode.Interactive)
        {
            _state.OnKey(SaverKey.Space, DateTime.UtcNow);
            Apply();
        }
    }

    private static SaverKey Map(KeyEventArgs e)
    {
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        return key switch
        {
            Key.Escape => SaverKey.Escape,
            Key.Space => SaverKey.Space,
            Key.Left => SaverKey.Left,
            Key.Right => SaverKey.Right,
            Key.Up => SaverKey.Up,
            Key.Down => SaverKey.Down,
            Key.Enter => SaverKey.Enter,
            Key.M => SaverKey.Mute,
            Key.F => SaverKey.FullScreen,
            Key.S => SaverKey.Favorite,
            Key.O => SaverKey.OnThisDay,
            Key.H => SaverKey.Hide,
            Key.Q => SaverKey.KeepAwake,
            Key.L => SaverKey.Location,
            Key.G => SaverKey.AroundHere,
            Key.N => SaverKey.FlipLocation,
            Key.C => SaverKey.Settings,
            Key.D => SaverKey.DisplayStyle,
            Key.P => SaverKey.PlayPause,
            Key.K => SaverKey.Calendar,
            Key.F1 or Key.OemQuestion => SaverKey.Help,
            Key.OemOpenBrackets or Key.OemComma => SaverKey.Rewind,
            Key.OemCloseBrackets or Key.OemPeriod => SaverKey.Forward,
            _ => SaverKey.Other,
        };
    }

    /// <summary>
    /// While set (e.g. the guide is open), interactive-mode keys go here first; returning true consumes the
    /// key, so it neither runs a command nor counts towards Esc-twice.
    /// </summary>
    public Func<Key, bool>? KeyInterceptor { get; set; }

    /// <summary>
    /// Asked first when Esc is pressed in interactive mode; returning true means Esc closed something
    /// (e.g. full screen), so it doesn't count towards Esc-twice.
    /// </summary>
    public Func<bool>? EscapeHandler { get; set; }

    /// <summary>Like <see cref="KeyInterceptor"/>, for the mouse wheel (the delta).</summary>
    public Func<int, bool>? WheelInterceptor { get; set; }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        Key pressed = e.Key == Key.System ? e.SystemKey : e.Key;
        if (_state.Mode == SaverMode.Interactive && KeyInterceptor?.Invoke(pressed) == true)
        {
            e.Handled = true;
            return;
        }
        if (_state.Mode == SaverMode.Interactive && pressed == Key.Escape && EscapeHandler?.Invoke() == true)
        {
            // Esc closed something (full screen) instead of counting towards Esc-twice: still input, though.
            _state.OnKey(SaverKey.Other, DateTime.UtcNow);
            e.Handled = true;
            Apply();
            return;
        }

        SaverCommand command = _state.OnKey(Map(e), DateTime.UtcNow);
        // Swallow every key, including Alt+F4: Esc twice is the only way out.
        e.Handled = true;
        Apply();
        if (command != SaverCommand.None && !_state.ExitRequested)
            CommandReceived?.Invoke(sender, command);
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        // The real cursor position in physical pixels. Converting the event's window-relative position
        // can jump while windows are moving between monitors with different scaling.
        if (!NativeMethods.GetCursorPos(out NativeMethods.POINT p))
            return;
        bool wasInteractive = _state.Mode == SaverMode.Interactive;
        _state.OnMouseMove(p.X, p.Y, DateTime.UtcNow);
        Apply();
        if (wasInteractive && sender is SaverWindow window)
            RaisePointer(window, e.GetPosition(window), PointerAction.Move, 0);
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        bool wasInteractive = _state.Mode == SaverMode.Interactive;
        _state.OnMouseButton(DateTime.UtcNow);
        Apply();

        // Clicks on the full-screen video's controls (play, scrub bar, sound) go to those controls.
        if (wasInteractive && sender is SaverWindow over && over.IsInVideoControls(e.OriginalSource))
            return;

        if (_state.Mode == SaverMode.Interactive && sender is SaverWindow window && e.ChangedButton == MouseButton.Left)
            RaisePointer(window, e.GetPosition(window), e.ClickCount >= 2 ? PointerAction.DoubleClick : PointerAction.Click, 0);
        e.Handled = true;
    }

    private void OnMouseWheel(object sender, MouseWheelEventArgs e)
    {
        bool wasInteractive = _state.Mode == SaverMode.Interactive;
        e.Handled = true;
        if (wasInteractive && WheelInterceptor?.Invoke(e.Delta) == true)
            return;
        _state.OnMouseButton(DateTime.UtcNow);
        Apply();
        if (wasInteractive && sender is SaverWindow window)
            RaisePointer(window, e.GetPosition(window), PointerAction.Wheel, e.Delta);
    }

    private void RaisePointer(SaverWindow window, Point position, PointerAction action, int wheelDelta)
    {
        if (!_state.ExitRequested)
            Pointer?.Invoke(this, new PointerEventArgs(window, position, action, wheelDelta));
    }

    private void Apply()
    {
        if (_state.ExitRequested)
        {
            if (!_exitRaised)
            {
                _exitRaised = true;
                _timer.Stop();
                ExitRequested?.Invoke(this, EventArgs.Empty);
            }
            return;
        }

        var overlay = new OverlayState(_state.Mode, _state.IsExitHintVisible, _state.IsEscapeArmed);
        if (overlay == _lastOverlay)
            return;

        bool modeChanged = _lastOverlay is not null && _lastOverlay.Value.Mode != overlay.Mode;
        if (_lastOverlay?.Mode != overlay.Mode)
            Mouse.OverrideCursor = overlay.Mode == SaverMode.Interactive ? null : Cursors.None;

        _lastOverlay = overlay;
        foreach (SaverWindow window in _windows)
            window.UpdateOverlay(overlay);

        if (modeChanged)
            ModeChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        _timer.Stop();
        foreach (SaverWindow window in _windows)
        {
            window.PreviewKeyDown -= OnKeyDown;
            window.PreviewMouseMove -= OnMouseMove;
            window.PreviewMouseDown -= OnMouseDown;
            window.PreviewMouseWheel -= OnMouseWheel;
        }
        _windows.Clear();
        Mouse.OverrideCursor = null;
    }
}
