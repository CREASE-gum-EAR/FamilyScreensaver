using FamilyScreensaver.Core.Settings;

namespace FamilyScreensaver.Core.Calendars;

/// <summary>What the grid shows: <see cref="Weeks"/> rows from <see cref="First"/>. <see cref="Month"/>: its first day, in month view.</summary>
public sealed record CalendarPage(DateOnly First, int Weeks, DateOnly? Month)
{
    public DateOnly Last => First.AddDays(Weeks * 7 - 1);
}

/// <summary>Where an event goes in a week's row: from <see cref="Column"/> across <see cref="Span"/> days, in line <see cref="Line"/>.</summary>
public sealed record WeekEntry(CalendarItem Item, int Column, int Span, int Line, bool FromEarlier, bool GoesOn);

/// <summary>Works out which days the calendar shows, and which line of a day each event goes on.</summary>
public static class CalendarPages
{
    public static DateOnly StartOfWeek(DateOnly day, DayOfWeek weekStart) =>
        day.AddDays(-(((int)day.DayOfWeek - (int)weekStart + 7) % 7));

    /// <param name="offset">How far it's scrolled: weeks, or whole months in month view.</param>
    public static CalendarPage Page(CalendarSettings settings, DateOnly today, int offset)
    {
        if (settings.Range == CalendarRange.Weeks)
            return new CalendarPage(StartOfWeek(today, settings.WeekStart).AddDays(offset * 7), settings.FutureWeeks + 1, null);

        DateOnly month = new DateOnly(today.Year, today.Month, 1).AddMonths(offset);
        DateOnly first = StartOfWeek(month, settings.WeekStart);
        int days = month.AddMonths(1).DayNumber - first.DayNumber;
        return new CalendarPage(first, (days + 6) / 7, month);
    }

    /// <summary>Whether <paramref name="day"/> shows its month's name: on both sides of where two months meet, and on the page's first day.</summary>
    public static bool NamesMonth(CalendarPage page, DateOnly day) =>
        day == page.First || day.Day == 1 || day.AddDays(1).Day == 1;

    /// <summary>Keeps <paramref name="offset"/> within the dates that events were worked out for.</summary>
    public static int ClampOffset(CalendarSettings settings, DateOnly today, int offset)
    {
        if (settings.Range == CalendarRange.Month)
            return Math.Clamp(offset, 1 - CalendarFeeds.MonthsBack, CalendarFeeds.MonthsAhead - 1);
        int back = (today.DayNumber - today.AddMonths(-CalendarFeeds.MonthsBack).DayNumber) / 7;
        int ahead = (today.AddMonths(CalendarFeeds.MonthsAhead).DayNumber - today.DayNumber) / 7;
        return Math.Clamp(offset, -back + 1, Math.Max(0, ahead - settings.FutureWeeks - 1));
    }

    /// <summary>
    /// The events of the week starting <paramref name="first"/>. Events over several days come first so their
    /// bars line up, then all-day ones, then by time; each takes the first line free on all of its days.
    /// </summary>
    public static List<WeekEntry> Week(IEnumerable<CalendarItem> items, DateOnly first)
    {
        DateOnly last = first.AddDays(6);
        var taken = new List<bool[]>();
        var result = new List<WeekEntry>();
        foreach (CalendarItem item in items
                     .Where(i => i.FirstDay <= last && i.LastDay >= first)
                     .OrderByDescending(i => i.LastDay.DayNumber - i.FirstDay.DayNumber)
                     .ThenByDescending(i => i.AllDay)
                     .ThenBy(i => i.Start))
        {
            int from = Math.Max(0, item.FirstDay.DayNumber - first.DayNumber);
            int to = Math.Min(6, item.LastDay.DayNumber - first.DayNumber);
            int line = 0;
            while (line < taken.Count && Enumerable.Range(from, to - from + 1).Any(c => taken[line][c]))
                line++;
            if (line == taken.Count)
                taken.Add(new bool[7]);
            for (int c = from; c <= to; c++)
                taken[line][c] = true;
            result.Add(new WeekEntry(item, from, to - from + 1, line, item.FirstDay < first, item.LastDay > last));
        }
        return result;
    }

    /// <summary>
    /// What fits in <paramref name="lines"/> lines. On days with more, the last line is kept for "+N more"
    /// (<c>More</c>, per day), and an event over several days is left out on all of them.
    /// </summary>
    public static (IReadOnlyList<WeekEntry> Shown, int[] More) Fit(IReadOnlyList<WeekEntry> week, int lines)
    {
        lines = Math.Max(1, lines);
        var crowded = new bool[7];
        foreach (WeekEntry e in week.Where(e => e.Line >= lines))
            Array.Fill(crowded, true, e.Column, e.Span);

        var shown = new List<WeekEntry>();
        var more = new int[7];
        foreach (WeekEntry e in week)
        {
            if (e.Line < lines - 1 || (e.Line == lines - 1 && !crowded.Skip(e.Column).Take(e.Span).Any(c => c)))
            {
                shown.Add(e);
                continue;
            }
            for (int c = e.Column; c < e.Column + e.Span; c++)
                more[c]++;
        }
        return (shown, more);
    }

    /// <summary>
    /// The agenda: what's over, then what's on now or still to come. <c>Now</c> is the index of the first of
    /// those, where the agenda starts before it's scrolled.
    /// </summary>
    public static (IReadOnlyList<CalendarItem> Items, int Now) Agenda(IReadOnlyList<CalendarItem> items, DateTime now)
    {
        List<CalendarItem> over = items.Where(i => IsOver(i, now)).ToList();
        return (over.Concat(items.Where(i => !IsOver(i, now))).ToArray(), over.Count);
    }

    private static bool IsOver(CalendarItem item, DateTime now) => item.End <= now && item.Start < now;
}
