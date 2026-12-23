using FamilyScreensaver.Core.Calendars;
using FamilyScreensaver.Core.Settings;

namespace FamilyScreensaver.Tests;

public class CalendarReaderTests
{
    private static readonly TimeZoneInfo Eastern = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
    private static readonly CalendarSource Source = new() { Name = "Family", Color = "#112233", Link = "x" };

    private static List<CalendarItem> Read(string events, string from = "2027-01-01", string to = "2027-02-01") =>
        CalendarReader.Read("BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:test\r\n" + events.Replace("\r\n", "\n").Replace("\n", "\r\n") + "\r\nEND:VCALENDAR\r\n",
            Source, DateTime.Parse(from), DateTime.Parse(to), Eastern);

    private static string Event(string body) => $"BEGIN:VEVENT\nUID:{Guid.NewGuid()}\nDTSTAMP:20260101T000000Z\n{body}\nEND:VEVENT";

    [Fact]
    public void ConvertsTimeZones_AndKeepsTheDetails()
    {
        CalendarItem item = Assert.Single(Read(Event(
            "DTSTART:20270105T190000Z\nDTEND:20270105T200000Z\nSUMMARY:Piano lesson\nLOCATION:12 Example St\nDESCRIPTION:<b>Bring</b> the book<br>and a pencil &amp; paper")));

        Assert.Equal(new DateTime(2027, 1, 5, 14, 0, 0), item.Start);
        Assert.Equal(new DateTime(2027, 1, 5, 15, 0, 0), item.End);
        Assert.False(item.AllDay);
        Assert.Equal(("Piano lesson", "12 Example St", "Bring the book\nand a pencil & paper"), (item.Title, item.Place, item.Notes));
        Assert.Equal(("Family", "#112233"), (item.Calendar, item.Color));
    }

    [Fact]
    public void AllDayEvents_StayOnTheirDates()
    {
        CalendarItem item = Assert.Single(Read(Event("DTSTART;VALUE=DATE:20270115\nDTEND;VALUE=DATE:20270118\nSUMMARY:Trip")));
        Assert.True(item.AllDay);
        Assert.Equal(new DateOnly(2027, 1, 15), item.FirstDay);
        Assert.Equal(new DateOnly(2027, 1, 17), item.LastDay);

        CalendarItem oneDay = Assert.Single(Read(Event("DTSTART;VALUE=DATE:20270115\nSUMMARY:Birthday")));
        Assert.Equal(oneDay.FirstDay, oneDay.LastDay);
    }

    [Fact]
    public void RepeatingEvents_SkipExceptions_AndMoveChangedOnes()
    {
        const string text = """
            BEGIN:VEVENT
            UID:soccer
            DTSTAMP:20260101T000000Z
            DTSTART;TZID=America/New_York:20270105T170000
            DTEND;TZID=America/New_York:20270105T180000
            RRULE:FREQ=WEEKLY;BYDAY=TU
            EXDATE;TZID=America/New_York:20270112T170000
            SUMMARY:Soccer
            END:VEVENT
            BEGIN:VEVENT
            UID:soccer
            DTSTAMP:20260101T000000Z
            RECURRENCE-ID;TZID=America/New_York:20270119T170000
            DTSTART;TZID=America/New_York:20270120T180000
            DTEND;TZID=America/New_York:20270120T190000
            SUMMARY:Soccer (moved)
            END:VEVENT
            """;
        Assert.Equal(new[] { "5 17:00 Soccer", "20 18:00 Soccer (moved)", "26 17:00 Soccer" },
            Read(text).Select(i => $"{i.Start:%d HH:mm} {i.Title}"));
    }

    [Fact]
    public void RepeatingEvents_KeepTheirClockTime_WhenTheClocksChange()
    {
        List<CalendarItem> items = Read(Event(
            "DTSTART;TZID=America/New_York:20270308T090000\nDTEND;TZID=America/New_York:20270308T093000\nRRULE:FREQ=WEEKLY;COUNT=2\nSUMMARY:Standup"),
            "2027-03-01", "2027-04-01"); // the clocks change on March 14
        Assert.Equal(new[] { 9, 9 }, items.Select(i => i.Start.Hour));
    }

