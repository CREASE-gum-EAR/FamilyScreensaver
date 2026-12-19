namespace FamilyScreensaver.Core.Settings;

/// <summary>A named spot and a radius around it: home, Grandma's town, a favorite vacation place.</summary>
public sealed class SavedPlace
{
    public const double KmPerMile = 1.609344;

    public string Name { get; set; } = "";

    public double Latitude { get; set; }

    public double Longitude { get; set; }

    /// <summary>Stored in km; Settings shows miles.</summary>
    public double RadiusKm { get; set; } = 20 * KmPerMile;

    public bool IsValid =>
        double.IsFinite(Latitude) && double.IsFinite(Longitude) &&
        Math.Abs(Latitude) <= 90 && Math.Abs(Longitude) <= 180;

    public SavedPlace Clone() => (SavedPlace)MemberwiseClone();
}

/// <summary>Which photos the screensaver starts with, by where they were taken.</summary>
public enum StartLocationView
{
    Everything,

    /// <summary>Only photos taken within the home radius.</summary>
    NearHome,

    /// <summary>Only photos taken outside the home radius.</summary>
    AwayFromHome,

    /// <summary>Only photos taken around the saved place named in <c>StartPlace</c>.</summary>
    AroundPlace,

    /// <summary>Everything except photos taken around the saved place named in <c>StartPlace</c>.</summary>
    NotAroundPlace,
}
