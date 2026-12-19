namespace FamilyScreensaver.Core.Media;

public static class OnThisDay
{
    /// <summary>
    /// True if <paramref name="taken"/> is from an earlier year and its month/day is within
    /// <paramref name="windowDays"/> of <paramref name="today"/>, wrapping across New Year
    /// (Dec 30 matches Jan 2). Feb 29 is treated as Feb 28 in non-leap years.
    /// </summary>
    public static bool Matches(DateTime taken, DateOnly today, int windowDays)
    {
        if (taken.Year >= today.Year || windowDays < 0)
            return false;

        for (int year = today.Year - 1; year <= today.Year + 1; year++)
        {
            int day = Math.Min(taken.Day, DateTime.DaysInMonth(year, taken.Month));
            int distance = Math.Abs(new DateOnly(year, taken.Month, day).DayNumber - today.DayNumber);
            if (distance <= windowDays)
                return true;
        }
        return false;
    }

    /// <summary>Only metadata dates count; file dates usually reflect when a file was copied.</summary>
    public static bool Matches(MediaItem item, DateOnly today, int windowDays) =>
        item.TakenFromMetadata && Matches(item.Taken, today, windowDays);
}