    [Fact]
    public void IncludesWhatIsAlreadyUnderWay_ButNotWhatIsOverOrCancelled()
    {
        string events = string.Join("\n",
            Event("DTSTART;VALUE=DATE:20261230\nDTEND;VALUE=DATE:20270103\nSUMMARY:Holiday"),
            Event("DTSTART;VALUE=DATE:20261230\nDTEND;VALUE=DATE:20270101\nSUMMARY:Over"),
            Event("DTSTART:20270110T150000Z\nDTEND:20270110T160000Z\nSTATUS:CANCELLED\nSUMMARY:Cancelled"));
        Assert.Equal("Holiday", Assert.Single(Read(events)).Title);
    }

    [Fact]
    public void ABrokenEvent_DoesNotLoseTheOthers()
    {
        string events = string.Join("\n",
            Event("DTSTART;VALUE=DATE:20270105\nRRULE:FREQ=YEARLY;BYMONTH=2;BYMONTHDAY=30\nSUMMARY:Never"),
            Event("DTSTART;VALUE=DATE:20270106\nSUMMARY:Fine"));
        Assert.Contains(Read(events), i => i.Title == "Fine");
    }

    [Fact]
    public void SomethingElse_IsNotACalendar() =>
        Assert.Throws<FormatException>(() => CalendarReader.Read("<html>Sign in</html>", Source, DateTime.Today, DateTime.Today.AddDays(1)));
}

public class CalendarDownloadTests
{
    [Fact]
    public void Resolve_AcceptsWebLinksAndFiles()
    {
        Assert.Equal("https://example.com/a.ics?key=1", CalendarDownload.Resolve(" webcal://example.com/a.ics?key=1 ").Web!.AbsoluteUri);
        Assert.Equal("https://example.com/a.ics", CalendarDownload.Resolve("https://example.com/a.ics").Web!.AbsoluteUri);
        Assert.Equal(@"C:\Calendars\home.ics", CalendarDownload.Resolve("\"C:\\Calendars\\home.ics\"").File);
        Assert.Equal(@"\\server\share\home.ics", CalendarDownload.Resolve(@"\\server\share\home.ics").File);
    }

    [Fact]
    public async Task Get_DownloadsFromTheWeb_AndExplainsWhatWentWrong()
    {
        // A tiny web server on this PC: one calendar, and "not found" for anything else.
        using var server = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        server.Start();
        string address = $"http://127.0.0.1:{((System.Net.IPEndPoint)server.LocalEndpoint).Port}/";
        Task serving = Task.Run(async () =>
        {
            for (int i = 0; i < 2; i++)
            {
                using System.Net.Sockets.TcpClient client = await server.AcceptTcpClientAsync();
                await using System.Net.Sockets.NetworkStream stream = client.GetStream();
                using var reader = new StreamReader(stream);
                bool found = (await reader.ReadLineAsync())!.Contains("/good.ics");
                while (!string.IsNullOrEmpty(await reader.ReadLineAsync())) { }
                string body = found ? "BEGIN:VCALENDAR caf\u00e9" : "secret";
                byte[] bytes = System.Text.Encoding.UTF8.GetBytes(
                    $"HTTP/1.1 {(found ? "200 OK" : "404 Not Found")}\r\nContent-Type: text/calendar; charset=utf-8\r\n" +
                    $"Content-Length: {System.Text.Encoding.UTF8.GetByteCount(body)}\r\nConnection: close\r\n\r\n{body}");
                await stream.WriteAsync(bytes);
            }
        });

        Assert.Equal("BEGIN:VCALENDAR caf\u00e9", await CalendarDownload.GetAsync(address + "good.ics", CancellationToken.None));
        var ex = await Assert.ThrowsAsync<CalendarException>(() => CalendarDownload.GetAsync(address + "private-key", CancellationToken.None));
        Assert.DoesNotContain("private-key", ex.Message);
        await serving;

        server.Stop();
        ex = await Assert.ThrowsAsync<CalendarException>(() => CalendarDownload.GetAsync(address + "good.ics", CancellationToken.None));
        Assert.Contains("couldn't be reached", ex.Message);
    }

