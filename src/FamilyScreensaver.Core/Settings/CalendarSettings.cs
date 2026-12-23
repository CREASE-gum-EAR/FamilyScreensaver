using System.Text.RegularExpressions;

namespace FamilyScreensaver.Core.Settings;

public enum CalendarRange
{
    /// <summary>This week and <see cref="CalendarSettings.FutureWeeks"/> more.</summary>
    Weeks,

    /// <summary>The whole current month.</summary>
    Month,
}

public enum AgendaSide
{
    Left,
    Right,
}

/// <summary>One calendar to show: an iCal link (or .ics file), with the name and color to show it in.</summary>
public sealed class CalendarSource
{
    public string Name { get; set; } = "";

    /// <summary>Anyone who has this link can read the calendar: never log it or show it outside Settings.</summary>
    public string Link { get; set; } = "";

    public string Color { get; set; } = CalendarSettings.SourceColors[0];

    public CalendarSource Clone() => (CalendarSource)MemberwiseClone();
}

/// <summary>The family calendar (Settings › Calendar). It only ever shows if there's a calendar in <see cref="Sources"/>.</summary>
public sealed partial class CalendarSettings
{
    public const int EveryMinutesMin = 0, EveryMinutesMax = 120; // 0 = only with K
    public const int ShowSecondsMin = 5, ShowSecondsMax = 300;
    public const int FutureWeeksMin = 0, FutureWeeksMax = 7;
    public const int AgendaWidthPercentMin = 15, AgendaWidthPercentMax = 50;
    public const int FontPercentMin = 50, FontPercentMax = 200;

    /// <summary>Offered in turn as calendars are added.</summary>
    public static readonly string[] SourceColors =
        { "#4F9CF0", "#F28B50", "#5CB85C", "#C678DD", "#E5C04B", "#E06C75", "#3CB8B2", "#9AA5B1" };

    public List<CalendarSource> Sources { get; set; } = new();

    public int EveryMinutes { get; set; } = 10;
    public int ShowSeconds { get; set; } = 30;

    public bool ShowCalendar { get; set; } = true;
    public bool ShowAgenda { get; set; } = true;
    public CalendarRange Range { get; set; } = CalendarRange.Weeks;
    public int FutureWeeks { get; set; } = 3;
    public AgendaSide AgendaSide { get; set; } = AgendaSide.Right;

    /// <summary>Of the screen's width, when it's beside the calendar.</summary>
    public int AgendaWidthPercent { get; set; } = 15;

    /// <summary>Sunday or Monday.</summary>
    public DayOfWeek WeekStart { get; set; } = DayOfWeek.Sunday;

    // Text sizes, in percent. The font itself is the one used for the whole screensaver (AppSettings.CaptionFont).
    public int CalendarFontPercent { get; set; } = 100;
    public int AgendaFontPercent { get; set; } = 100;
    public int DetailFontPercent { get; set; } = 100;

    // Colors, as #RRGGBB.
    public string BackgroundColor { get; set; } = DefaultBackground;
    public string TextColor { get; set; } = DefaultText;
    public string HeadingColor { get; set; } = DefaultHeading;
    public string LineColor { get; set; } = DefaultLine;
    public string TodayColor { get; set; } = DefaultToday;
    public string TodayOutlineColor { get; set; } = DefaultTodayOutline;

    private const string DefaultBackground = "#14181F", DefaultText = "#F2F4F7", DefaultHeading = "#A9B4C2",
        DefaultLine = "#333C48", DefaultToday = "#24405F", DefaultTodayOutline = "#7FB8FF";

    public CalendarSettings Clone()
    {
        var copy = (CalendarSettings)MemberwiseClone();
        copy.Sources = (Sources ?? new()).Select(s => s.Clone()).ToList();
        return copy;
    }

    public void Normalize()
    {
        Sources = (Sources ?? new()).Where(s => s is not null && !string.IsNullOrWhiteSpace(s.Link)).ToList();
        for (int i = 0; i < Sources.Count; i++)
        {
            CalendarSource s = Sources[i];
            s.Link = s.Link.Trim();
            s.Name = string.IsNullOrWhiteSpace(s.Name) ? $"Calendar {i + 1}" : s.Name.Trim();
            s.Color = ColorOr(s.Color, SourceColors[i % SourceColors.Length]);
        }

        EveryMinutes = Math.Clamp(EveryMinutes, EveryMinutesMin, EveryMinutesMax);
        ShowSeconds = Math.Clamp(ShowSeconds, ShowSecondsMin, ShowSecondsMax);
        FutureWeeks = Math.Clamp(FutureWeeks, FutureWeeksMin, FutureWeeksMax);
        AgendaWidthPercent = Math.Clamp(AgendaWidthPercent, AgendaWidthPercentMin, AgendaWidthPercentMax);
        CalendarFontPercent = Math.Clamp(CalendarFontPercent, FontPercentMin, FontPercentMax);
        AgendaFontPercent = Math.Clamp(AgendaFontPercent, FontPercentMin, FontPercentMax);
        DetailFontPercent = Math.Clamp(DetailFontPercent, FontPercentMin, FontPercentMax);

        if (!Enum.IsDefined(Range))
            Range = CalendarRange.Weeks;
        if (!Enum.IsDefined(AgendaSide))
            AgendaSide = AgendaSide.Right;
        if (WeekStart is not (DayOfWeek.Sunday or DayOfWeek.Monday))
            WeekStart = DayOfWeek.Sunday;

        BackgroundColor = ColorOr(BackgroundColor, DefaultBackground);
        TextColor = ColorOr(TextColor, DefaultText);
        HeadingColor = ColorOr(HeadingColor, DefaultHeading);
        LineColor = ColorOr(LineColor, DefaultLine);
        TodayColor = ColorOr(TodayColor, DefaultToday);
        TodayOutlineColor = ColorOr(TodayOutlineColor, DefaultTodayOutline);
    }

    /// <summary>
    /// The background of odd-numbered months: <see cref="BackgroundColor"/>, slightly lighter, so the change of
    /// month stands out. A background too close to white to get lighter becomes slightly darker instead.
    /// </summary>
    public string OddMonthBackground()
    {
        int[] rgb = [.. new[] { 1, 3, 5 }.Select(i => Convert.ToInt32(BackgroundColor.Substring(i, 2), 16))];
        int toward = rgb.Average() > 225 ? 0 : 255;
        return "#" + string.Concat(rgb.Select(c => ((int)Math.Round(c + (toward - c) * 0.05)).ToString("X2")));
    }

    public static bool IsColor(string? text) => text is not null && HexColor().IsMatch(text);

    private static string ColorOr(string? text, string fallback) =>
        IsColor(text?.Trim()) ? text!.Trim().ToUpperInvariant() : fallback;

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex HexColor();
}
