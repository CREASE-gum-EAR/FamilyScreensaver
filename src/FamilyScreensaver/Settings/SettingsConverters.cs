using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace FamilyScreensaver.Settings;

/// <summary>A minutes slider's label: "never" at 0, otherwise "15 min".</summary>
public sealed class MinutesOrNeverConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is double minutes && Math.Round(minutes) > 0
            ? string.Format(culture, "{0:0} min", minutes)
            : "never";

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

/// <summary>The number of splits in a cascade, with how many photos that ends with: "4 (16 photos)".</summary>
public sealed class CascadeLevelsConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is double levels ? string.Format(culture, "{0:0} ({1:N0} photos)", levels, 1 << (int)Math.Round(levels)) : "";

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

/// <summary>A caption font choice: <see cref="Value"/> is saved ("" = default), shown in its own font.</summary>
public sealed record FontChoice(string Value, string Label, FontFamily Preview);
