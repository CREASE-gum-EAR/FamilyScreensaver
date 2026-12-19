using System.Collections.Concurrent;
using FamilyScreensaver.Core.Diagnostics;
using FamilyScreensaver.Core.Media;

namespace FamilyScreensaver.Core.Geo;

/// <summary>
/// Place names for captions. The place data loads on a background thread when first asked for (or
/// when <see cref="StartLoading"/> is called); until it's ready, <see cref="Find"/> returns null and
/// captions simply show the date. Lookups are cached by position (about 1 km). Thread-safe.
/// </summary>
public sealed class PlaceNames
{
    private readonly Func<ReverseGeocoder> _load;
    private readonly ConcurrentDictionary<long, string?> _cache = new();
    private readonly object _gate = new();
    private Task<ReverseGeocoder?>? _loading;

    public PlaceNames(Func<ReverseGeocoder>? load = null)
    {
        _load = load ?? ReverseGeocoder.LoadEmbedded;
    }

    /// <summary>True once the place data has loaded.</summary>
    public bool IsReady => _loading is { IsCompletedSuccessfully: true, Result: not null };

    /// <summary>Starts loading the place data in the background, if it hasn't started.</summary>
    public Task<ReverseGeocoder?> StartLoading()
    {
        lock (_gate)
        {
            return _loading ??= Task.Run(() =>
            {
                try
                {
                    var started = System.Diagnostics.Stopwatch.StartNew();
                    ReverseGeocoder geocoder = _load();
                    Log.Info($"Loaded {geocoder.Count:N0} place names in {started.ElapsedMilliseconds} ms.");
                    return geocoder;
                }
                catch (Exception ex)
                {
                    Log.Error("Loading place names failed; captions will show dates only.", ex);
                    return (ReverseGeocoder?)null;
                }
            });
        }
    }

    /// <summary>"Asheville, NC" for an item with GPS, or null (no location, too remote, or not loaded yet).</summary>
    public string? Find(MediaItem item)
    {
        if (!item.HasLocation)
            return null;
        Task<ReverseGeocoder?> loading = StartLoading();
        if (!loading.IsCompletedSuccessfully || loading.Result is not { } geocoder)
            return null;

        double lat = item.Latitude!.Value, lon = item.Longitude!.Value;
        long key = (long)Math.Round((lat + 90) * 100) * 100_000 + (long)Math.Round((lon + 180) * 100);
        return _cache.GetOrAdd(key, _ => geocoder.Find(lat, lon));
    }
}
