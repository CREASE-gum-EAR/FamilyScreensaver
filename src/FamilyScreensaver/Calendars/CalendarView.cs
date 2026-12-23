using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Effects;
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
internal sealed class CalendarView : Grid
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

        // The color key and the hints are at the bottom of the agenda; without one, below the calendar.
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
            footer.Margin = new Thickness(Edge, 0, Edge, 8);
            footer.VerticalAlignment = VerticalAlignment.Bottom;
            Children.Add(footer);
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

    // ---------- Weeks ----------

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

    /// <summary>Space above a day's first event.</summary>
    private const double EntryTop = 5;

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

    private const double DotGap = 5;

    /// <summary>From an event's left edge to its text: the dot and <see cref="DotGap"/>.</summary>
    private static double DotColumn(double font) => 4 + font * 0.85;

    /// <summary>Line height of a title over two lines, in font sizes.</summary>
    private const double WrappedLine = 1.3;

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

    // ---------- Agenda ----------

    private FrameworkElement Agenda(CalendarViewState state, Size size, double textScale, bool active)
    {
        double font = 22 * textScale * _settings.AgendaFontPercent / 100.0;
        var pane = new Border
        {
            Width = size.Width, Height = size.Height, Tag = CalendarSpot.AgendaPane, Background = Brushes.Transparent,
            Clip = new RectangleGeometry(new Rect(-ShadeBleed, 0, size.Width + ShadeBleed * 2, size.Height)),
        };
        var list = new StackPanel();
        var footer = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
        if (state.Interactive)
            footer.Children.Add(Hint(state, _settings.ShowCalendar, font * 0.72));
        footer.Children.Add(Legend(state.Snapshot, font * 0.78));
        footer.SetValue(TextBlock.FontFamilyProperty, GetValue(TextBlock.FontFamilyProperty));
        footer.Measure(new Size(size.Width, double.PositiveInfinity));
        pane.Child = new Grid { Children = { list, footer } };
        TextBlock heading = Title(state.AgendaOffset < 0 ? "Earlier" : "Coming up", font * 1.35, active);
        heading.Height = font * 2.1;
        list.Children.Add(heading);
        double left = size.Height - font * 2.1 - footer.DesiredSize.Height - font * 0.5;

        (IReadOnlyList<CalendarItem> items, int now) = CalendarPages.Agenda(state.Snapshot.Items, state.Now);
        DateOnly today = DateOnly.FromDateTime(state.Now);
        DateOnly? shownDay = null;
        bool any = false;
        for (int i = Math.Max(0, now + state.AgendaOffset); i < items.Count; i++)
        {
            CalendarItem item = items[i];
            DateOnly day = i >= now && item.FirstDay < today ? today : item.FirstDay;
            var block = new StackPanel();
            if (day != shownDay)
            {
                bool isToday = day == today;
                double above = any ? font * 0.7 : 0;
                if (isToday || day == today.AddDays(1))
                {
                    block.Children.Add(new Border
                    {
                        Child = Text(isToday ? "Today" : "Tomorrow", font, _text, bold: true),
                        Background = isToday ? _today : _line,
                        CornerRadius = new CornerRadius(4),
                        Padding = new Thickness(font * 0.4, font * 0.12, font * 0.4, font * 0.12),
                        Margin = new Thickness(0, above, 0, 0),
                    });
                    above = font * 0.25;
                }
                TextBlock dayText = Text(DayName(day, today), font * 0.9, isToday ? _todayOutline : _heading, bold: true, wrap: true);
                dayText.Margin = new Thickness(0, above, 0, font * 0.3);
                block.Children.Add(dayText);
                shownDay = day;
            }
            block.Children.Add(AgendaEntry(item, font));
            block.Measure(new Size(size.Width, double.PositiveInfinity));
            left -= block.DesiredSize.Height;
            if (left < 0 && any)
                break;
            // The month's shade reaches a little past the text, without moving it.
            list.Children.Add(new Border
            {
                Child = block, Background = MonthBackground(day), SnapsToDevicePixels = true, // no seams between days
                Margin = new Thickness(-ShadeBleed, 0, -ShadeBleed, 0), Padding = new Thickness(ShadeBleed, 0, ShadeBleed, 0),
            });
            any = true;
        }
        if (!any)
            list.Children.Add(Text("Nothing coming up", font, _heading));
        return pane;
    }

    /// <summary>How far a month's shade reaches past the agenda's sides.</summary>
    private const double ShadeBleed = 6;

    private FrameworkElement AgendaEntry(CalendarItem item, double font)
    {
        TextBlock title = Text(item.Title, font, _text, wrap: true);
        title.MaxHeight = font * 2.6;
        string when = item.LastDay > item.FirstDay
            ? $"Until {item.LastDay.ToString("ddd, MMM d", CultureInfo.CurrentCulture)}"
            : item.AllDay ? "All day" : TimeRange(item);
        string place = item.Place.ReplaceLineEndings(" ");
        TextBlock detail = Text(place.Length > 0 ? $"{when}  ·  {place}" : when, font * 0.78, _heading);
        var lines = new StackPanel();
        lines.Children.Add(title);
        lines.Children.Add(detail);
        return new Border
        {
            Tag = item,
            Background = Brushes.Transparent,
            BorderBrush = Ink(item.Color),
            BorderThickness = new Thickness(font * 0.24, 0, 0, 0),
            Padding = new Thickness(font * 0.5, 1, 0, 1),
            Margin = new Thickness(0, 0, 0, font * 0.45),
            Child = lines,
        };
    }

    // ---------- One event ----------

    private FrameworkElement Box(CalendarItem item)
    {
        double font = 28 * _settings.DetailFontPercent / 100.0;
        Brush color = Ink(item.Color);
        double width = Math.Min(Width - 80, 1000 * Math.Max(1, Math.Min(1.5, _settings.DetailFontPercent / 100.0)));

        var content = new StackPanel { Margin = new Thickness(font * 1.3, font, font * 1.3, font * 0.8) };
        content.Children.Add(Text(item.Calendar, font * 0.85, color, bold: true));
        TextBlock title = Text(item.Title, font * 1.6, _text, bold: true, wrap: true);
        title.MaxHeight = font * 6;
        title.Margin = new Thickness(0, font * 0.2, 0, font * 0.5);
        content.Children.Add(title);
        content.Children.Add(Text(When(item), font, _text, wrap: true));
        if (item.Place.Length > 0)
        {
            TextBlock place = Text(item.Place, font, _text, wrap: true);
            place.MaxHeight = font * 4;
            place.Margin = new Thickness(0, font * 0.4, 0, 0);
            content.Children.Add(place);
        }
        if (item.Notes.Length > 0)
        {
            _notes = new ScrollViewer
            {
                Content = Text(item.Notes, font * 0.8, _heading, wrap: true),
                MaxHeight = Math.Max(font * 3, Height * 0.34),
                VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                Focusable = false,
                Margin = new Thickness(0, font * 0.7, 0, 0),
            };
            content.Children.Add(_notes);
        }

        var buttons = new DockPanel { Margin = new Thickness(0, font * 0.9, 0, 0), LastChildFill = true };
        buttons.Children.Add(BoxButton("‹  Earlier", CalendarSpot.Previous, Dock.Left));
        buttons.Children.Add(BoxButton("Later  ›", CalendarSpot.Next, Dock.Right));
        TextBlock hint = Text("← →  earlier or later   ·   Esc closes", 17, _heading);
        hint.HorizontalAlignment = HorizontalAlignment.Center;
        hint.VerticalAlignment = VerticalAlignment.Center;
        buttons.Children.Add(hint);
        content.Children.Add(buttons);

        var stripe = new Border { Background = color, Height = 12, CornerRadius = new CornerRadius(12, 12, 0, 0) };
        var stack = new StackPanel();
        stack.Children.Add(stripe);
        stack.Children.Add(content);
        var box = new Border
        {
            Tag = CalendarSpot.Box,
            Width = width,
            MaxHeight = Height - 60,
            Background = _background,
            BorderBrush = color,
            BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(14),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = stack,
            Effect = new DropShadowEffect { BlurRadius = 50, ShadowDepth = 0, Opacity = 0.7, Color = Colors.Black },
        };
        return new Border { Tag = CalendarSpot.OutsideBox, Background = new SolidColorBrush(Color.FromArgb(0x90, 0, 0, 0)), Child = box };
    }

    private Border BoxButton(string text, CalendarSpot spot, Dock dock)
    {
        var button = new Border
        {
            Tag = spot, Child = Text(text, 20, _text), Padding = new Thickness(18, 8, 18, 8), CornerRadius = new CornerRadius(8),
            Background = _line, Cursor = System.Windows.Input.Cursors.Hand,
        };
        DockPanel.SetDock(button, dock);
        return button;
    }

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

    // ---------- Pieces ----------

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

    private static SolidColorBrush Ink(string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        brush.Freeze();
        return brush;
    }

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
