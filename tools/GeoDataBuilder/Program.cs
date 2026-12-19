// Builds src/FamilyScreensaver.Core/Geo/places.tsv.gz from GeoNames dumps (https://www.geonames.org,
// CC BY 4.0). Run once when updating the data; the screensaver itself never goes online.
//
//   dotnet run --project tools/GeoDataBuilder -- <cities5000.txt> <countryInfo.txt> <output.tsv.gz>
//
// Output: one line per place, "label<TAB>latitude<TAB>longitude<TAB>population", where label is what a caption shows:
// "Asheville, NC" in the US, "Toronto, Canada" elsewhere.

using System.Globalization;
using System.IO.Compression;
using System.Text;

if (args.Length != 3)
{
    Console.Error.WriteLine("usage: GeoDataBuilder <citiesNNNN.txt> <countryInfo.txt> <output.tsv.gz>");
    return 1;
}

// Feature codes that aren't a town people would name: neighborhoods, historical, abandoned, destroyed.
var skip = new HashSet<string>(StringComparer.Ordinal) { "PPLX", "PPLH", "PPLQ", "PPLW", "PPLCH" };

var countries = new Dictionary<string, string>(StringComparer.Ordinal);
foreach (string line in File.ReadLines(args[1], Encoding.UTF8))
{
    if (line.StartsWith('#') || line.Length == 0)
        continue;
    string[] f = line.Split('\t');
    if (f.Length > 4)
        countries[f[0]] = f[4];
}

// City districts listed as towns, e.g. "Paris 04 Hôtel-de-Ville": dropped when the city itself
// ("Paris", same country, bigger) is in the list, so captions say "Paris, France".
var rows = File.ReadLines(args[0], Encoding.UTF8).Select(l => l.Split('\t')).Where(f => f.Length >= 15).ToList();
var biggest = new Dictionary<string, long>(StringComparer.Ordinal);
foreach (string[] f in rows)
{
    string key = f[8] + "|" + f[1];
    long population = long.TryParse(f[14], out long p) ? p : 0;
    if (!biggest.TryGetValue(key, out long existing) || population > existing)
        biggest[key] = population;
}
var district = new System.Text.RegularExpressions.Regex(@"^(?<city>.+?) \d{1,2}(e|er)?( |$)");

bool IsDistrict(string[] f)
{
    var match = district.Match(f[1]);
    if (!match.Success)
        return false;
    long population = long.TryParse(f[14], out long p) ? p : 0;
    return biggest.TryGetValue(f[8] + "|" + match.Groups["city"].Value, out long city) && city > population;
}

int kept = 0, skipped = 0;
var seen = new HashSet<string>(StringComparer.Ordinal);
using (var output = new GZipStream(File.Create(args[2]), CompressionLevel.SmallestSize))
using (var writer = new StreamWriter(output, new UTF8Encoding(false)) { NewLine = "\n" })
{
    foreach (string[] f in rows)
    {
        if (skip.Contains(f[7]) || IsDistrict(f))
        {
            skipped++;
            continue;
        }

        string name = f[1];
        string country = f[8];
        string admin1 = f[10];
        double lat = double.Parse(f[4], CultureInfo.InvariantCulture);
        double lon = double.Parse(f[5], CultureInfo.InvariantCulture);

        string label = country == "US" && admin1.Length == 2
            ? $"{name}, {admin1}"
            : $"{name}, {(countries.TryGetValue(country, out string? c) ? c : country)}";

        // Same label at (nearly) the same spot: keep one.
        string key = $"{label}|{Math.Round(lat, 2)}|{Math.Round(lon, 2)}";
        if (!seen.Add(key))
        {
            skipped++;
            continue;
        }

        writer.Write(label);
        writer.Write('\t');
        writer.Write(lat.ToString("0.#####", CultureInfo.InvariantCulture));
        writer.Write('\t');
        writer.Write(lon.ToString("0.#####", CultureInfo.InvariantCulture));
        writer.Write('\t');
        writer.Write(long.TryParse(f[14], out long people) ? people : 0);
        writer.Write('\n');
        kept++;
    }
}

Console.WriteLine($"Wrote {kept:N0} places ({skipped:N0} skipped) to {args[2]} ({new FileInfo(args[2]).Length / 1024:N0} KB).");
return 0;
