using System.ComponentModel;
using System.Runtime.CompilerServices;
using FamilyScreensaver.Core.Geo;
using FamilyScreensaver.Core.Settings;

namespace FamilyScreensaver.Settings;

/// <summary>Home or a saved place in the settings list, being edited.</summary>
public sealed class PlaceEntry : INotifyPropertyChanged
{
    public const double DefaultHomeRadiusKm = 25 * SavedPlace.KmPerMile;   // 25 miles
    public const double DefaultPlaceRadiusKm = 20 * SavedPlace.KmPerMile;  // 20 miles

    private string _name;
    private double _radiusKm;
    private double? _latitude;
    private double? _longitude;
    private string _whereText = "";

    private PlaceEntry(bool isHome, string name, double radiusKm)
    {
        IsHome = isHome;
        _name = name;
        _radiusKm = radiusKm;
    }

    public static PlaceEntry ForHome(SavedPlace? home)
    {
        var entry = new PlaceEntry(true, "Home", home?.RadiusKm ?? DefaultHomeRadiusKm);
        if (home is { IsValid: true })
            entry.SetLocation(home.Latitude, home.Longitude, null);
        return entry;
    }

    public static PlaceEntry ForPlace(SavedPlace place)
    {
        var entry = new PlaceEntry(false, place.Name, place.RadiusKm);
        entry.SetLocation(place.Latitude, place.Longitude, null);
        return entry;
    }

    public static PlaceEntry NewPlace(string name) => new(false, name, DefaultPlaceRadiusKm);

    public bool IsHome { get; }

    public bool CanRename => !IsHome;

    public string Name
    {
        get => _name;
        set
        {
            if (IsHome || _name == value)
                return;
            _name = value;
            Changed();
            Changed(nameof(Title));
        }
    }

    public string Title => IsHome ? "Home" : (string.IsNullOrWhiteSpace(_name) ? "(no name)" : _name);

    public double RadiusKm
    {
        get => _radiusKm;
        set
        {
            if (_radiusKm == value)
                return;
            _radiusKm = value;
            Changed();
            Changed(nameof(RadiusMiles));
            Changed(nameof(Detail));
        }
    }

    /// <summary>The radius as shown and edited in Settings (stored in km).</summary>
    public double RadiusMiles
    {
        get => _radiusKm / SavedPlace.KmPerMile;
        set
        {
            // The slider snaps to whole miles; don't nudge a stored radius that already shows as this.
            if (Math.Abs(RadiusMiles - value) < 0.01)
                return;
            RadiusKm = value * SavedPlace.KmPerMile;
        }
    }

    public double? Latitude => _latitude;

    public double? Longitude => _longitude;

    public bool HasLocation => _latitude is not null && _longitude is not null;

    /// <summary>The location as shown: a town name, or coordinates.</summary>
    public string WhereText => _whereText;

    public string Detail => HasLocation ? $"{_whereText}  ·  within {RadiusMiles:0} {(Math.Round(RadiusMiles) == 1 ? "mile" : "miles")}" : "Not set";

    /// <summary>Sets the location; <paramref name="label"/> is the town name, or null to show coordinates.</summary>
    public void SetLocation(double latitude, double longitude, string? label)
    {
        _latitude = latitude;
        _longitude = longitude;
        _whereText = label ?? GeoText.FormatCoordinates(latitude, longitude);
        Changed(nameof(Latitude));
        Changed(nameof(Longitude));
        Changed(nameof(HasLocation));
        Changed(nameof(WhereText));
        Changed(nameof(Detail));
    }

    public void ClearLocation()
    {
        _latitude = _longitude = null;
        _whereText = "";
        Changed(nameof(HasLocation));
        Changed(nameof(WhereText));
        Changed(nameof(Detail));
    }

    /// <summary>Replaces coordinates with the nearest town's name, once the place data has loaded.</summary>
    public void NameLocation(ReverseGeocoder geocoder)
    {
        if (_latitude is { } lat && _longitude is { } lon && geocoder.Find(lat, lon) is { } name)
        {
            _whereText = $"near {name}";
            Changed(nameof(WhereText));
            Changed(nameof(Detail));
        }
    }

    public SavedPlace? ToSavedPlace() =>
        _latitude is { } lat && _longitude is { } lon
            ? new SavedPlace { Name = IsHome ? "Home" : _name.Trim(), Latitude = lat, Longitude = lon, RadiusKm = _radiusKm }
            : null;

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Changed([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
