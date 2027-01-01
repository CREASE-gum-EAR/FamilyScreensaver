using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using FamilyScreensaver.Core.Media;

namespace FamilyScreensaver.Layouts;

/// <summary>
/// Text cards that sit among the photos: the time now (every style, if <c>ShowClock</c> is on), and where and
/// when a moment was (Time &amp; Place Moments). Lines break only where it reads well and otherwise shrink, so
/// text is never cut off. Cards can't be selected.
/// </summary>
internal static class TextCards
{
    /// <summary>Shape (width / height) of the clock card: a narrow portrait, so it takes little room from the photos.</summary>
    public const double ClockAspect = 0.72;

    private const double MinShrink = 0.75; // a place or time range shrinks this far before it takes two lines

    private static readonly Brush PlaceBackground = WpfHelpers.Freeze(new SolidColorBrush(Color.FromRgb(0x1F, 0x2A, 0x3A)));
    private static readonly Brush ClockBackground = WpfHelpers.Freeze(new SolidColorBrush(Color.FromRgb(0x1B, 0x1B, 0x1F)));
    private static readonly Brush Soft = WpfHelpers.Freeze(new SolidColorBrush(Color.FromArgb(0xD8, 0xFF, 0xFF, 0xFF)));

    /// <summary>"Asheville, NC", "Saturday", "Jun 14, 2014", "2:10 PM – 4:45 PM", one above the other.</summary>
    public static FrameworkElement Place(string? place, IReadOnlyList<MediaItem> items, double width, double height, LayoutServices services)
    {
        FontFamily font = Font(services);
        double size = Size(width, height, services), room = Room(width, height);
        var lines = new StackPanel();
        if (place is not null)
            lines.Children.Add(Line(SplitNearMiddle(place), size * 1.2, FontWeights.SemiBold, Brushes.White, font, room));
        (string[] day, string[]? time) = When(items);
        for (int i = 0; i < day.Length; i++)
        {
            FrameworkElement line = place is null
                ? Line(new[] { day[i] }, size * 1.2, FontWeights.SemiBold, Brushes.White, font, room)
                : Line(new[] { day[i] }, size, FontWeights.Normal, Soft, font, room);
            line.Margin = new Thickness(0, i == 0 && place is not null ? size * 0.3 : 0, 0, 0);
            lines.Children.Add(line);
        }
        if (time is not null)
        {
            FrameworkElement hours = Line(time, size, FontWeights.Normal, Soft, font, room);
            hours.Margin = new Thickness(0, size * 0.3, 0, 0);
            lines.Children.Add(hours);
        }
        return Card(lines, width, height, PlaceBackground);
    }

    /// <summary>"9:44 PM", "Thursday", "Dec 31", one above the other. Keeps itself right for as long as it's on screen, paused or not.</summary>
    public static FrameworkElement Clock(double width, double height, LayoutServices services)
    {
        FontFamily font = Font(services);
        double size = Size(width, height, services);
        TextBlock time = Text("", size * 1.6, FontWeights.SemiBold, Brushes.White, font);
        TextBlock weekday = Text("", size, FontWeights.Normal, Soft, font);
        TextBlock date = Text("", size, FontWeights.Normal, Soft, font);
        var lines = new StackPanel();
        foreach (TextBlock line in new[] { time, weekday, date })
            lines.Children.Add(new Viewbox { StretchDirection = StretchDirection.DownOnly, Child = line });
        ((Viewbox)lines.Children[1]).Margin = new Thickness(0, size * 0.25, 0, 0);
        FrameworkElement card = Card(lines, width, height, ClockBackground);

        void Update()
        {
            DateTime now = DateTime.Now;
            CultureInfo c = CultureInfo.CurrentCulture;
            time.Text = now.ToString("t", c); // setting the same text again does nothing
            weekday.Text = now.ToString("dddd", c);
            date.Text = now.ToString("MMM d", c);
        }

        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) => Update();
        card.Loaded += (_, _) => timer.Start();
        card.Unloaded += (_, _) => timer.Stop();
        Update();
        return card;
    }

    private static FontFamily Font(LayoutServices services) => Captions.FontFor(services.Settings.CaptionFont) ?? Captions.DefaultFont;

    private static double Size(double width, double height, LayoutServices services) =>
        Math.Max(1, Math.Min(height / 6, width / 6.5)) * services.CaptionScale;

    private static double Padding(double width, double height) => Math.Min(width, height) * 0.08;

    /// <summary>Width left for text inside the card.</summary>
    private static double Room(double width, double height) => Math.Max(1, width - Padding(width, height) * 2);

    private static FrameworkElement Card(FrameworkElement content, double width, double height, Brush background)
    {
        content.Width = Room(width, height);
        return new Border
        {
            Width = width,
            Height = height,
            Background = background,
            CornerRadius = new CornerRadius(TileVisual.CornerRadius),
            Padding = new Thickness(Padding(width, height)),
            IsHitTestVisible = false,
            Child = new Viewbox { StretchDirection = StretchDirection.DownOnly, Child = content }, // if it's too tall
        };
    }

    /// <summary>
    /// <paramref name="parts"/> on one line if that fits <paramref name="room"/> (shrunk to no less than
    /// <see cref="MinShrink"/>), otherwise one line each. Whatever is still too wide shrinks.
    /// </summary>
    private static FrameworkElement Line(string[] parts, double size, FontWeight weight, Brush ink, FontFamily font, double room)
    {
        TextBlock whole = Text(string.Join(" ", parts), size, weight, ink, font);
        FrameworkElement content = whole;
        if (parts.Length > 1)
        {
            whole.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            if (whole.DesiredSize.Width * MinShrink > room)
            {
                var stack = new StackPanel();
                foreach (string part in parts)
                    stack.Children.Add(Text(part, size, weight, ink, font));
                content = stack;
            }
        }
        return new Viewbox { StretchDirection = StretchDirection.DownOnly, Child = content };
    }

    private static TextBlock Text(string text, double size, FontWeight weight, Brush ink, FontFamily font) => new()
    {
        Text = text,
        FontFamily = font,
        FontSize = size,
        FontWeight = weight,
        Foreground = ink,
        TextAlignment = TextAlignment.Center,
    };

    /// <summary>"San Juan Capistrano, CA" → "San Juan", "Capistrano, CA".</summary>
    private static string[] SplitNearMiddle(string text)
    {
        int best = -1;
        for (int i = text.IndexOf(' '); i >= 0; i = text.IndexOf(' ', i + 1))
        {
            if (best < 0 || Math.Abs(i - text.Length / 2.0) < Math.Abs(best - text.Length / 2.0))
                best = i;
        }
        return best < 0 ? new[] { text } : new[] { text[..best], text[(best + 1)..] };
    }

    /// <summary>The day, a line for each part ("Saturday", "Oct 6, 2026"), and the time of day, which may take two.</summary>
    private static (string[] Day, string[]? Time) When(IReadOnlyList<MediaItem> items)
    {
        DateTime first = items.Min(i => i.Taken), last = items.Max(i => i.Taken);
        CultureInfo c = CultureInfo.CurrentCulture;
        if (first.Date != last.Date)
            return (new[] { first.ToString(first.Year == last.Year ? "MMM d" : "MMM d, yyyy", c) + " –", last.ToString("MMM d, yyyy", c) }, null);
        string[] day = { first.ToString("dddd", c), first.ToString("MMM d, yyyy", c) };
        if (!items.Any(i => i.TakenFromMetadata))
            return (day, null);
        string from = first.ToString("t", c), to = last.ToString("t", c);
        return (day, from == to ? new[] { from } : new[] { from + " –", to });
    }
}
