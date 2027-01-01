using FamilyScreensaver.Core.Diagnostics;
using FamilyScreensaver.Core.Geo;
using FamilyScreensaver.Core.Media;
using FamilyScreensaver.Core.Settings;
using FamilyScreensaver.Media;

namespace FamilyScreensaver.Interactive;

/// <summary>
/// Manages interactive selection filters: On this day (O), saved places cycle (L), flip (N),
/// and "around here" cluster (G). UI thread only.
/// </summary>
internal sealed class FilterController
{
    private readonly MediaLibrary _library;
    private readonly PlaceNames _places;
    private readonly IReadOnlyList<LocationFilter> _locationCycle;
    private bool _aroundHere;

    public FilterController(MediaLibrary library, PlaceNames places, AppSettings settings)
    {
        _library = library;
        _places = places;
        _locationCycle = LocationFilter.Cycle(settings.Home, settings.Places);
    }

    /// <summary>"On this day · Near home", or null when showing everything.</summary>
    public string? Description()
    {
        MediaPicker picker = _library.Picker;
        var parts = new List<string>();
        if (picker.OnThisDayOnly)
            parts.Add("On this day");
        if (picker.Location is { } location)
            parts.Add(location.Label);
        return parts.Count == 0 ? null : string.Join("  ·  ", parts);
    }

    public (string OnThisDay, string Location, string Flip, string Cluster) StatusTexts()
    {
        MediaPicker picker = _library.Picker;
        string onThisDay = picker.OnThisDayOnly ? "  — on" : $"  ({picker.OnThisDayCount:N0} items)";
        LocationFilter? current = picker.Location;
        string location = current is not null && !_aroundHere ? $"  — {current.Unflipped.Label}"
            : _locationCycle.Count == 0 ? "  (set places in Settings)" : string.Empty;
        string flip = current?.IsFlipped == true ? $"  — on ({current.Label})" : string.Empty;
        string cluster = _aroundHere && current is not null ? $"  — {current.Unflipped.Label}" : string.Empty;
        return (onThisDay, location, flip, cluster);
    }

    /// <summary>O: toggle "On this day". Returns (applied, message).</summary>
    public (bool Changed, string Message) ToggleOnThisDay()
    {
        MediaPicker picker = _library.Picker;
        bool on = !picker.OnThisDayOnly;
        if (on && picker.OnThisDayCount == 0)
            return (false, "Nothing from around today's date in earlier years");

        picker.OnThisDayOnly = on;
        Log.Info($"\"On this day\" only: {(on ? "on" : "off")}.");
        string message = on
            ? $"On this day: {picker.EligibleCount:N0} photos and videos from around today's date in earlier years"
            : picker.Location is { } location ? $"{location.Label}: {picker.EligibleCount:N0} photos and videos" : "Showing everything again";
        return (true, message);
    }

    /// <summary>
    /// L: everything → near home → around each saved place → everything. Keeps N's "not" while stepping
    /// through places.
    /// </summary>
    public (bool Changed, string Message) CycleLocation()
    {
        if (_locationCycle.Count == 0)
            return (false, "Set your home and favorite places in Screen Saver Settings › Places");

        MediaPicker picker = _library.Picker;
        bool flipped = picker.Location?.IsFlipped == true && !_aroundHere;
        LocationFilter? next = _aroundHere ? null : picker.Location;
        var empty = new List<string>();
        // Skip places with nothing to show (e.g. no photos with a location there).
        for (int i = 0; i <= _locationCycle.Count; i++)
        {
            next = LocationFilter.Next(_locationCycle, next);
            if (flipped && next is not null)
                next = next.Flip();
            picker.Location = next;
            if (next is null || picker.EligibleCount > 0)
                break;
            empty.Add(next.Label);
        }
        _aroundHere = false;
        Log.Info($"Location filter: {next?.Label ?? "everything"}.");

        string message = next is null
            ? "Showing photos from everywhere"
            : $"{next.Label}: {picker.EligibleCount:N0} photos and videos";
        if (empty.Count > 0)
            message += $"  (nothing for {string.Join(", ", empty)})";
        return (true, message);
    }

    /// <summary>N: flip the current place — near home ↔ away from home, around X ↔ not around X.</summary>
    public (bool Changed, string Message) FlipLocation()
    {
        MediaPicker picker = _library.Picker;
        LocationFilter? current = picker.Location;
        LocationFilter? flipped = current?.Flip()
            ?? (_locationCycle.Count > 0 && _locationCycle[0].Label == "Near home" ? _locationCycle[0].Flip() : null);
        if (flipped is null)
            return (false, "Pick a place with L (or a photo's spot with G) first — then N shows everything but that");

        picker.Location = flipped;
        if (picker.EligibleCount == 0)
        {
            picker.Location = current;
            return (false, $"Nothing to show for \"{flipped.Label}\"");
        }
        Log.Info($"Location filter: {flipped.Label}.");
        return (true, $"{flipped.Label}: {picker.EligibleCount:N0} photos and videos  (N again to flip back)");
    }

    /// <summary>
    /// G: only the cluster of items taken around where and when <paramref name="item"/> was (within 15 miles,
    /// no gap over 1 hour); again (or with nothing selected) to go back.
    /// </summary>
    public (bool Changed, string? Message, bool TargetWindowOnly) ToggleAroundHere(MediaItem? item)
    {
        MediaPicker picker = _library.Picker;
        if (_aroundHere && (item is null || picker.Location?.Unflipped.Matches(item) == true))
        {
            picker.Location = null;
            _aroundHere = false;
            return (true, "Showing photos from everywhere", false);
        }

        if (item is null)
            return (false, "Select a photo first, then G shows photos from around where it was taken", true);
        if (item.Latitude is not { } lat || item.Longitude is not { } lon)
            return (false, "This one has no location saved in it", true);

        string name = _places.Find(item) ?? GeoText.FormatCoordinates(lat, lon);
        LocationFilter? cluster = LocationFilter.Cluster(item, _library.AllItems, name);
        if (cluster is null)
            return (false, null, true);

        picker.Location = cluster;
        if (picker.EligibleCount == 0)
        {
            // Only the selected item itself, and it's hidden or filtered out: nothing else nearby then.
            picker.Location = null;
            _aroundHere = false;
            return (true, "No other photos from that place and time — showing everything", false);
        }
        _aroundHere = true;
        Log.Info($"Cluster filter: {cluster.Label} ({cluster.Members?.Count ?? 0} items).");
        return (true, $"{cluster.Label}: {picker.EligibleCount:N0} photos and videos  (G again for everything)", false);
    }

    /// <summary>
    /// If the screensaver started with a location filter that has nothing in it, show everything
    /// instead of an empty screen. Call once the library has loaded.
    /// </summary>
    public string? DropEmptyStartFilter()
    {
        MediaPicker picker = _library.Picker;
        if (picker.Location is not { } location || picker.EligibleCount > 0)
            return null;
        Log.Info($"Nothing to show for \"{location.Label}\"; showing everything.");
        picker.Location = null;
        return $"Nothing to show for \"{location.Label}\" — showing everything";
    }
}