    [Theory]
    [InlineData("home.ics")]
    [InlineData("ftp://example.com/a.ics")]
    [InlineData("secret words")]
    public void Resolve_RefusesAnythingElse_WithoutRepeatingIt(string link)
    {
        var ex = Assert.Throws<CalendarException>(() => CalendarDownload.Resolve(link));
        Assert.DoesNotContain(link, ex.Message);
    }
}

public sealed class CalendarFeedsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "fs-calendars-" + Guid.NewGuid().ToString("N"));
    private static readonly CalendarSource Home = new() { Name = "Home", Link = "https://example.com/home.ics" };
    private static readonly CalendarSource Work = new() { Name = "Work", Link = "https://example.com/work.ics" };

    public void Dispose()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    private static string Ics(string title) =>
        $"BEGIN:VCALENDAR\r\nVERSION:2.0\r\nBEGIN:VEVENT\r\nUID:{title}\r\nDTSTART;VALUE=DATE:{DateTime.Today:yyyyMMdd}\r\nSUMMARY:{title}\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";

    private static Task<string> Good(string link, CancellationToken _) => Task.FromResult(Ics(link.Contains("home") ? "At home" : "At work"));

    [Fact]
    public async Task ACalendarThatFails_KeepsItsEvents_AndSaysWhy()
    {
        bool workFails = false;
        var feeds = new CalendarFeeds(new[] { Home, Work }, _folder, (link, ct) =>
            workFails && link == Work.Link ? throw new CalendarException("No answer.") : Good(link, ct));
        await feeds.RefreshAsync();
        workFails = true;
        await feeds.RefreshAsync();

        Assert.Equal(new[] { "At home", "At work" }, feeds.Snapshot.Items.Select(i => i.Title).Order());
        Assert.Equal(new[] { null, "No answer." }, feeds.Snapshot.Calendars.Select(c => c.Problem));
    }

    [Fact]
    public async Task SavedCopies_AreUsedAtTheNextStart_AndDeletedWithTheirCalendar()
    {
        await new CalendarFeeds(new[] { Home, Work }, _folder, Good).RefreshAsync();
        Assert.Equal(2, Directory.GetFiles(_folder).Length);
        Assert.DoesNotContain(Directory.GetFiles(_folder), f => f.Contains("example"));

        var next = new CalendarFeeds(new[] { Home }, _folder, (_, _) => throw new CalendarException("Offline"));
        next.LoadSaved();
        Assert.Equal("At home", Assert.Single(next.Snapshot.Items).Title);
        Assert.NotNull(next.Snapshot.Calendars[0].Updated);
        Assert.Single(Directory.GetFiles(_folder));
    }
}

public class CalendarPagesTests
{
    private static readonly DateOnly Wednesday = new(2027, 1, 6);

    private static CalendarItem Item(string title, string start, string end, bool allDay = false) =>
        new("Home", "#4F9CF0", title, "", "", DateTime.Parse(start), DateTime.Parse(end), allDay);

    [Fact]
    public void Weeks_StartWithThisWeek_OnTheChosenDay()
    {
        var settings = new CalendarSettings { FutureWeeks = 2 };
        Assert.Equal(new CalendarPage(new(2027, 1, 3), 3, null), CalendarPages.Page(settings, Wednesday, 0));
        settings.WeekStart = DayOfWeek.Monday;
        Assert.Equal(new CalendarPage(new(2027, 1, 4), 3, null), CalendarPages.Page(settings, Wednesday, 0));
        Assert.Equal(new DateOnly(2026, 12, 28), CalendarPages.Page(settings, Wednesday, -1).First);
        Assert.Equal(new DateOnly(2027, 1, 4), CalendarPages.StartOfWeek(new(2027, 1, 10), DayOfWeek.Monday));
    }

