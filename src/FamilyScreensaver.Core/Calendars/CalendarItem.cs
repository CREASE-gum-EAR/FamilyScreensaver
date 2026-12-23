namespace FamilyScreensaver.Core.Calendars;

/// <summary>
/// One event on one occasion (a repeating event gives one of these per date), in this PC's local time.
/// <see cref="End"/> is exclusive: an all-day event on the 4th ends at 0:00 on the 5th.
/// </summary>
public sealed record CalendarItem(
    string Calendar, string Color, string Title, string Place, string Notes, DateTime Start, DateTime End, bool AllDay)
{
    /// <summary>Its calendar's place in the user's list, 0 at the top. Higher calendars go first.</summary>
    public int Order { get; init; }

    public DateOnly FirstDay => DateOnly.FromDateTime(Start);

    public DateOnly LastDay => DateOnly.FromDateTime(End > Start ? End.AddTicks(-1) : Start);

    /// <summary>Drawn as a filled bar rather than a time and a title.</summary>
    public bool IsBar => AllDay || LastDay > FirstDay;
}
