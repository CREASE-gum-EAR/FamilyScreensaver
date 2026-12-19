using FamilyScreensaver.Core.Media;

namespace FamilyScreensaver.Core.Geo;

/// <summary>A spot where many photos were taken.</summary>
public sealed record PhotoCluster(double Latitude, double Longitude, int Count);

/// <summary>
/// Finds the places with the most photos, e.g. to suggest a home location. Photos are counted on a
/// grid of about 11 km cells; a cluster is the busiest cell plus its neighbors, centered on the median
/// of its photos so a few far-off ones don't pull it away.
/// </summary>
public static class FrequentPlaces
{
    private const double CellDegrees = 0.1;

    /// <summary>Clusters this close to a busier one are left out, so suggestions are different places.</summary>
    public const double MinSeparationKm = 50;

    public static IReadOnlyList<PhotoCluster> Find(IEnumerable<MediaItem> items, int max = 5)
    {
        var points = new List<(double Lat, double Lon)>();
        foreach (MediaItem item in items)
        {
            if (item.Latitude is { } lat && item.Longitude is { } lon && double.IsFinite(lat) && double.IsFinite(lon) &&
                !(lat == 0 && lon == 0)) // 0,0 is a common "no fix" value
            {
                points.Add((lat, lon));
            }
        }

        var cells = new Dictionary<(int, int), List<int>>();
        for (int i = 0; i < points.Count; i++)
        {
            var key = Cell(points[i].Lat, points[i].Lon);
            if (!cells.TryGetValue(key, out List<int>? list))
                cells[key] = list = new List<int>();
            list.Add(i);
        }

        var result = new List<PhotoCluster>();
        var candidates = cells.Keys
            .Select(key => (Key: key, Count: Neighborhood(cells, key).Sum(c => c.Count)))
            .OrderByDescending(c => c.Count)
            .ThenBy(c => c.Key) // stable when counts tie
            .ToList();

        foreach (var (key, count) in candidates)
        {
            if (result.Count >= max)
                break;
            List<int> members = Neighborhood(cells, key).SelectMany(c => c).ToList();
            double lat = Median(members.Select(i => points[i].Lat));
            double lon = Median(members.Select(i => points[i].Lon));
            if (result.Any(r => ReverseGeocoder.DistanceKm(r.Latitude, r.Longitude, lat, lon) < MinSeparationKm))
                continue;
            result.Add(new PhotoCluster(lat, lon, count));
        }
        return result;
    }

    private static (int, int) Cell(double lat, double lon) =>
        ((int)Math.Floor(lat / CellDegrees), (int)Math.Floor(lon / CellDegrees));

    private static IEnumerable<List<int>> Neighborhood(Dictionary<(int, int), List<int>> cells, (int Row, int Col) key)
    {
        for (int r = -1; r <= 1; r++)
        {
            for (int c = -1; c <= 1; c++)
            {
                if (cells.TryGetValue((key.Row + r, key.Col + c), out List<int>? list))
                    yield return list;
            }
        }
    }

    private static double Median(IEnumerable<double> values)
    {
        double[] sorted = values.OrderBy(v => v).ToArray();
        int mid = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
    }
}