    [Fact]
    public void Month_CoversTheWholeMonth_AndScrollsByMonths()
    {
        var settings = new CalendarSettings { Range = CalendarRange.Month };
        Assert.Equal(new CalendarPage(new(2026, 12, 27), 6, new(2027, 1, 1)), CalendarPages.Page(settings, Wednesday, 0));
        CalendarPage february = CalendarPages.Page(settings, Wednesday, 1);
        Assert.Equal(new CalendarPage(new(2027, 1, 31), 5, new(2027, 2, 1)), february);
        Assert.True(february.Last >= new DateOnly(2027, 2, 28));
    }

    [Fact]
    public void MonthNames_ShowWhereTwoMonthsMeet()
    {
        var page = new CalendarPage(new(2027, 2, 14), 4, null);
        DateOnly[] named = Enumerable.Range(0, 28).Select(page.First.AddDays).Where(d => CalendarPages.NamesMonth(page, d)).ToArray();
        Assert.Equal(new DateOnly[] { new(2027, 2, 14), new(2027, 2, 28), new(2027, 3, 1) }, named);
    }

    [Fact]
    public void Scrolling_StopsWhereTheEventsDo()
    {
        foreach (CalendarRange range in Enum.GetValues<CalendarRange>())
        {
            var settings = new CalendarSettings { Range = range };
            int first = CalendarPages.ClampOffset(settings, Wednesday, -1000), last = CalendarPages.ClampOffset(settings, Wednesday, 1000);
            Assert.True(CalendarPages.Page(settings, Wednesday, first).First >= Wednesday.AddMonths(-CalendarFeeds.MonthsBack));
            Assert.True(CalendarPages.Page(settings, Wednesday, last).Last <= Wednesday.AddMonths(CalendarFeeds.MonthsAhead));
            Assert.Equal(0, CalendarPages.ClampOffset(settings, Wednesday, 0));
        }
    }

    [Fact]
    public void Week_PutsLongEventsFirst_AndNeverOverlaps()
    {
        CalendarItem trip = Item("Trip", "2027-01-01", "2027-01-06", allDay: true);     // from the week before, through Tuesday
        CalendarItem dentist = Item("Dentist", "2027-01-05 09:00", "2027-01-05 10:00"); // Tuesday: under the trip
        CalendarItem dinner = Item("Dinner", "2027-01-07 18:00", "2027-01-07 20:00");   // Thursday: the first line is free
        CalendarItem party = Item("Party", "2027-01-09 20:00", "2027-01-10 01:00");     // past midnight, into the next week
        CalendarItem later = Item("Later", "2027-01-10", "2027-01-11", allDay: true);

        List<WeekEntry> week = CalendarPages.Week(new[] { dentist, dinner, trip, party, later }, new(2027, 1, 3));

        Assert.Equal(new WeekEntry(trip, 0, 3, 0, true, false), week.Single(e => e.Item == trip));
        Assert.Equal(new WeekEntry(dentist, 2, 1, 1, false, false), week.Single(e => e.Item == dentist));
        Assert.Equal(new WeekEntry(dinner, 4, 1, 0, false, false), week.Single(e => e.Item == dinner));
        Assert.Equal(new WeekEntry(party, 6, 1, 0, false, true), week.Single(e => e.Item == party));
        Assert.DoesNotContain(week, e => e.Item == later);
    }

    [Fact]
    public void Fit_CountsWhatDoesNotFit_AndKeepsAFullDayWhole()
    {
        var items = new List<CalendarItem>();
        for (int i = 0; i < 5; i++)
            items.Add(Item($"Monday {i}", $"2027-01-04 {9 + i:00}:00", $"2027-01-04 {10 + i:00}:00"));
        for (int i = 0; i < 3; i++)
            items.Add(Item($"Friday {i}", $"2027-01-08 {9 + i:00}:00", $"2027-01-08 {10 + i:00}:00"));

        (IReadOnlyList<WeekEntry> shown, int[] more) = CalendarPages.Fit(CalendarPages.Week(items, new(2027, 1, 3)), 3);

        Assert.Equal(new[] { 0, 3, 0, 0, 0, 0, 0 }, more); // Monday: 2 shown and "+3 more"
        Assert.Equal(2, shown.Count(e => e.Column == 1));
        Assert.Equal(3, shown.Count(e => e.Column == 5));  // Friday's 3 just fit
    }

