using System.Windows.Interop;
using System.Windows.Threading;
using FamilyScreensaver.Core;
using FamilyScreensaver.Core.Diagnostics;
using FamilyScreensaver.Core.Geo;
using FamilyScreensaver.Core.Input;
using FamilyScreensaver.Core.Layouts;
using FamilyScreensaver.Core.Settings;
using FamilyScreensaver.Input;
using FamilyScreensaver.Interactive;
using FamilyScreensaver.Interop;
using FamilyScreensaver.Layouts;
using FamilyScreensaver.Media;
using FamilyScreensaver.Windows;

namespace FamilyScreensaver.Modes;

/// <summary>
/// <c>/s</c>: one full-screen <see cref="SaverWindow"/> per monitor. All monitors share one input
/// controller, one media library/picker and one image loader; each runs its own layout.
/// </summary>
internal sealed class ScreensaverMode : IDisposable
{
    private const string MutexName = @"Local\FamilyScreensaver.Screensaver";

    private readonly Mutex _mutex;
    private readonly InputController _input;
    private readonly MediaLibrary _library;
    private readonly ImageLoader _loader;
    private readonly VideoTileController _videos;
    private readonly PlaceNames _places;
    private readonly InteractiveController _interactive;
    private readonly List<SaverWindow> _windows = new();
    private readonly DispatcherTimer _statusTimer;
    private readonly DispatcherTimer? _rotateTimer;

    /// <summary>What each monitor shows now. Rotate and D move it along; the saved setting never changes.</summary>
    private readonly List<DisplayStyle> _styles = new();

