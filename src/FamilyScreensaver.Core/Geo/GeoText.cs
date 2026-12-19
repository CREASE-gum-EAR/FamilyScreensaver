using System.Globalization;
using System.Text.RegularExpressions;

namespace FamilyScreensaver.Core.Geo;

/// <summary>Reading and writing coordinates as text, e.g. pasted from a map app.</summary>
public static partial class GeoText
{
    // "35.5951, -82.5515", "35.5951 -82.5515", "35.5951° N, 82.5515° W", "(35.5951, -82.5515)"
    [GeneratedRegex(
        @"^\s*\(?\s*(?<a>[+-]?\d+(?:\.\d+)?)\s*°?\s*(?<ah>[NSns])?\s*(?:[,;]\s*|\s+)(?<b>[+-]?\d+(?:\.\d+)?)\s*°?\s*(?<bh>[EWew])?\s*\)?\s*$")]
    private static partial Regex CoordinatePattern();

    /// <summary>Parses "latitude, longitude" in decimal degrees (with optional ° and N/S/E/W).</summary>
    public static bool TryParseCoordinates(string? text, out double latitude, out double longitude)
    {
        latitude = longitude = 0;
        if (string.IsNullOrWhiteSpace(text))
            return false;
        Match match = CoordinatePattern().Match(text);
        if (!match.Success)
            return false;

        double lat = double.Parse(match.Groups["a"].Value, CultureInfo.InvariantCulture);
        double lon = double.Parse(match.Groups["b"].Value, CultureInfo.InvariantCulture);
        if (match.Groups["ah"].Success && char.ToUpperInvariant(match.Groups["ah"].Value[0]) == 'S')
            lat = -Math.Abs(lat);
        if (match.Groups["bh"].Success && char.ToUpperInvariant(match.Groups["bh"].Value[0]) == 'W')
            lon = -Math.Abs(lon);
        if (Math.Abs(lat) > 90 || Math.Abs(lon) > 180)
            return false;

        latitude = lat;
        longitude = lon;
        return true;
    }

    /// <summary>"35.5951, -82.5515".</summary>
    public static string FormatCoordinates(double latitude, double longitude) =>
        string.Create(CultureInfo.InvariantCulture, $"{latitude:0.####}, {longitude:0.####}");
}
