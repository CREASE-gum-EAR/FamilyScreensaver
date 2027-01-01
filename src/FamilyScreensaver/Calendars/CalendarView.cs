using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FamilyScreensaver.Core.Calendars;
using FamilyScreensaver.Core.Settings;

namespace FamilyScreensaver.Calendars;

/// <summary>What the calendar shows now. Every screen shows the same, except <see cref="Open"/>'s box.</summary>
/// <param name="PageOffset">Weeks (or months) scrolled in the calendar.</param>
/// <param name="AgendaOffset">Events scrolled in the agenda.</param>
/// <param name="AgendaActive">The keys scroll the agenda, not the calendar.</param>
/// <param name="Open">The event shown in the floating box, if any.</param>
internal sealed record CalendarViewState(CalendarSnapshot Snapshot, DateTime Now, int PageOffset, int AgendaOffset,
    bool AgendaActive, bool Interactive, CalendarItem? Open);

/// <summary>What a click on the calendar can land on, besides an event.</summary>
internal enum CalendarSpot
{
    CalendarPane,
    AgendaPane,
    Box,
    Previous,
    Next,
    OutsideBox,
}

/// <summary>
/// Draws the family calendar on one screen: weeks and/or agenda, and the floating box with one event's
/// details. Sizes are for a screen 1080 high; the whole view is scaled to the real one.
/// </summary>
internal sealed partial class CalendarView : Grid
{
    private const double Edge = 10;

    private readonly CalendarSettings _settings;
    private readonly Brush _text, _heading, _line, _today, _todayOutline, _background, _oddMonth;
    private ScrollViewer? _notes;

    public CalendarView(CalendarSettings settings, FontFamily font)
    {
        _settings = settings;
        _background = Ink(settings.BackgroundColor);
        _oddMonth = Ink(settings.OddMonthBackground());
        _text = Ink(settings.TextColor);
        _heading = Ink(settings.HeadingColor);
        _line = Ink(settings.LineColor);
        _today = Ink(settings.TodayColor);
        _todayOutline = Ink(settings.TodayOutlineColor);
        Background = _background;
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Top;
        SetValue(TextBlock.FontFamilyProperty, font);
    }

    /// <summary>Draws <paramref name="state"/> on a screen of <paramref name="screen"/> size.</summary>
    public void Render(CalendarViewState state, Size screen)
    {
        Children.Clear();
        _notes = null;
        double scale = Math.Max(0.5, Math.Min(screen.Width, screen.Height) / 1080);
        LayoutTransform = new ScaleTransform(scale, scale);
        Width = screen.Width / scale;
        Height = screen.Height / scale;

        // The time is at the top of the agenda, the color key and the hints at its bottom; without one, below the calendar.
        double footerHeight = _settings.ShowAgenda ? 0 : 34;
        var area = new Size(Width - Edge * 2, Height - Edge * 2 - footerHeight);
        var panes = new Grid { Margin = new Thickness(Edge, Edge, Edge, 0), Width = area.Width, Height = area.Height, VerticalAlignment = VerticalAlignment.Top };
        Children.Add(panes);

        bool both = _settings.ShowCalendar && _settings.ShowAgenda;
        if (!both)
        {
            panes.Children.Add(_settings.ShowAgenda
                ? Agenda(state, new Size(Math.Min(area.Width, 1300), area.Height), 1.25, false)
                : Weeks(state, area, false));
        }
        else
        {
            // Side by side; on an upright screen, one above the other.
            const double gap = 20;
            bool upright = Height > Width;
            bool agendaFirst = _settings.AgendaSide == AgendaSide.Left;
            Size agendaSize = upright ? new Size(area.Width, area.Height * 0.36) : new Size(Width * _settings.AgendaWidthPercent / 100.0, area.Height);
            Size weeksSize = upright ? new Size(area.Width, area.Height - agendaSize.Height - gap) : new Size(area.Width - agendaSize.Width - gap, area.Height);
            FrameworkElement agenda = Agenda(state, agendaSize, 1, state.Interactive && state.AgendaActive);
            FrameworkElement weeks = Weeks(state, weeksSize, state.Interactive && !state.AgendaActive);
            Place(agenda, agendaFirst);
            Place(weeks, !agendaFirst);
            panes.Children.Add(agenda);
            panes.Children.Add(weeks);

            void Place(FrameworkElement pane, bool first)
            {
                pane.HorizontalAlignment = upright || first ? HorizontalAlignment.Left : HorizontalAlignment.Right;
                pane.VerticalAlignment = !upright || first ? VerticalAlignment.Top : VerticalAlignment.Bottom;
            }
        }

        if (!_settings.ShowAgenda)
        {
            FrameworkElement footer = state.Interactive ? Hint(state, false, 18) : Legend(state.Snapshot, 17);
            footer.HorizontalAlignment = state.Interactive ? HorizontalAlignment.Center : HorizontalAlignment.Left;
            footer.Height = footerHeight;
            footer.Margin = new Thickness(Edge, 0, Edge + 140, 8); // clear of the time
            footer.VerticalAlignment = VerticalAlignment.Bottom;
            Children.Add(footer);
            TextBlock time = TimeNow(state, 26);
            time.HorizontalAlignment = HorizontalAlignment.Right;
            time.VerticalAlignment = VerticalAlignment.Bottom;
            time.Margin = new Thickness(0, 0, Edge, 5);
            Children.Add(time);
        }

        if (state.Open is { } open)
            Children.Add(Box(open));
    }