    [Fact]
    public void Week_FollowsTheOrderOfTheCalendars_ButKeepsTimesInOrder()
    {
        CalendarItem low = Item("Low, long", "2027-01-04", "2027-01-07", allDay: true) with { Order = 1 };
        CalendarItem high = Item("High, short", "2027-01-04", "2027-01-05", allDay: true);
        CalendarItem early = Item("Early", "2027-01-04 08:00", "2027-01-04 09:00") with { Order = 1 };
        CalendarItem tieLow = Item("Tie, low", "2027-01-04 10:00", "2027-01-04 12:00") with { Order = 1 };
        CalendarItem tieHigh = Item("Tie, high", "2027-01-04 10:00", "2027-01-04 11:00");

        List<WeekEntry> week = CalendarPages.Week(new[] { tieLow, early, low, tieHigh, high }, new(2027, 1, 3));

        Assert.Equal(new[] { high, low, early, tieHigh, tieLow }, week.OrderBy(e => e.Line).Select(e => e.Item));
    }

    [Fact]
    public void Arrange_WrapsTitles_UnlessThatWouldHideAnEvent()
    {
        var items = new List<CalendarItem>();
        for (int i = 0; i < 3; i++)
            items.Add(Item($"Monday {i}", $"2027-01-04 {9 + i:00}:00", $"2027-01-04 {10 + i:00}:00"));
        items.Add(Item("Friday", "2027-01-08 09:00", "2027-01-08 10:00"));

        (_, IReadOnlyList<WeekEntry> roomy, int[] none) = CalendarPages.Arrange(items, new(2027, 1, 3), 6, _ => 2);
        Assert.Equal(new[] { 0, 2, 4 }, roomy.Where(e => e.Column == 1).Select(e => e.Line));
        Assert.All(none, n => Assert.Equal(0, n));

        // Monday's last two give up their second line; Friday has room.
        (_, IReadOnlyList<WeekEntry> tight, none) = CalendarPages.Arrange(items, new(2027, 1, 3), 4, _ => 2);
        Assert.Equal(new[] { (0, 2), (2, 1), (3, 1) }, tight.Where(e => e.Column == 1).Select(e => (e.Line, e.Lines)));
        Assert.Equal(2, tight.Single(e => e.Column == 5).Lines);
        Assert.All(none, n => Assert.Equal(0, n));

        (_, IReadOnlyList<WeekEntry> full, int[] more) = CalendarPages.Arrange(items, new(2027, 1, 3), 2, _ => 2);
        Assert.Equal(2, more[1]);
        Assert.Equal(1, full.Single(e => e.Column == 1).Lines);
    }

    [Fact]
    public void BreakAnywhere_KeepsCharactersWhole_AndSpacesOnTheirLine() =>
        Assert.Equal("a\u200Bb \u200Bc\u200B👨‍👩‍👧\u200Bé", CalendarPages.BreakAnywhere("ab c👨‍👩‍👧é"));

    [Fact]
    public void Agenda_StartsWithWhatIsOnNow()
    {
        CalendarItem trip = Item("Trip", "2027-01-01", "2027-01-09", allDay: true);
        CalendarItem over = Item("Over", "2027-01-05 09:00", "2027-01-05 10:00");
        CalendarItem next = Item("Next", "2027-01-07 09:00", "2027-01-07 10:00");
        (IReadOnlyList<CalendarItem> items, int now) = CalendarPages.Agenda(new[] { trip, over, next }, new DateTime(2027, 1, 6, 12, 0, 0));
        Assert.Equal(new[] { over, trip, next }, items);
        Assert.Equal(1, now);
    }
}

public class CalendarScheduleTests
{
    private static readonly DateTime Start = new(2027, 1, 6, 12, 0, 0);

