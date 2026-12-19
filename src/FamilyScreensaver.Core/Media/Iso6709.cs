using System.Globalization;
using System.Text.RegularExpressions;

namespace FamilyScreensaver.Core.Media;

/// <summary>
/// Parses the ISO 6709 location strings videos use, e.g. "+35.5951-082.5515+000.000/" or
/// "+35.5951-082.5515/". Only the decimal-degrees form is supported (that's what phones write).
/// </summary>
public static partial class Iso6709
{
    [GeneratedRegex(@"^\s*([+-]\d{1,2}(?:\.\d+)?)([+-]\d{1,3}(?:\.\d+)?)")]
    private static partial Regex Pattern();

    public static bool TryParse(string? text, out double latitude, out double longitude)
    {
        latitude = longitude = 0;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        Match m = Pattern().Match(text);
        if (!m.Success)
            return false;

        if (!double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out latitude) ||
            !double.TryParse(m.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out longitude))
            return false;

        return GeoValidation.IsUsable(latitude, longitude);
    }
}

public static class GeoValidation
{
    /// <summary>In range and not (0, 0), which cameras write when they have no fix.</summary>
    public static bool IsUsable(double latitude, double longitude) =>
        latitude is >= -90 and <= 90 &&
        longitude is >= -180 and <= 180 &&
        !(Math.Abs(latitude) < 1e-6 && Math.Abs(longitude) < 1e-6);
}
