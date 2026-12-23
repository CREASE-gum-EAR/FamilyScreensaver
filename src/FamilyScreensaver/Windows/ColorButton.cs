using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using FamilyScreensaver.Core.Settings;

namespace FamilyScreensaver.Windows;

/// <summary>A button showing a color; clicking it offers a palette, or a color code such as #4F9CF0.</summary>
public sealed class ColorButton : Button
{
    public static readonly DependencyProperty ColorProperty = DependencyProperty.Register(
        nameof(Color), typeof(string), typeof(ColorButton),
        new FrameworkPropertyMetadata("#000000", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (o, _) => ((ColorButton)o).ShowColor()));

    // Grays, then hues in rows from dark (backgrounds) to light (text).
    private static readonly string[] Palette =
    {
        "#000000", "#14181F", "#24282F", "#333C48", "#5A6675", "#8A95A3", "#A9B4C2", "#D5DAE1", "#F2F4F7", "#FFFFFF",
        "#4A1F24", "#4A3118", "#453C12", "#1E4023", "#14403E", "#24405F", "#26305E", "#3B2A5C", "#4D2350", "#4A2338",
        "#C0392B", "#D2691E", "#B8960C", "#2E8B40", "#138D88", "#2374C6", "#3F51B5", "#7441B8", "#A23BAA", "#C2356F",
        "#E06C75", "#F28B50", "#E5C04B", "#5CB85C", "#3CB8B2", "#4F9CF0", "#7986E8", "#A57BE0", "#C678DD", "#EC6FA0",
        "#F7B9BE", "#FACDB0", "#F7E6A6", "#B9E3B9", "#ABE3E0", "#B5D7FA", "#C6CCF7", "#D8C6F4", "#E9C5F1", "#F9C4DA",
    };

    private readonly Border _swatch = new()
    {
        Width = 40, Height = 16, CornerRadius = new CornerRadius(3), BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1),
    };

    public ColorButton()
    {
        SetResourceReference(StyleProperty, typeof(Button));
        MinWidth = 60;
        HorizontalAlignment = HorizontalAlignment.Left;
        Content = _swatch;
        ShowColor();
    }

    public string Color
    {
        get => (string)GetValue(ColorProperty);
        set => SetValue(ColorProperty, value);
    }

    private void ShowColor()
    {
        _swatch.Background = Brush(Color);
        AutomationProperties.SetHelpText(this, Color ?? "");
    }

    internal static Brush Brush(string? color) =>
        CalendarSettings.IsColor(color) ? new SolidColorBrush((Color)ColorConverter.ConvertFromString(color!)) : Brushes.Transparent;

    protected override void OnClick()
    {
        base.OnClick();
        var popup = new Popup { PlacementTarget = this, Placement = PlacementMode.Bottom, StaysOpen = false };
        var grid = new UniformGrid { Columns = 10 };
        foreach (string color in Palette)
        {
            var pick = new Button
            {
                MinWidth = 0, Width = 26, Height = 24, Padding = new Thickness(0), Margin = new Thickness(1), ToolTip = color,
                Content = new Border { Width = 20, Height = 18, Background = Brush(color) },
            };
            AutomationProperties.SetName(pick, color);
            pick.Click += (_, _) =>
            {
                Color = color;
                popup.IsOpen = false;
            };
            grid.Children.Add(pick);
        }

        var code = new TextBox { Width = 80, Text = Color, MaxLength = 7 };
        AutomationProperties.SetName(code, "Color code");
        code.TextChanged += (_, _) =>
        {
            string text = code.Text.Trim();
            if (!text.StartsWith('#'))
                text = "#" + text;
            if (CalendarSettings.IsColor(text))
                Color = text.ToUpperInvariant();
        };
        code.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                popup.IsOpen = false;
                e.Handled = true; // don't press OK
            }
        };
        var codeRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 6, 0, 0) };
        codeRow.Children.Add(new TextBlock { Text = "Color code", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        codeRow.Children.Add(code);

        var panel = new StackPanel();
        panel.Children.Add(grid);
        panel.Children.Add(codeRow);
        popup.Child = new Border
        {
            Background = SystemColors.WindowBrush, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), Padding = new Thickness(8), Child = panel,
        };
        popup.IsOpen = true;
    }
}
