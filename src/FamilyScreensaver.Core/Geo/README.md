# Place data

`places.tsv.gz` holds the place names used for photo captions, so lookups work fully offline.

- Source: [GeoNames](https://www.geonames.org) `cities5000.txt` (towns with 5,000+ people) and `countryInfo.txt`, downloaded once on 2026-12-08.
- License: [Creative Commons Attribution 4.0](https://creativecommons.org/licenses/by/4.0/). Attribution is shown in Settings › Display.
- Format: gzipped UTF-8 lines of `label<TAB>latitude<TAB>longitude<TAB>population`. The label is the caption text: "Asheville, NC" in the US, "Toronto, Canada" elsewhere. Neighborhoods and historical or abandoned places are left out.

To rebuild it from newer dumps:

```powershell
dotnet run --project tools/GeoDataBuilder -- <cities5000.txt> <countryInfo.txt> src/FamilyScreensaver.Core/Geo/places.tsv.gz
```
