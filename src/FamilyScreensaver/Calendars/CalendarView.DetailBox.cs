using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using FamilyScreensaver.Core.Calendars;

namespace FamilyScreensaver.Calendars;

internal sealed partial class CalendarView
{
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
}
