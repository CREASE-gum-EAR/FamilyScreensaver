using FamilyScreensaver.Core.Geo;
using FamilyScreensaver.Core.Media;
using Xunit;

namespace FamilyScreensaver.Tests;

public class ReverseGeocoderTests
{
    private static ReverseGeocoder Small() => new(new List<(string, double, double)>
    {
        ("Asheville, NC", 35.60095, -82.55402),
        ("Black Mountain, NC", 35.61789, -82.32123),
        ("Tampa, FL", 27.94752, -82.45843),
        ("Suva, Fiji", -18.14161, 178.44149),
        ("Lautoka, Fiji", -17.61686, 177.45049),
        ("Taveuni, Fiji", -16.85, -179.95),          // just across the date line
        ("Longyearbyen, Svalbard", 78.22334, 15.64689),
    });

    [Fact]
    public void FindsTheNearestTown()
    {
        ReverseGeocoder geo = Small();
        Assert.Equal("Asheville, NC", geo.Find(35.59, -82.57));
        Assert.Equal("Black Mountain, NC", geo.Find(35.62, -82.35));
    }

    [Fact]
    public void AcrossACellBoundary_StillFindsTheNearest()
    {
        // 27.99° N is in a different 1° cell row than... the same row; use a point just over a
        // longitude cell line from Tampa (-82.45) instead: -82.999 vs -83.001.
        ReverseGeocoder geo = Small();
        Assert.Equal("Tampa, FL", geo.Find(27.95, -82.80));
        Assert.Equal("Tampa, FL", geo.Find(28.05, -82.46)); // row 28 vs Tampa in row 27
    }

    [Fact]
    public void TooFarFromAnyTown_IsNull()
    {
        ReverseGeocoder geo = Small();
        Assert.Null(geo.Find(30.0, -60.0));                  // mid-Atlantic
        Assert.Null(geo.Find(35.60, -82.0, maxDistanceKm: 20));
    }

    [Fact]
    public void WrapsAroundTheDateLine()
    {
        ReverseGeocoder geo = Small();
        Assert.Equal("Taveuni, Fiji", geo.Find(-16.85, 179.95));
    }

    [Fact]
    public void WorksFarNorth()
    {
        Assert.Equal("Longyearbyen, Svalbard", Small().Find(78.25, 16.2));
    }

    [Theory]
    [InlineData(double.NaN, 0)]
    [InlineData(0, double.PositiveInfinity)]
    [InlineData(91, 0)]
    public void BadInput_IsNull(double lat, double lon)
    {
        Assert.Null(Small().Find(lat, lon));
    }

    [Fact]
    public void Distance_IsAboutRight()
    {
        // Asheville to Tampa is about 850 km.
        double km = ReverseGeocoder.DistanceKm(35.60095, -82.55402, 27.94752, -82.45843);
        Assert.InRange(km, 840, 860);
    }

    [Fact]
    public void BundledData_LoadsAndAnswersKnownPlaces()
    {
        ReverseGeocoder geo = ReverseGeocoder.LoadEmbedded();
        Assert.True(geo.Count > 50_000);
        Assert.Equal("Asheville, NC", geo.Find(35.5951, -82.5515));
        Assert.Equal("Paris, France", geo.Find(48.8566, 2.3522));
        Assert.Equal("Tampa, FL", geo.Find(27.9506, -82.4572));
    }
}

public class PlaceNamesTests
{
    private static MediaItem At(double? lat, double? lon) => new()
    {
        Path = @"C:\p.jpg",
        Kind = MediaKind.Photo,
        Latitude = lat,
        Longitude = lon,
    };

    private static ReverseGeocoder Geo() => new(new List<(string, double, double)> { ("Asheville, NC", 35.60095, -82.55402) });

    [Fact]
    public async Task BeforeLoading_ReturnsNull_ThenTheName()
    {
        var gate = new ManualResetEventSlim();
        var names = new PlaceNames(() =>
        {
            gate.Wait();
            return Geo();
        });

        Assert.Null(names.Find(At(35.6, -82.55)));  // starts loading, not ready yet
        gate.Set();
        await names.StartLoading();
        Assert.True(names.IsReady);
        Assert.Equal("Asheville, NC", names.Find(At(35.6, -82.55)));
    }

    [Fact]
    public async Task NoLocation_IsNull()
    {
        var names = new PlaceNames(Geo);
        await names.StartLoading();
        Assert.Null(names.Find(At(null, null)));
    }

    [Fact]
    public async Task LoadFailure_GivesNullNotACrash()
    {
        var names = new PlaceNames(() => throw new IOException("boom"));
        Assert.Null(await names.StartLoading());
        Assert.False(names.IsReady);
        Assert.Null(names.Find(At(35.6, -82.55)));
    }
}
