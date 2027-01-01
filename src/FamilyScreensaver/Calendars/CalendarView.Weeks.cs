using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using FamilyScreensaver.Core.Calendars;

namespace FamilyScreensaver.Calendars;

internal sealed partial class CalendarView
{
    /// <summary>Space above a day's first event.</summary>
    private const double EntryTop = 5;

    private const double DotGap = 5;

    /// <summary>Line height of a title over two lines, in font sizes.</summary>
    private const double WrappedLine = 1.3;

    private FrameworkElement Weeks(CalendarViewState state, Size size, bool active)
    {
        double font = 18 * _settings.CalendarFontPercent / 100.0;
        double headingHeight = font * 1.7, lineHeight = font * 1.5;
        DateOnly today = DateOnly.FromDateTime(state.Now);
        CalendarPage page = CalendarPages.Page(_settings, today, state.PageOffset);
        double rowHeight = (size.Height - headingHeight) / page.Weeks;
        int lines = Math.Max(1, (int)((rowHeight - EntryTop - 2) / lineHeight));

        var pane = new Grid { Width = size.Width, Height = size.Height, Tag = CalendarSpot.CalendarPane, Background = Brushes.Transparent };
        pane.RowDefinitions.Add(new RowDefinition { Height = new GridLength(headingHeight) });

        Grid headings = Columns();
        for (int c = 0; c < 7; c++)
        {
            TextBlock name = Text(page.First.AddDays(c).ToString("dddd", CultureInfo.CurrentCulture), font * 0.95, _heading);
            name.Margin = new Thickness(8, 0, 4, 0);
            SetColumn(name, c);
            headings.Children.Add(name);
        }
        pane.Children.Add(headings);
        if (active) // the keys scroll this pane, like the line under the agenda's title
            pane.Children.Add(new Border { Height = 3, Background = _todayOutline, VerticalAlignment = VerticalAlignment.Bottom });

        // "December 31", or "Dec 31" on every day when the full name could be too wide for the column.
        TextBlock widest = Text("September 30", font * 1.05, _text, bold: true);
        widest.FontFamily = (FontFamily)GetValue(TextBlock.FontFamilyProperty);
        widest.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        string monthFormat = widest.DesiredSize.Width <= size.Width / 7 - 12 ? "MMMM d" : "MMM d";

        for (int w = 0; w < page.Weeks; w++)
        {
            DateOnly first = page.First.AddDays(w * 7);
            Grid row = Columns();
            row.ClipToBounds = true;
            bool Outside(DateOnly day) => page.Month is { } m && day.Month != m.Month;

            for (int c = 0; c < 7; c++)
            {
                DateOnly day = first.AddDays(c);
                bool isToday = day == today;
                var cell = new Border
                {
                    BorderBrush = isToday ? _todayOutline : _line,
                    BorderThickness = isToday ? new Thickness(3) : new Thickness(c == 0 ? 0 : 1, 1, 0, 0),
                    CornerRadius = new CornerRadius(isToday ? 6 : 0),
                    Background = isToday ? _today : MonthBackground(day),
                };
                SetColumn(cell, c);
                row.Children.Add(cell);
            }

            (List<WeekEntry> week, IReadOnlyList<WeekEntry> shown, int[] more) = CalendarPages.Arrange(
                state.Snapshot.Items, first, lines, e => FitsOneLine(e, font, size.Width / 7) ? 1 : 2);
            foreach (WeekEntry entry in shown)
            {
                FrameworkElement element = Entry(entry, font);
                element.Height = entry.Lines * lineHeight - 3;
                element.VerticalAlignment = VerticalAlignment.Top;
                element.Margin = new Thickness(entry.FromEarlier ? 0 : 5, EntryTop + entry.Line * lineHeight, entry.GoesOn ? 0 : 5, 0);
                bool outside = Enumerable.Range(entry.Column, entry.Span).All(c => Outside(first.AddDays(c)));
                element.Opacity = outside ? 0.4 : entry.Item.End <= state.Now && entry.Item.Start < state.Now ? 0.6 : 1;
                SetColumn(element, entry.Column);
                SetColumnSpan(element, entry.Span);
                row.Children.Add(element);
            }
            for (int c = 0; c < 7; c++)
            {
                if (more[c] == 0)
                    continue;
                TextBlock text = Text($"+{more[c]} more", font * 0.9, _heading);
                text.Margin = new Thickness(9, EntryTop + (lines - 1) * lineHeight, 4, 0);
                text.VerticalAlignment = VerticalAlignment.Top;
                // Opens the first one that isn't shown; the arrows lead to the rest.
                text.Tag = week.Where(e => !shown.Contains(e) && e.Column <= c && c < e.Column + e.Span).OrderBy(e => e.Item.Start).First().Item;
                SetColumn(text, c);
                row.Children.Add(text);
            }

            // Last, so the numbers lie over events that reach the bottom.
            for (int c = 0; c < 7; c++)
                row.Children.Add(DayNumber(first.AddDays(c), c, more[c] > 0));

            pane.RowDefinitions.Add(new RowDefinition { Height = new GridLength(rowHeight) });
            SetRow(row, w + 1);
            pane.Children.Add(row);
        }
        return pane;

        FrameworkElement DayNumber(DateOnly day, int column, bool besideMore)
        {
            bool isToday = day == today;
            string number = CalendarPages.NamesMonth(page, day)
                ? day.ToString(besideMore ? "MMM d" : monthFormat, CultureInfo.CurrentCulture)
                : day.Day.ToString(CultureInfo.CurrentCulture);
            TextBlock date = Text(number, font * 1.05, isToday ? _text : _heading, bold: isToday);
            date.Opacity = page.Month is { } m && day.Month != m.Month ? 0.45 : 1;
            Brush behind = (isToday ? _today : MonthBackground(day)).Clone();
            behind.Opacity = 0.85; // readable over an event, which still shows through
            var tab = new Border
            {
                Child = date, Background = behind, CornerRadius = new CornerRadius(4), Padding = new Thickness(5, 0, 5, 0),
                Margin = new Thickness(0, 0, 4, 4), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
                IsHitTestVisible = false, // clicks go to the event underneath
            };
            SetColumn(tab, column);
            return tab;
        }
    }

