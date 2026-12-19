namespace FamilyScreensaver.Core.Input;

/// <summary>
/// When the screensaver should stop its videos so Windows can turn the monitor off (and later sleep).
/// Windows' video player asks to keep the display and system on for as long as any video plays, so with
/// video tiles running the monitor would never go dark. Once the user has been idle for the power plan's
/// "turn off display" time (or its sleep time, if that's shorter), the videos freeze and those requests go
/// away. Windows seems to count its display time again from that moment, so the screensaver then turns the
/// monitors off itself; if that doesn't work, Windows' own timers still apply.
/// </summary>
public static class DisplayRest
{
    /// <summary>
    /// The idle time after which to rest: the shorter of the display-off and sleep timeouts that are set
    /// (zero or null = never). Null if neither is set, so nothing ever rests.
    /// </summary>
    public static TimeSpan? Timeout(TimeSpan? displayOff, TimeSpan? sleep)
    {
        TimeSpan? result = null;
        foreach (TimeSpan? t in new[] { displayOff, sleep })
        {
            if (t is { } value && value > TimeSpan.Zero && (result is null || value < result))
                result = value;
        }
        return result;
    }

    /// <param name="idle">Time since the last keyboard or mouse input anywhere (Windows' own idle clock).</param>
    /// <param name="timeout">From <see cref="Timeout"/>.</param>
    /// <param name="interactive">Someone is using the controls: never rest.</param>
    /// <param name="keepAwake">Q's "keep the screen on" is running: never rest.</param>
    public static bool ShouldRest(TimeSpan idle, TimeSpan? timeout, bool interactive, bool keepAwake) =>
        !interactive && !keepAwake && timeout is { } t && idle >= t;

    /// <summary>Whether to turn the monitors off now, once the videos are resting.</summary>
    /// <param name="displayOff">The power plan's display-off time alone; unset means the user wants the display left on.</param>
    /// <param name="displayRequested">Something still asks Windows to keep the display on (a video call, say).</param>
    public static bool ShouldTurnDisplayOff(TimeSpan idle, TimeSpan? displayOff, bool interactive, bool keepAwake, bool displayRequested) =>
        !displayRequested && ShouldRest(idle, Timeout(displayOff, null), interactive, keepAwake);
}
