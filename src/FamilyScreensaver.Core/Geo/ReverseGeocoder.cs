using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace FamilyScreensaver.Core.Geo;

/// <summary>
/// Offline reverse geocoding: the nearest known town to a GPS position, as a caption label such as
/// "Asheville, NC". Places are bucketed into 1°×1° grid cells so a lookup only checks nearby ones.
/// Immutable after loading; thread-safe.
/// </summary>
public sealed class ReverseGeocoder
{
    /// <summary>Further than this from any town, no place is named (e.g. at sea).</summary>
    public const double DefaultMaxDistanceKm = 40;

    private const double EarthRadiusKm = 6371.0;
    private const double KmPerDegreeLatitude = 111.32;
    private const int LonCells = 360;

    private readonly string[] _labels;
    private readonly double[] _lat;
    private readonly double[] _lon;
    private readonly long[] _population;
    private readonly Dictionary<int, int[]> _cells;
    private string[]? _searchKeys;

    public ReverseGeocoder(IReadOnlyList<(string Label, double Latitude, double Longitude)> places)
        : this(places.Select(p => (p.Label, p.Latitude, p.Longitude, 0L)).ToList())
    {
    }

    public ReverseGeocoder(IReadOnlyList<(string Label, double Latitude, double Longitude, long Population)> places)
    {
        _labels = new string[places.Count];
        _lat = new double[places.Count];
        _lon = new double[places.Count];
        _population = new long[places.Count];
        var cells = new Dictionary<int, List<int>>();
        for (int i = 0; i < places.Count; i++)
        {
            (_labels[i], _lat[i], _lon[i], _population[i]) = places[i];
            int key = CellKey(CellRow(_lat[i]), CellColumn(_lon[i]));
            if (!cells.TryGetValue(key, out List<int>? list))
                cells[key] = list = new List<int>();
            list.Add(i);
        }
        _cells = cells.ToDictionary(c => c.Key, c => c.Value.ToArray());
    }

    public int Count => _labels.Length;

    /// <summary>The bundled GeoNames towns (population 5,000+).</summary>
    public static ReverseGeocoder LoadEmbedded()
    {
        using Stream? stream = typeof(ReverseGeocoder).Assembly.GetManifestResourceStream("FamilyScreensaver.Core.Geo.places.tsv.gz")
            ?? throw new InvalidOperationException("The bundled place data is missing.");
        return Load(stream);
    }

    /// <summary>
    /// Reads gzipped "label&lt;TAB&gt;lat&lt;TAB&gt;lon[&lt;TAB&gt;population]" lines. Malformed lines are skipped.
    /// </summary>
    public static ReverseGeocoder Load(Stream gzipped)
    {
        var places = new List<(string, double, double, long)>(70_000);
        using var gzip = new GZipStream(gzipped, CompressionMode.Decompress);
        using var reader = new StreamReader(gzip, Encoding.UTF8);
        while (reader.ReadLine() is { } line)
        {
            string[] f = line.Split('\t');
            if (f.Length < 3)
                continue;
            if (double.TryParse(f[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double lat) &&
                double.TryParse(f[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double lon))
            {
                long population = f.Length > 3 && long.TryParse(f[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out long p) ? p : 0;
                places.Add((f[0], lat, lon, population));
            }
        }
        return new ReverseGeocoder(places);
    }

    /// <summary>
    /// Places whose name starts with <paramref name="query"/> ("ashev", "Paris", "Springfield, IL"),
    /// ignoring case and accents. Exact name matches come first, then bigger towns.
    /// </summary>
    public IReadOnlyList<(string Label, double Latitude, double Longitude)> Search(string query, int max = 10)
    {
        string key = SearchKey(query);
        if (key.Length == 0)
            return Array.Empty<(string, double, double)>();

        string[] keys = LazyInitializer.EnsureInitialized(ref _searchKeys, () => _labels.Select(SearchKey).ToArray());
        var hits = new List<int>();
        for (int i = 0; i < keys.Length; i++)
        {
            if (keys[i].StartsWith(key, StringComparison.Ordinal))
                hits.Add(i);
        }

        // "paris" is an exact name match for "Paris, France" and "Paris, TX" but not for "Parish, NY".
        bool ExactName(int i) => keys[i].Length == key.Length || keys[i][key.Length] == ',';
        return hits.OrderByDescending(ExactName)
                   .ThenByDescending(i => _population[i])
                   .Take(max)
                   .Select(i => (_labels[i], _lat[i], _lon[i]))
                   .ToList();
    }

    /// <summary>Lower case, accents removed, spaces collapsed: "Montréal,  Canada" → "montreal, canada".</summary>
    private static string SearchKey(string text)
    {
        var sb = new StringBuilder(text.Length);
        bool space = false;
        foreach (char c in text.Trim().Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
                continue;
            if (char.IsWhiteSpace(c))
            {
                space = true;
                continue;
            }
            if (space && sb.Length > 0)
                sb.Append(' ');
            space = false;
            sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }

    /// <summary>The nearest place within <paramref name="maxDistanceKm"/>, or null.</summary>
    public string? Find(double latitude, double longitude, double maxDistanceKm = DefaultMaxDistanceKm)
    {
        if (!double.IsFinite(latitude) || !double.IsFinite(longitude) || Math.Abs(latitude) > 90)
            return null;

        // How many cells to look across: one degree of longitude shrinks toward the poles.
        int rowSpan = (int)Math.Ceiling(maxDistanceKm / KmPerDegreeLatitude);
        double cosLat = Math.Max(Math.Cos(latitude * Math.PI / 180), 0.01);
        int colSpan = Math.Min((int)Math.Ceiling(maxDistanceKm / (KmPerDegreeLatitude * cosLat)), LonCells / 2);

        int row = CellRow(latitude), col = CellColumn(longitude);
        int best = -1;
        double bestKm = maxDistanceKm;
        for (int r = row - rowSpan; r <= row + rowSpan; r++)
        {
            if (r < 0 || r > 180)
                continue;
            for (int c = col - colSpan; c <= col + colSpan; c++)
            {
                if (!_cells.TryGetValue(CellKey(r, ((c % LonCells) + LonCells) % LonCells), out int[]? members))
                    continue;
                foreach (int i in members)
                {
                    double km = DistanceKm(latitude, longitude, _lat[i], _lon[i]);
                    if (km <= bestKm)
                    {
                        bestKm = km;
                        best = i;
                    }
                }
            }
        }
        return best < 0 ? null : _labels[best];
    }

    /// <summary>Great-circle distance (haversine).</summary>
    public static double DistanceKm(double lat1, double lon1, double lat2, double lon2)
    {
        const double toRad = Math.PI / 180;
        double dLat = (lat2 - lat1) * toRad;
        double dLon = (lon2 - lon1) * toRad;
        double h = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                   Math.Cos(lat1 * toRad) * Math.Cos(lat2 * toRad) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * EarthRadiusKm * Math.Asin(Math.Min(1, Math.Sqrt(h)));
    }

    private static int CellRow(double latitude) => Math.Clamp((int)Math.Floor(latitude) + 90, 0, 180);

    private static int CellColumn(double longitude)
    {
        int col = (int)Math.Floor(longitude) + 180;
        return ((col % LonCells) + LonCells) % LonCells;
    }

    private static int CellKey(int row, int col) => row * LonCells + col;
}