    /// <summary>C: start this program again with /c (the Settings window), then close the screensaver.</summary>
    private void OpenSettingsAndExit(App app)
    {
        string? exe = Environment.ProcessPath;
        try
        {
            if (string.IsNullOrEmpty(exe))
                throw new InvalidOperationException("The program's own path is unknown.");
            // UseShellExecute=false: the shell's "open" verb for a .scr always adds /S.
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, "/c") { UseShellExecute = false });
        }
        catch (Exception ex)
        {
            Log.Error("Could not open Settings.", ex);
            foreach (SaverWindow window in _windows)
                window.ShowToast("Couldn't open Settings (see the log)");
            return;
        }
        Log.Info("Exit to Settings (C).");
        foreach (SaverWindow window in _windows)
            window.Hide();
        app.RequestExit();
    }

    private ScreensaverMode(App app, Mutex mutex)
    {
        _mutex = mutex;
        Settings = new SettingsStore(AppPaths.SettingsFile).Load();
        _places = new PlaceNames();
        _ = _places.StartLoading(); // place names for captions and the info bar; loads in the background

        _library = new MediaLibrary(Settings);
        _library.Picker.Location = LocationFilter.ForStart(Settings);
        _loader = new ImageLoader();
        _videos = new VideoTileController(_library.Picker, Settings);
        var services = new LayoutServices(_library.Picker, _loader, _videos, _places, Settings);

        _input = new InputController(TimeSpan.FromSeconds(Settings.InteractiveTimeoutSeconds));
        _input.ExitRequested += (_, _) =>
        {
            Log.Info("Exit requested (Esc pressed twice).");
            app.RequestExit();
        };
        _input.ModeChanged += (_, _) => OnModeChanged();

        IReadOnlyList<MonitorInfo> monitors = MonitorEnumerator.GetMonitors();
        for (int i = 0; i < monitors.Count; i++)
        {
            var window = new SaverWindow(monitors[i]);
            DisplayStyle style = StyleRotation.StyleFor(Settings.DisplayStyle, Settings.MultiMonitorMode, i, step: 0);
            window.AttachLayouts(services, style);
            _windows.Add(window);
            _styles.Add(style);
            _input.Attach(window);
            window.Show();
        }

        _interactive = new InteractiveController(_windows, _input, _library, _loader, _videos, _places, Settings, NextStyle);
        _interactive.SettingsRequested += (_, _) => OpenSettingsAndExit(app);
        WatchDisplayState();

        // Primary monitor's window takes keyboard focus.
        _windows[0].Activate();
        _library.Start();

        // RotateMinutes 0 means never: Rotate then just shows the first style.
        if (Settings.DisplayStyle == DisplayStyle.Rotate && Settings.RotateMinutes > 0)
        {
            _rotateTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMinutes(Settings.RotateMinutes) };
            _rotateTimer.Tick += (_, _) => Rotate();
            _rotateTimer.Start();
        }

        _statusTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(500) };
        _statusTimer.Tick += (_, _) => UpdateStatus();
        _statusTimer.Start();
        UpdateStatus();

        // A line in the log now and then, so a long run's memory use can be checked afterwards.
        _healthTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = HealthInterval() };
        _healthTimer.Tick += (_, _) => LogHealth();
        _healthTimer.Start();

        Log.Info($"Screensaver running on {_windows.Count} monitor(s), style {Settings.DisplayStyle}.");
    }

    private readonly DispatcherTimer _healthTimer;
    private readonly DateTime _started = DateTime.Now;

    /// <summary>10 minutes; FAMILYSCREENSAVER_HEALTH_SECONDS overrides it (for soak tests).</summary>
    private static TimeSpan HealthInterval() =>
        int.TryParse(Environment.GetEnvironmentVariable("FAMILYSCREENSAVER_HEALTH_SECONDS"), out int seconds) && seconds >= 5
            ? TimeSpan.FromSeconds(seconds)
            : TimeSpan.FromMinutes(10);

    private void LogHealth()
    {
        // Soak tests measure after a full collection, so the numbers show what's really still in use.
        if (Environment.GetEnvironmentVariable("FAMILYSCREENSAVER_HEALTH_SECONDS") is not null)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        GCMemoryInfo gc = GC.GetGCMemoryInfo();
        Log.Info(
            $"Health after {(DateTime.Now - _started).TotalMinutes:0} min: " +
            $"private {process.PrivateMemorySize64 / 1048576:N0} MB, " +
            $"managed {GC.GetTotalMemory(false) / 1048576:N0} MB (committed {gc.TotalCommittedBytes / 1048576:N0} MB), " +
            $"GCs {GC.CollectionCount(0)}/{GC.CollectionCount(1)}/{GC.CollectionCount(2)}, " +
            $"handles {process.HandleCount:N0}, videos playing {_videos.PlayingCount}, " +
            $"{_library.Picker.EligibleCount:N0} items eligible.");
    }

    /// <summary>Settings as loaded at startup; changes made while running apply on the next launch.</summary>
    public AppSettings Settings { get; }

    public static ScreensaverMode? Start(App app)
    {
        var mutex = new Mutex(initiallyOwned: true, MutexName, out bool createdNew);
        if (!createdNew)
        {
            mutex.Dispose();
            Log.Info("Another /s instance is already running; exiting.");
            app.RequestExit();
            return null;
        }

        return new ScreensaverMode(app, mutex);
    }

    private void Rotate()
    {
        for (int i = 0; i < _windows.Count; i++)
            SetStyle(i, StyleRotation.Next(_styles[i]));
    }

    private void SetStyle(int index, DisplayStyle style)
    {
        _styles[index] = style;
        _windows[index].Host?.ShowStyle(style);
    }

    /// <summary>
    /// D: the next style on every screen, or with "Each screen on its own" just on
    /// <paramref name="window"/> (the one under the mouse). Lasts until the screensaver closes.
    /// Returns the windows that changed and the new style.
    /// </summary>
    private (IReadOnlyList<SaverWindow> Changed, DisplayStyle Style) NextStyle(SaverWindow? window)
    {
        int index = window is null ? 0 : Math.Max(0, _windows.IndexOf(window));
        DisplayStyle style = StyleRotation.Next(_styles[index]);
        var changed = new List<SaverWindow>();
        for (int i = 0; i < _windows.Count; i++)
        {
            if (Settings.MultiMonitorMode == MultiMonitorMode.SameStyle || i == index)
            {
                SetStyle(i, style);
                changed.Add(_windows[i]);
            }
        }

        // A full countdown before the next automatic change (it restarts when interactive mode ends).
        _rotateTimer?.Stop();
        if (_rotateTimer is not null && _input.Mode != SaverMode.Interactive)
            _rotateTimer.Start();

        Log.Info($"Display style switched to {style} on {changed.Count} screen(s).");
        return (changed, style);
    }

    private bool _displayOff;
    private IntPtr _displayNotification;

    /// <summary>
    /// Asks Windows to say when the monitors turn off and on (WM_POWERBROADCAST), so the whole slideshow
    /// can stop while nobody can see it. Windows sends the current state straight away.
    /// </summary>
    private void WatchDisplayState()
    {
        IntPtr hwnd = new WindowInteropHelper(_windows[0]).Handle;
        if (HwndSource.FromHwnd(hwnd) is not { } source)
            return;
        source.AddHook(OnWindowMessage);
        Guid setting = NativeMethods.GUID_CONSOLE_DISPLAY_STATE;
        _displayNotification = NativeMethods.RegisterPowerSettingNotification(hwnd, ref setting, 0 /* DEVICE_NOTIFY_WINDOW_HANDLE */);
        if (_displayNotification == IntPtr.Zero)
            Log.Warn("Couldn't ask Windows for display on/off notifications; the slideshow keeps running while the monitor is off.");
    }

    private IntPtr OnWindowMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_POWERBROADCAST && wParam.ToInt32() == NativeMethods.PBT_POWERSETTINGCHANGE)
        {
            (Guid setting, int value) = NativeMethods.ReadPowerSetting(lParam);
            if (setting == NativeMethods.GUID_CONSOLE_DISPLAY_STATE)
                SetDisplayOff(value == 0); // 1 on, 2 dimmed: still visible
        }
        return IntPtr.Zero;
    }

    /// <summary>
    /// After the display comes back the PC may just have woken from standby, when a network drive needs a
    /// moment to reconnect (loading at once failed with "unexpected network error" and skipped photos).
    /// </summary>
    private static readonly TimeSpan WakeDelay = TimeSpan.FromSeconds(5);

    private DispatcherTimer? _wakeTimer;

    private void SetDisplayOff(bool off)
    {
        _wakeTimer?.Stop();
        _wakeTimer = null;
        if (off == _displayOff)
            return;
        if (off)
        {
            Apply(true);
            return;
        }
        _wakeTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = WakeDelay };
        _wakeTimer.Tick += (_, _) =>
        {
            _wakeTimer?.Stop();
            _wakeTimer = null;
            Apply(false);
        };
        _wakeTimer.Start();

        void Apply(bool displayOff)
        {
            _displayOff = displayOff;
            Log.Info(displayOff ? "Display off: slideshow paused." : "Display on: slideshow carrying on.");
            _interactive.DisplayOff = displayOff;
            ApplyRunning();
        }
    }

    private void OnModeChanged() => ApplyRunning();

    /// <summary>
    /// The slideshow runs unless someone is using the controls (interactive mode) or the monitors are off;
    /// either way it picks up where it stopped.
    /// </summary>
    private void ApplyRunning()
    {
        bool interactive = _input.Mode == SaverMode.Interactive;
        bool run = !interactive && !_displayOff;
        if (run)
            _videos.Resume();
        else
            _videos.Pause();
        foreach (SaverWindow window in _windows)
        {
            if (run)
                window.Host?.Resume();
            else
                window.Host?.Pause();
        }

        // Don't switch styles while the user is looking at something, or while nobody can see it.
        if (_rotateTimer is not null)
        {
            if (run)
                _rotateTimer.Start();
            else
                _rotateTimer.Stop();
        }
    }

    private void UpdateStatus()
    {
        if (_library.State == LibraryState.Ready)
            _interactive.DropEmptyLocationFilter();
        foreach (SaverWindow window in _windows)
        {
            string? status = window.Host?.HasContent == true ? null : _library.State switch
            {
                LibraryState.Loading or LibraryState.Scanning => "Finding your photos…",
                LibraryState.Empty => "There are no photos to show.\nOpen Screen Saver Settings to choose your photo folders.",
                _ => null,
            };
            window.SetStatus(status);
        }

        // Once every monitor is showing photos the status can't come back, so stop checking.
        if (_windows.All(w => w.Host?.HasContent == true))
            _statusTimer.Stop();
    }

    public void Dispose()
    {
        _statusTimer.Stop();
        _healthTimer.Stop();
        _rotateTimer?.Stop();
        _wakeTimer?.Stop();
        if (_displayNotification != IntPtr.Zero)
        {
            NativeMethods.UnregisterPowerSettingNotification(_displayNotification);
            _displayNotification = IntPtr.Zero;
        }
        _interactive.Dispose();
        foreach (SaverWindow window in _windows)
            window.Host?.Dispose();
        _videos.Dispose();
        _library.Dispose();
        _loader.Dispose();
        _input.Dispose();
        try
        {
            _mutex.ReleaseMutex();
        }
        catch (ApplicationException)
        {
            // Not owned by this thread; disposing still frees it.
        }
        _mutex.Dispose();
    }
}
