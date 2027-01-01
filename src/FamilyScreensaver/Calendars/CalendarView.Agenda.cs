using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FamilyScreensaver.Core.Calendars;

namespace FamilyScreensaver.Calendars;

internal sealed partial class CalendarView
{
    /// <summary>How far a month's shade reaches past the agenda's sides.</summary>
    private const double ShadeBleed = 6;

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
        var clock = new Viewbox // as wide as the agenda at most
        {
            Child = TimeNow(state, font * 2.6), StretchDirection = StretchDirection.DownOnly, Height = font * 3.3,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        list.Children.Add(clock);
        TextBlock heading = Title(state.AgendaOffset < 0 ? "Earlier" : "Coming up", font * 1.35, active);
        heading.Height = font * 2.1;
        list.Children.Add(heading);
        double left = size.Height - clock.Height - font * 2.1 - footer.DesiredSize.Height - font * 0.5;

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
}