    [Fact]
    public void ComesUpAndGoesAway_OnTime()
    {
        var schedule = new CalendarSchedule(TimeSpan.FromMinutes(10), TimeSpan.FromSeconds(30), Start);
        Assert.False(schedule.Tick(Start.AddMinutes(9), inUse: false, ready: true));
        Assert.True(schedule.Tick(Start.AddMinutes(10), false, true));
        Assert.True(schedule.IsShowing);
        Assert.False(schedule.Tick(Start.AddMinutes(10).AddSeconds(29), false, true));
        Assert.True(schedule.Tick(Start.AddMinutes(10).AddSeconds(30), false, true));
        Assert.False(schedule.IsShowing);
    }

    [Fact]
    public void WaitsWhileSomeoneIsUsingIt_AndUntilThereIsSomethingToShow()
    {
        var schedule = new CalendarSchedule(TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(30), Start);
        Assert.False(schedule.Tick(Start.AddMinutes(5), inUse: true, ready: true));
        Assert.False(schedule.Tick(Start.AddMinutes(7), inUse: false, ready: false));
        Assert.True(schedule.Tick(Start.AddMinutes(7).AddSeconds(1), false, true));
        Assert.False(schedule.Tick(Start.AddMinutes(20), inUse: true, ready: true)); // being looked at: stays
        Assert.True(schedule.IsShowing);
        Assert.True(schedule.Tick(Start.AddMinutes(21), false, true));
    }

    [Fact]
    public void Never_OnlyShowsWhenAsked()
    {
        var schedule = new CalendarSchedule(TimeSpan.Zero, TimeSpan.FromSeconds(30), Start);
        Assert.False(schedule.Tick(Start.AddHours(5), false, true));
        schedule.Show(Start.AddHours(5));
        Assert.True(schedule.Tick(Start.AddHours(5).AddSeconds(31), false, true));
        Assert.False(schedule.IsShowing);
    }
}

public class CalendarSettingsTests
{
    [Fact]
    public void Defaults_AreValid_AndShowNothingWithoutACalendar()
    {
        var s = new AppSettings();
        s.Normalize();
        Assert.Empty(s.Calendar.Sources);
        Assert.Equal((10, 30, true, true), (s.Calendar.EveryMinutes, s.Calendar.ShowSeconds, s.Calendar.ShowCalendar, s.Calendar.ShowAgenda));
    }

    [Fact]
    public void Normalize_RepairsBadValues()
    {
        var c = new CalendarSettings
        {
            Sources = { new() { Link = " https://example.com/a.ics ", Color = "red" }, new() { Name = "No link" } },
            EveryMinutes = -5, ShowSeconds = 0, FutureWeeks = 99, DetailFontPercent = 1000, AgendaWidthPercent = 90,
            WeekStart = DayOfWeek.Friday, TextColor = "#abcdef", TodayColor = "nope",
        };
        c.Normalize();
        CalendarSource source = Assert.Single(c.Sources);
        Assert.Equal(("Calendar 1", "https://example.com/a.ics", CalendarSettings.SourceColors[0]), (source.Name, source.Link, source.Color));
        Assert.Equal((0, 5, 7, 200, 50), (c.EveryMinutes, c.ShowSeconds, c.FutureWeeks, c.DetailFontPercent, c.AgendaWidthPercent));
        Assert.Equal(DayOfWeek.Sunday, c.WeekStart);
        Assert.Equal(("#ABCDEF", new CalendarSettings().TodayColor), (c.TextColor, c.TodayColor));
    }

    [Theory]
    [InlineData("#000000", "#0D0D0D")]
    [InlineData("#14181F", "#20242A")]
    [InlineData("#FFFFFF", "#F2F2F2")] // can't get lighter
    public void OddMonths_AreASlightlyDifferentShade(string background, string expected) =>
        Assert.Equal(expected, new CalendarSettings { BackgroundColor = background }.OddMonthBackground());

    [Fact]
    public void Clone_DoesNotShareCalendars()
    {
        var s = new AppSettings { Calendar = { Sources = { new() { Name = "Home", Link = "x" } } } };
        s.Clone().Calendar.Sources[0].Name = "Changed";
        Assert.Equal("Home", s.Calendar.Sources[0].Name);
    }
}