    /// <summary>The event or <see cref="CalendarSpot"/> at <paramref name="point"/> (in this view), and the pane it's in.</summary>
    public (object? Hit, CalendarSpot? Pane) HitAt(Point point)
    {
        object? hit = null;
        for (DependencyObject? o = VisualTreeHelper.HitTest(this, point)?.VisualHit; o is not null && o != this; o = VisualTreeHelper.GetParent(o))
        {
            object? tag = (o as FrameworkElement)?.Tag;
            hit ??= tag;
            if (tag is CalendarSpot.CalendarPane or CalendarSpot.AgendaPane)
                return (hit, (CalendarSpot)tag);
        }
        return (hit, null);
    }

    /// <summary>Scrolls long notes in the event's box.</summary>
    public void ScrollNotes(double lines) => _notes?.ScrollToVerticalOffset(_notes.VerticalOffset + lines * 40);

    // ---------- Footer ----------

    /// <summary>Which color is which calendar, and how old the events are when a calendar can't be updated.</summary>
    private FrameworkElement Legend(CalendarSnapshot snapshot, double font)
    {
        var line = new WrapPanel();
        for (int i = 0; i < _settings.Sources.Count; i++)
        {
            CalendarSource source = _settings.Sources[i];
            string text = source.Name;
            if (i < snapshot.Calendars.Count && snapshot.Calendars[i] is { Problem: not null } status)
                text += status.Updated is { } updated
                    ? $" (last updated {updated.ToString("MMM d, ", CultureInfo.CurrentCulture)}{updated.ToString("t", CultureInfo.CurrentCulture)})"
                    : " (can't be reached)";
            var swatch = new Border
            {
                Width = font * 0.8, Height = font * 0.8, CornerRadius = new CornerRadius(font * 0.22), Background = Ink(source.Color),
                Margin = new Thickness(0, 0, font * 0.45, 0), VerticalAlignment = VerticalAlignment.Center,
            };
            DockPanel.SetDock(swatch, Dock.Left);
            TextBlock name = Text(text, font, _heading);
            name.VerticalAlignment = VerticalAlignment.Center;
            line.Children.Add(new DockPanel { Margin = new Thickness(0, font * 0.3, font * 1.4, 0), Children = { swatch, name } });
        }
        return line;
    }