    /// <summary>One event in a week: a filled bar for whole days, otherwise a dot, the time and the title.</summary>
    private FrameworkElement Entry(WeekEntry entry, double font)
    {
        CalendarItem item = entry.Item;
        Brush color = Ink(item.Color);
        bool wraps = entry.Lines > 1;
        var line = new DockPanel { LastChildFill = true };
        if (!item.IsBar)
        {
            // Beside the first line, filling the space before the text up to DotGap.
            double size = DotColumn(font) - DotGap;
            var dot = new Border
            {
                Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Background = color,
                VerticalAlignment = wraps ? VerticalAlignment.Top : VerticalAlignment.Center,
                Margin = new Thickness(0, wraps ? (font * WrappedLine - size) / 2 : 0, DotGap, 0),
            };
            DockPanel.SetDock(dot, Dock.Left);
            line.Children.Add(dot);
        }

        TextBlock text = EntryText(entry, font, wraps);
        text.VerticalAlignment = wraps && !item.IsBar ? VerticalAlignment.Top : VerticalAlignment.Center;
        line.Children.Add(text);

        double left = entry.FromEarlier ? 0 : 4, right = entry.GoesOn ? 0 : 4;
        return new Border
        {
            Tag = item,
            Child = line,
            Background = item.IsBar ? color : Brushes.Transparent,
            CornerRadius = new CornerRadius(left, right, right, left),
            Padding = new Thickness(item.IsBar ? 6 : 0, 0, 4, 0),
        };
    }

    /// <summary>From an event's left edge to its text: the dot and <see cref="DotGap"/>.</summary>
    private static double DotColumn(double font) => 4 + font * 0.85;

    /// <summary>The time, if it has one, and the title. A title that wraps breaks at any character, to fill both lines.</summary>
    private TextBlock EntryText(WeekEntry entry, double font, bool wraps)
    {
        CalendarItem item = entry.Item;
        Brush ink = item.IsBar ? InkOn(item.Color) : _text;
        TextBlock text = Text("", font, ink, wrap: wraps);
        if (!item.AllDay && !entry.FromEarlier)
            text.Inlines.Add(new Run(ShortTime(item.Start) + " ") { FontSize = font * 0.9, Foreground = item.IsBar ? ink : _heading });
        string title = item.Title.ReplaceLineEndings(" ");
        text.Inlines.Add(new Run(wraps ? CalendarPages.BreakAnywhere(title) : title));
        if (wraps)
        {
            text.LineHeight = font * WrappedLine;
            text.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            text.MaxHeight = font * WrappedLine * entry.Lines + 0.5;
        }
        return text;
    }

    private bool FitsOneLine(WeekEntry entry, double font, double dayWidth)
    {
        TextBlock text = EntryText(entry, font, false);
        text.FontFamily = (FontFamily)GetValue(TextBlock.FontFamilyProperty);
        text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        // What Entry and its margins leave for the text.
        double around = (entry.FromEarlier ? 0 : 5) + (entry.GoesOn ? 0 : 5) + (entry.Item.IsBar ? 10 : 4 + DotColumn(font));
        return text.DesiredSize.Width <= dayWidth * entry.Span - around;
    }
}
