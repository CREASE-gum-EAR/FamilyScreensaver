namespace FamilyScreensaver.Core.Calendars;

/// <summary>
/// When the calendar comes up and goes away. Both clocks are stopped by someone using the controls: the
/// calendar never interrupts them, and stays while they're looking at it.
/// </summary>
public sealed class CalendarSchedule
{
    private readonly TimeSpan _every;
    private readonly TimeSpan _show;
    private TimeSpan _left;
    private DateTime _last;

    /// <param name="every">Photos between two showings; zero: only when asked for.</param>
    public CalendarSchedule(TimeSpan every, TimeSpan show, DateTime now)
    {
        _every = every;
        _show = show;
        _left = every;
        _last = now;
    }

    public bool IsShowing { get; private set; }

    public void Show(DateTime now)
    {
        IsShowing = true;
        _left = _show;
        _last = now;
    }

    public void Hide(DateTime now)
    {
        IsShowing = false;
        _left = _every;
        _last = now;
    }

    /// <summary>Call about every second. Returns true if <see cref="IsShowing"/> changed.</summary>
    /// <param name="inUse">Someone is using the controls.</param>
    /// <param name="ready">There's something to show.</param>
    public bool Tick(DateTime now, bool inUse, bool ready)
    {
        TimeSpan passed = now - _last;
        _last = now;
        if (inUse)
            return false;
        if (passed > TimeSpan.Zero)
            _left -= passed;
        if (_left > TimeSpan.Zero)
            return false;

        if (IsShowing)
        {
            Hide(now);
            return true;
        }
        if (_every <= TimeSpan.Zero || !ready)
            return false;
        Show(now);
        return true;
    }
}