    /// <summary>The keys, and once it's scrolled, which dates the calendar shows.</summary>
    private FrameworkElement Hint(CalendarViewState state, bool both, double font)
    {
        string text = "Paused  ·  ↑ ↓ or [ ] scroll" + (both ? "  ·  ← → calendar or agenda" : "") +
            "  ·  Click an event (or Enter) for details  ·  K photos  ·  Space resume";
        if (_settings.ShowCalendar && state.PageOffset != 0)
        {
            CalendarPage page = CalendarPages.Page(_settings, DateOnly.FromDateTime(state.Now), state.PageOffset);
            text = (page.Month is { } month
                ? month.ToString("MMMM yyyy", CultureInfo.CurrentCulture)
                : $"{page.First.ToString("MMM d, yyyy", CultureInfo.CurrentCulture)} – {page.Last.ToString("MMM d, yyyy", CultureInfo.CurrentCulture)}") + "  ·  " + text;
        }
        return Text(text, font, _text, wrap: _settings.ShowAgenda);
    }

    // ---------- Shared pieces ----------

    /// <summary>The time now. The view is drawn again every minute.</summary>
    private TextBlock TimeNow(CalendarViewState state, double size) =>
        Text(state.Now.ToString("t", CultureInfo.CurrentCulture), size, _text, bold: true);

    private Brush MonthBackground(DateOnly day) => day.Month % 2 == 1 ? _oddMonth : _background;

    private static Grid Columns()
    {
        var grid = new Grid();
        for (int c = 0; c < 7; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition());
        return grid;
    }

    /// <summary>A pane's title, underlined while the keys scroll that pane.</summary>
    private TextBlock Title(string text, double size, bool active)
    {
        TextBlock title = Text(text, size, _text, bold: true);
        title.VerticalAlignment = VerticalAlignment.Top;
        title.HorizontalAlignment = HorizontalAlignment.Left;
        if (active)
            title.TextDecorations = new TextDecorationCollection { new TextDecoration(TextDecorationLocation.Underline, new Pen(_todayOutline, 3), 4, TextDecorationUnit.Pixel, TextDecorationUnit.Pixel) };
        return title;
    }

    private static TextBlock Text(string text, double size, Brush ink, bool bold = false, bool wrap = false) => new()
    {
        Text = text,
        FontSize = size,
        Foreground = ink,
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
        TextTrimming = TextTrimming.CharacterEllipsis,
    };

    private static SolidColorBrush Ink(string color) =>
        WpfHelpers.Freeze(new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)));

    /// <summary>Black or white, whichever reads better on <paramref name="color"/>.</summary>
    private static Brush InkOn(string color)
    {
        var c = (Color)ColorConverter.ConvertFromString(color);
        return c.R * 0.299 + c.G * 0.587 + c.B * 0.114 > 140 ? Brushes.Black : Brushes.White;
    }

    private static string DayName(DateOnly day, DateOnly today) =>
        day.ToString(day.Year == today.Year ? "dddd, MMMM d" : "dddd, MMMM d, yyyy", CultureInfo.CurrentCulture);

    /// <summary>"3:30p", or "15:30" where the 24-hour clock is used.</summary>
    private static string ShortTime(DateTime time)
    {
        if (!CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern.Contains('t'))
            return time.ToString("H:mm", CultureInfo.InvariantCulture);
        return time.ToString(time.Minute == 0 ? "%h" : "h:mm", CultureInfo.InvariantCulture) + (time.Hour < 12 ? "a" : "p");
    }

    private static string TimeRange(CalendarItem item)
    {
        string start = item.Start.ToString("t", CultureInfo.CurrentCulture);
        return item.End > item.Start ? $"{start} – {item.End.ToString("t", CultureInfo.CurrentCulture)}" : start;
    }

    private static string When(CalendarItem item)
    {
        CultureInfo culture = CultureInfo.CurrentCulture;
        if (item.LastDay == item.FirstDay)
            return $"{item.FirstDay.ToString("dddd, MMMM d, yyyy", culture)}\n{(item.AllDay ? "All day" : TimeRange(item))}";
        const string day = "ddd, MMMM d, yyyy";
        return item.AllDay
            ? $"{item.FirstDay.ToString(day, culture)} – {item.LastDay.ToString(day, culture)}"
            : $"{item.Start.ToString(day, culture)}, {item.Start.ToString("t", culture)} –\n{item.End.ToString(day, culture)}, {item.End.ToString("t", culture)}";
    }
}
