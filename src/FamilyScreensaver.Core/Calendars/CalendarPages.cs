using System.Globalization;
using System.Text;
using FamilyScreensaver.Core.Settings;

namespace FamilyScreensaver.Core.Calendars;

/// <summary>What the grid shows: <see cref="Weeks"/> rows from <see cref="First"/>. <see cref="Month"/>: its first day, in month view.</summary>
public sealed record CalendarPage(DateOnly First, int Weeks, DateOnly? Month)
{
    public DateOnly Last => First.AddDays(Weeks * 7 - 1);
}

/// <summary>
/// Where an event goes in a week's row: from <see cref="Column"/> across <see cref="Span"/> days, starting in line
/// <see cref="Line"/> and <see cref="Lines"/> lines tall.
/// </summary>
public sealed record WeekEntry(CalendarItem Item, int Column, int Span, int Line, bool FromEarlier, bool GoesOn, int Lines = 1);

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
    /// The events of the week starting <paramref name="first"/>. Bars come first, in the order of the user's
    /// calendars and then the longest first; then the rest by time. Each takes the first place free on all of its days.
    /// </summary>
    /// <param name="linesFor">How many lines an event needs; one each if left out.</param>
    public static List<WeekEntry> Week(IEnumerable<CalendarItem> items, DateOnly first, Func<WeekEntry, int>? linesFor = null)
    {
        DateOnly last = first.AddDays(6);
        var taken = new List<bool[]>();
        var result = new List<WeekEntry>();
        foreach (CalendarItem item in items
                     .Where(i => i.FirstDay <= last && i.LastDay >= first)
                     .OrderByDescending(i => i.IsBar)
                     .ThenBy(i => i.IsBar ? i.Order : 0)
                     .ThenByDescending(i => i.LastDay.DayNumber - i.FirstDay.DayNumber)
                     .ThenBy(i => i.Start)
                     .ThenBy(i => i.Order))
        {
            int from = Math.Max(0, item.FirstDay.DayNumber - first.DayNumber);
            int to = Math.Min(6, item.LastDay.DayNumber - first.DayNumber);
            var entry = new WeekEntry(item, from, to - from + 1, 0, item.FirstDay < first, item.LastDay > last);
            int tall = Math.Max(1, linesFor?.Invoke(entry) ?? 1);
            int line = 0;
            while (Enumerable.Range(line, tall).Any(l => l < taken.Count && taken[l].AsSpan(from, entry.Span).Contains(true)))
                line++;
            while (taken.Count < line + tall)
                taken.Add(new bool[7]);
            for (int l = line; l < line + tall; l++)
                Array.Fill(taken[l], true, from, entry.Span);
            result.Add(entry with { Line = line, Lines = tall });
        }
        return result;
    }

    /// <summary>
    /// <see cref="Week"/> and <see cref="Fit"/> together, for titles that may wrap. Where a day is too full, its
    /// titles go back to one line, the last ones first, because showing another event matters more.
    /// </summary>
    public static (List<WeekEntry> Week, IReadOnlyList<WeekEntry> Shown, int[] More) Arrange(
        IReadOnlyList<CalendarItem> items, DateOnly first, int lines, Func<WeekEntry, int> linesFor)
    {
        var oneLine = new HashSet<CalendarItem>(ReferenceEqualityComparer.Instance);
        while (true)
        {
            List<WeekEntry> week = Week(items, first, e => oneLine.Contains(e.Item) ? 1 : linesFor(e));
            (IReadOnlyList<WeekEntry> shown, int[] more) = Fit(week, lines);
            WeekEntry? shrink = week.LastOrDefault(e => e.Lines > 1 && more.AsSpan(e.Column, e.Span).ContainsAnyExcept(0));
            if (shrink is null)
                return (week, shown, more);
            oneLine.Add(shrink.Item);
        }
    }

    /// <summary><paramref name="text"/> with invisible places to break after every character, so it wraps mid-word and fills each line.</summary>
    public static string BreakAnywhere(string text)
    {
        var result = new StringBuilder(text.Length * 2);
        TextElementEnumerator characters = StringInfo.GetTextElementEnumerator(text);
        while (characters.MoveNext())
        {
            string character = characters.GetTextElement();
            // Not before a space, or it would start the next line.
            if (result.Length > 0 && !char.IsWhiteSpace(character[0]))
                result.Append('\u200B');
            result.Append(character);
        }
        return result.ToString();
    }

    /// <summary>
    /// What fits in <paramref name="lines"/> lines. On days with more, the last line is kept for "+N more"
    /// (<c>More</c>, per day), and an event over several days is left out on all of them.
    /// </summary>
    public static (IReadOnlyList<WeekEntry> Shown, int[] More) Fit(IReadOnlyList<WeekEntry> week, int lines)
    {
        lines = Math.Max(1, lines);
        var crowded = new bool[7];
        foreach (WeekEntry e in week.Where(e => e.Line + e.Lines > lines))
            Array.Fill(crowded, true, e.Column, e.Span);

        var shown = new List<WeekEntry>();
        var more = new int[7];
        foreach (WeekEntry e in week)
        {
            if (e.Line + e.Lines < lines || (e.Line + e.Lines == lines && !crowded.Skip(e.Column).Take(e.Span).Any(c => c)))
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
