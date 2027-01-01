using System.Globalization;
using FamilyScreensaver.Core.Diagnostics;
using FamilyScreensaver.Core.Input;
using FamilyScreensaver.Interop;
using FamilyScreensaver.Media;

namespace FamilyScreensaver.Interactive;

/// <summary>
/// Manages Q (keep-screen-on override) and resting videos once Windows' idle clock passes the power
/// plan's display-off (or sleep) timeout so the monitors can turn off. UI thread only.
/// </summary>
internal sealed class DisplayPowerController : IDisposable
{
    private readonly KeepAwakeSchedule _keepAwake = new();
    private readonly VideoTileController _videos;
    private readonly Action<bool> _restViewers;

    private TimeSpan? _restTimeout;
    private TimeSpan? _displayOffTimeout;
    private DateTime _restTimeoutRead = DateTime.MinValue;
    private bool _displayOffRequested;

    public DisplayPowerController(VideoTileController videos, Action<bool> restViewers)
    {
        _videos = videos;
        _restViewers = restViewers;
    }

    /// <summary>The power plan's display-off time is up and nothing needs the display: turn the monitors off.</summary>
    public event EventHandler? DisplayOffDue;

    public bool IsResting => _videos.IsResting;

    public string StatusText =>
        _keepAwake.Until is { } until
            ? $"  — until {until.ToString("t", CultureInfo.CurrentCulture)}"
            : "  — off";

    /// <summary>Expires keep-awake when its time is up. Returns a message if it expired.</summary>
    public string? ExpireIfDue(DateTime now)
    {
        if (!_keepAwake.Expire(now))
            return null;
        ApplyKeepAwake();
        Log.Info("Keep-screen-on time is up.");
        return "Keep-screen-on time is up";
    }

    /// <summary>Q: step through the keep-screen-on durations and return the toast message.</summary>
    public string CycleKeepAwake()
    {
        DateTime now = DateTime.Now;
        _keepAwake.Next(now);
        ApplyKeepAwake();
        string message = _keepAwake.Until is { } until
            ? $"Screen stays on for {Describe(_keepAwake.Duration)} (until {until.ToString("t", CultureInfo.CurrentCulture)}) — Q to change"
            : "Keep screen on: off — Windows' usual timers apply";
        Log.Info(message);
        return message;
    }

    /// <summary>
    /// Freezes the videos, full-screen ones too, once the user has been idle for the power plan's display-off
    /// (or sleep) time, so the video player stops keeping the monitor on, then asks for the monitors to be
    /// turned off. Any input brings the videos back (see <see cref="DisplayRest"/>).
    /// </summary>
    public void UpdateDisplayRest()
    {
        if (DateTime.UtcNow - _restTimeoutRead > TimeSpan.FromMinutes(1))
        {
            // Re-read now and then: the plan, or plugged in vs. battery, can change while running.
            (TimeSpan? displayOff, TimeSpan? sleep) = NativeMethods.PowerTimeouts();
            if (int.TryParse(Environment.GetEnvironmentVariable("FAMILYSCREENSAVER_DISPLAY_TIMEOUT_SECONDS"), out int testSeconds))
                displayOff = TimeSpan.FromSeconds(testSeconds); // for testing without changing the power plan
            _displayOffTimeout = displayOff;
            _restTimeout = DisplayRest.Timeout(displayOff, sleep);
            _restTimeoutRead = DateTime.UtcNow;
        }

        TimeSpan idle = NativeMethods.IdleTime();
        bool keepAwake = _keepAwake.IsActive(DateTime.Now);
        bool rest = DisplayRest.ShouldRest(idle, _restTimeout, keepAwake);
        if (rest != _videos.IsResting)
        {
            _videos.Rest(rest);
            _restViewers(rest);
            _displayOffRequested = false;
            Log.Info(rest
                ? $"Idle past the power plan's {_restTimeout:g} display timeout: videos frozen so the monitor can turn off."
                : "Videos playing again.");
            return; // the video player needs a moment to let go of the display; look again at the next check
        }

        // Once per idle stretch. If Windows doesn't do it, its own countdown still will.
        if (rest && !_displayOffRequested
            && DisplayRest.ShouldTurnDisplayOff(idle, _displayOffTimeout, keepAwake, NativeMethods.IsDisplayRequested()))
        {
            _displayOffRequested = true;
            DisplayOffDue?.Invoke(this, EventArgs.Empty);
        }
    }

    private void ApplyKeepAwake()
    {
        uint flags = _keepAwake.IsActive(DateTime.Now)
            ? NativeMethods.ES_CONTINUOUS | NativeMethods.ES_DISPLAY_REQUIRED | NativeMethods.ES_SYSTEM_REQUIRED
            : NativeMethods.ES_CONTINUOUS;
        NativeMethods.SetThreadExecutionState(flags);
    }

    private static string Describe(TimeSpan duration) =>
        duration.TotalHours >= 1
            ? $"{duration.TotalHours:0.#} hour{(duration.TotalHours == 1 ? "" : "s")}"
            : $"{duration.TotalMinutes:0} minutes";

    public void Dispose()
    {
        NativeMethods.SetThreadExecutionState(NativeMethods.ES_CONTINUOUS);
    }
}
