using System.Globalization;
using FamilyScreensaver.Core.Media;
using FamilyScreensaver.Core.Settings;

namespace FamilyScreensaver.Core.Geo;

/// <summary>
/// Shows only items taken inside (or, flipped with N, outside) a circle, or — for G — inside one cluster
/// of photos. Items without GPS never match either way: where they were taken is unknown.
/// </summary>
public sealed record LocationFilter(string Label, double Latitude, double Longitude, double RadiusKm, bool Inside,
    string OppositeLabel)
{
    /// <summary>Radius for "around this photo" (G): 15 miles.</summary>
    public const double AroundHereRadiusKm = 15 * SavedPlace.KmPerMile;

    /// <summary>G: a gap longer than this between photos ends the cluster.</summary>
    public static readonly TimeSpan ClusterGap = TimeSpan.FromHours(1);

    /// <summary>For a G cluster: exactly which items are in it (by path). Null for a plain circle.</summary>
    public IReadOnlySet<string>? Members { get; init; }

    /// <summary>True for the flipped ("away from", "not around") version.</summary>
    public bool IsFlipped => !Inside;

    public bool Matches(MediaItem item)
    {
        if (item.Latitude is not { } lat || item.Longitude is not { } lon)
            return false;
        bool within = Members is { } members
            ? members.Contains(item.Path)
            : ReverseGeocoder.DistanceKm(Latitude, Longitude, lat, lon) <= RadiusKm;
        return within == Inside;
    }

    /// <summary>N: the same place, the other way round (near home ↔ away from home).</summary>
    public LocationFilter Flip() => this with { Inside = !Inside, Label = OppositeLabel, OppositeLabel = Label };

    /// <summary>The un-flipped version.</summary>
    public LocationFilter Unflipped => Inside ? this : Flip();

    public static LocationFilter NearHome(SavedPlace home) =>
        new("Near home", home.Latitude, home.Longitude, home.RadiusKm, Inside: true, "Away from home");

    public static LocationFilter AwayFromHome(SavedPlace home) => NearHome(home).Flip();

    public static LocationFilter Around(string name, double latitude, double longitude, double radiusKm) =>
        new($"Around {name}", latitude, longitude, radiusKm, Inside: true, $"Not around {name}");

    public static LocationFilter Around(SavedPlace place) =>
        Around(place.Name, place.Latitude, place.Longitude, place.RadiusKm);

    /// <summary>
    /// G: the photos taken within <see cref="AroundHereRadiusKm"/> of <paramref name="selected"/> in one
    /// unbroken run — sorted by time, the run stops at the first gap longer than <see cref="ClusterGap"/>
    /// on either side. Null if the selected item has no GPS.
    /// </summary>
    public static LocationFilter? Cluster(MediaItem selected, IEnumerable<MediaItem> library, string placeName)
    {
        if (selected.Latitude is not { } lat || selected.Longitude is not { } lon)
            return null;

        var nearby = new List<MediaItem>();
        bool hasSelected = false;
        foreach (MediaItem item in library)
        {
            if (item.Latitude is not { } itemLat || item.Longitude is not { } itemLon ||
                ReverseGeocoder.DistanceKm(lat, lon, itemLat, itemLon) > AroundHereRadiusKm)
                continue;
            nearby.Add(item);
            hasSelected |= string.Equals(item.Path, selected.Path, StringComparison.OrdinalIgnoreCase);
        }
        if (!hasSelected)
            nearby.Add(selected);
        nearby.Sort((a, b) => a.Taken != b.Taken
            ? a.Taken.CompareTo(b.Taken)
            : string.Compare(a.Path, b.Path, StringComparison.OrdinalIgnoreCase));

        int at = nearby.FindIndex(i => string.Equals(i.Path, selected.Path, StringComparison.OrdinalIgnoreCase));
        int first = at, last = at;
        while (first > 0 && nearby[first].Taken - nearby[first - 1].Taken <= ClusterGap)
            first--;
        while (last < nearby.Count - 1 && nearby[last + 1].Taken - nearby[last].Taken <= ClusterGap)
            last++;

        var members = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = first; i <= last; i++)
            members.Add(nearby[i].Path);

        string when = DateRange(nearby[first].Taken, nearby[last].Taken);
        return new LocationFilter($"{placeName} — {when}", lat, lon, AroundHereRadiusKm, Inside: true,
            $"Not {placeName} — {when}") { Members = members };
    }

    /// <summary>"June 14, 2014", "June 14–16, 2014", "June 30 – July 2, 2014" or "Dec 30, 2014 – Jan 1, 2015".</summary>
    public static string DateRange(DateTime from, DateTime to)
    {
        CultureInfo c = CultureInfo.CurrentCulture;
        if (from.Date == to.Date)
            return from.ToString("MMMM d, yyyy", c);
        if (from.Year != to.Year)
            return $"{from.ToString("MMM d, yyyy", c)} – {to.ToString("MMM d, yyyy", c)}";
        if (from.Month != to.Month)
            return $"{from.ToString("MMMM d", c)} – {to.ToString("MMMM d, yyyy", c)}";
        return $"{from.ToString("MMMM d", c)}–{to.ToString("d, yyyy", c)}";
    }

    /// <summary>What L steps through after "Everything": near home (when a home is set), then each saved place.</summary>
    public static IReadOnlyList<LocationFilter> Cycle(SavedPlace? home, IEnumerable<SavedPlace>? places)
    {
        var cycle = new List<LocationFilter>();
        if (home is { IsValid: true })
            cycle.Add(NearHome(home));
        foreach (SavedPlace place in places ?? Enumerable.Empty<SavedPlace>())
        {
            if (place.IsValid && !string.IsNullOrWhiteSpace(place.Name))
                cycle.Add(Around(place));
        }
        return cycle;
    }

    /// <summary>
    /// The place after <paramref name="current"/> in <paramref name="cycle"/> (un-flipped; the caller
    /// re-applies N); null means "Everything". Everything → first → … → last → Everything. A filter not in
    /// the cycle (e.g. G's cluster) goes back to Everything.
    /// </summary>
    public static LocationFilter? Next(IReadOnlyList<LocationFilter> cycle, LocationFilter? current)
    {
        if (cycle.Count == 0)
            return null;
        if (current is null)
            return cycle[0];
        int index = IndexOf(cycle, current.Unflipped);
        return index < 0 || index == cycle.Count - 1 ? null : cycle[index + 1];
    }

    /// <summary>The filter the screensaver starts with, or null for everything (also when no home is set).</summary>
    public static LocationFilter? ForStart(StartLocationView view, SavedPlace? home) =>
        home is not { IsValid: true } ? null : view switch
        {
            StartLocationView.NearHome => NearHome(home),
            StartLocationView.AwayFromHome => AwayFromHome(home),
            _ => null,
        };

    /// <summary>
    /// The filter the screensaver starts with, from the settings: near / away from home, or around / not
    /// around a saved place. Null for everything, or when that home or place isn't set (any more).
    /// </summary>
    public static LocationFilter? ForStart(AppSettings settings)
    {
        if (settings.StartLocation is not (StartLocationView.AroundPlace or StartLocationView.NotAroundPlace))
            return ForStart(settings.StartLocation, settings.Home);
        SavedPlace? place = settings.Places?.FirstOrDefault(p =>
            p.IsValid && string.Equals(p.Name, settings.StartPlace?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (place is null)
            return null;
        LocationFilter around = Around(place);
        return settings.StartLocation == StartLocationView.NotAroundPlace ? around.Flip() : around;
    }

    private static int IndexOf(IReadOnlyList<LocationFilter> cycle, LocationFilter filter)
    {
        for (int i = 0; i < cycle.Count; i++)
        {
            if (cycle[i] == filter)
                return i;
        }
        return -1;
    }
}
