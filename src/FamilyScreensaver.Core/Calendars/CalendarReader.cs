using System.Net;
using System.Text.RegularExpressions;
using FamilyScreensaver.Core.Diagnostics;
using FamilyScreensaver.Core.Settings;
using Ical.Net;
using Ical.Net.CalendarComponents;
using Ical.Net.DataTypes;
using Ical.Net.Evaluation;

namespace FamilyScreensaver.Core.Calendars;

/// <summary>Turns iCal text into <see cref="CalendarItem"/>s, working out repeating events and time zones (Ical.Net).</summary>
public static partial class CalendarReader
{
    /// <summary>An event longer than this that began before the range is missed. Longer ones are very rare.</summary>
    private const int LookBackDays = 60;

    /// <summary>Everything that touches <paramref name="from"/>–<paramref name="to"/>, by start time.</summary>
    /// <exception cref="FormatException">The text isn't a calendar.</exception>
    public static List<CalendarItem> Read(string text, CalendarSource source, DateTime from, DateTime to, TimeZoneInfo? zone = null)
    {
        zone ??= TimeZoneInfo.Local;
        if (!text.Contains("BEGIN:VCALENDAR", StringComparison.OrdinalIgnoreCase))
            throw new FormatException("This isn't a calendar.");

        IList<Calendar> calendars;
        try
        {
            calendars = Calendar.Load<Calendar>(text);
        }
        catch (Exception ex)
        {
            throw new FormatException("This calendar can't be read.", ex);
        }

        var items = new List<CalendarItem>();
        foreach (Calendar calendar in calendars)
        {
            foreach (Occurrence occurrence in Occurrences(calendar, source.Name, from, to))
            {
                if (occurrence.Source is not CalendarEvent e ||
                    string.Equals(e.Status, "CANCELLED", StringComparison.OrdinalIgnoreCase))
                    continue;

                DateTime start = ToLocal(occurrence.Period.StartTime, zone);
                DateTime end = occurrence.Period.EffectiveEndTime is { } until ? ToLocal(until, zone) : start;
                bool allDay = !occurrence.Period.StartTime.HasTime;
                if (allDay && end <= start)
                    end = start.AddDays(1);
                if (start >= to || (end <= from && start < from))
                    continue;

                string title = string.IsNullOrWhiteSpace(e.Summary) ? "Busy" : PlainText(e.Summary);
                items.Add(new CalendarItem(source.Name, source.Color, title,
                    PlainText(e.Location), PlainText(e.Description), start, end, allDay));
            }
        }
        return items.OrderBy(i => i.Start).ThenByDescending(i => i.End).ThenBy(i => i.Title, StringComparer.CurrentCulture).ToList();
    }

    private static List<Occurrence> Occurrences(Calendar calendar, string name, DateTime from, DateTime to)
    {
        var start = new CalDateTime(DateTime.SpecifyKind(from.AddDays(-LookBackDays), DateTimeKind.Utc));
        var end = new CalDateTime(DateTime.SpecifyKind(to.AddDays(1), DateTimeKind.Utc));
        // A rule that can never match (the 30th of February) must not search forever.
        var options = new EvaluationOptions { MaxUnmatchedIncrementsLimit = 10_000 };
        try
        {
            return calendar.GetOccurrences<CalendarEvent>(start, options).TakeWhileBefore(end).ToList();
        }
        catch (Exception ex)
        {
            // One event with a broken rule shouldn't lose the whole calendar: leave out just that one.
            Log.Warn($"Calendar '{name}' has an event that can't be worked out ({ex.GetType().Name}); skipping it.");
        }

        foreach (CalendarEvent e in calendar.Events.ToList())
        {
            try
            {
                _ = e.GetOccurrences(start, options).TakeWhileBefore(end).Count();
            }
            catch (Exception)
            {
                calendar.Events.Remove(e);
            }
        }
        try
        {
            return calendar.GetOccurrences<CalendarEvent>(start, options).TakeWhileBefore(end).ToList();
        }
        catch (Exception ex)
        {
            throw new FormatException("This calendar can't be read.", ex);
        }
    }

    /// <summary>All-day dates and "floating" times mean the same clock time everywhere; others are converted.</summary>
    private static DateTime ToLocal(CalDateTime time, TimeZoneInfo zone) =>
        !time.HasTime || time.IsFloating
            ? DateTime.SpecifyKind(time.Value, DateTimeKind.Unspecified)
            : DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(time.AsUtc, DateTimeKind.Utc), zone), DateTimeKind.Unspecified);

    /// <summary>Notes from Google and Outlook can contain HTML; keep just the words and line breaks.</summary>
    internal static string PlainText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return "";
        text = LineBreakTag().Replace(text, "\n");
        text = Tag().Replace(text, "");
        text = WebUtility.HtmlDecode(text).Replace("\r\n", "\n").Replace('\u00A0', ' ');
        return BlankLines().Replace(text, "\n\n").Trim();
    }

    [GeneratedRegex(@"<\s*(br|/p|/div|/li)\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex LineBreakTag();

    [GeneratedRegex(@"</?[a-z][^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex Tag();

    [GeneratedRegex(@"\n\s*\n\s*(\n\s*)*")]
    private static partial Regex BlankLines();
}
