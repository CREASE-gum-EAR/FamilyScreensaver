using FamilyScreensaver.Core.Geo;
using FamilyScreensaver.Core.Media;
using FamilyScreensaver.Core.Settings;
using Xunit;

namespace FamilyScreensaver.Tests;

public class LocationFilterTests
{
    private static readonly SavedPlace Columbus = new() { Name = "Home", Latitude = 39.9612, Longitude = -82.9988, RadiusKm = 40 };
    private static readonly SavedPlace Asheville = new() { Name = "Grandma's", Latitude = 35.5951, Longitude = -82.5515, RadiusKm = 30 };

    private static MediaItem At(string name, double? lat, double? lon) => new()
    {
        Path = $@"C:\p\{name}.jpg",
        Kind = MediaKind.Photo,
        Latitude = lat,
        Longitude = lon,
        Taken = new DateTime(2020, 1, 1),
    };

    private static readonly MediaItem InTown = At("town", 39.97, -83.00);
    private static readonly MediaItem NearbyTown = At("nearbytown", 40.1400, -83.2700); // ~30 km away
    private static readonly MediaItem InAsheville = At("asheville", 35.60, -82.55);
    private static readonly MediaItem NoGps = At("nogps", null, null);

    [Fact]
    public void NearHome_MatchesInsideTheRadiusOnly()
    {
        var near = LocationFilter.NearHome(Columbus);
        Assert.True(near.Matches(InTown));
        Assert.True(near.Matches(NearbyTown));
        Assert.False(near.Matches(InAsheville));
    }

    [Fact]
    public void AwayFromHome_MatchesOutsideTheRadiusOnly()
    {
        var away = LocationFilter.AwayFromHome(Columbus);
        Assert.False(away.Matches(InTown));
        Assert.True(away.Matches(InAsheville));
    }

    [Fact]
    public void ItemsWithoutGps_MatchNeitherWay()
    {
        Assert.False(LocationFilter.NearHome(Columbus).Matches(NoGps));
        Assert.False(LocationFilter.AwayFromHome(Columbus).Matches(NoGps));
        Assert.False(LocationFilter.Around(Asheville).Matches(NoGps));
    }

    [Fact]
    public void Around_UsesThePlaceNameAndRadius()
    {
        var around = LocationFilter.Around(Asheville);
        Assert.Equal("Around Grandma's", around.Label);
        Assert.True(around.Matches(InAsheville));
        Assert.False(around.Matches(InTown));
    }

    [Fact]
    public void Cycle_GoesHomeThenPlacesThenBackToEverything()
    {
        var cycle = LocationFilter.Cycle(Columbus, new[] { Asheville });
        Assert.Equal(new[] { "Near home", "Around Grandma's" }, cycle.Select(c => c.Label));

        LocationFilter? current = null;
        var seen = new List<string>();
        for (int i = 0; i < 3; i++)
        {
            current = LocationFilter.Next(cycle, current);
            seen.Add(current?.Label ?? "Everything");
        }
        Assert.Equal(new[] { "Near home", "Around Grandma's", "Everything" }, seen);
    }

    [Fact]
    public void Flip_TurnsNearIntoAway_AndBack()
    {
        var away = LocationFilter.NearHome(Columbus).Flip();
        Assert.Equal("Away from home", away.Label);
        Assert.True(away.IsFlipped);
        Assert.Equal(LocationFilter.AwayFromHome(Columbus), away);
        Assert.Equal(LocationFilter.NearHome(Columbus), away.Flip());

        var notAsheville = LocationFilter.Around(Asheville).Flip();
        Assert.Equal("Not around Grandma's", notAsheville.Label);
        Assert.True(notAsheville.Matches(InTown));
        Assert.False(notAsheville.Matches(InAsheville));
        Assert.False(notAsheville.Matches(NoGps));
    }

    [Fact]
    public void Next_FromAFlippedPlace_MovesOnToTheNextPlace()
    {
        var cycle = LocationFilter.Cycle(Columbus, new[] { Asheville });
        Assert.Equal("Around Grandma's", LocationFilter.Next(cycle, LocationFilter.AwayFromHome(Columbus))?.Label);
    }

    private static MediaItem Shot(string name, double lat, double lon, DateTime taken) =>
        At(name, lat, lon) with { Taken = taken, TakenFromMetadata = true };

    [Fact]
    public void Cluster_IsTheNearbyRunWithNoGapOverAnHour()
    {
        var day = new DateTime(2014, 6, 14);
        MediaItem[] library =
        {
            Shot("before", 35.60, -82.55, day.AddMinutes(7 * 60 + 40)),  // 80 min before the first → not in it
            Shot("a", 35.60, -82.55, day.AddHours(9)),
            Shot("b", 35.61, -82.56, day.AddMinutes(9 * 60 + 50)),
            Shot("selected", 35.60, -82.55, day.AddMinutes(10 * 60 + 30)),
            Shot("elsewhere", 39.97, -83.00, day.AddMinutes(10 * 60 + 45)), // same time, other city → ignored
            Shot("c", 35.59, -82.54, day.AddMinutes(11 * 60 + 29)),         // 59 min later → in it
            Shot("later", 35.60, -82.55, day.AddMinutes(12 * 60 + 31)),     // 62 min gap → not in it
            At("nogps", null, null) with { Taken = day.AddHours(10) },
        };

        LocationFilter cluster = LocationFilter.Cluster(library[3], library, "Asheville, NC")!;
        Assert.Equal(new[] { "a", "b", "c", "selected" },
            library.Where(cluster.Matches).Select(i => Path.GetFileNameWithoutExtension(i.Path)).OrderBy(n => n));
        Assert.Equal("Asheville, NC — June 14, 2014", cluster.Label);

        LocationFilter notCluster = cluster.Flip();
        Assert.Equal("Not Asheville, NC — June 14, 2014", notCluster.Label);
        Assert.True(notCluster.Matches(library[0]));
        Assert.False(notCluster.Matches(library[1]));
    }

    [Fact]
    public void Cluster_NeedsALocation()
    {
        Assert.Null(LocationFilter.Cluster(NoGps, new[] { NoGps, InTown }, "x"));
    }

    [Fact]
    public void DateRange_IsShort()
    {
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("en-US");
        try
        {
            Assert.Equal("June 14–16, 2014", LocationFilter.DateRange(new(2014, 6, 14, 9, 0, 0), new(2014, 6, 16)));
            Assert.Equal("June 30 – July 2, 2014", LocationFilter.DateRange(new(2014, 6, 30), new(2014, 7, 2)));
            Assert.Equal("Dec 30, 2014 – Jan 1, 2015", LocationFilter.DateRange(new(2014, 12, 30), new(2015, 1, 1)));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = culture;
        }
    }

    [Fact]
    public void Cycle_WithoutHome_HasOnlyPlaces_AndEmptyCycleStaysOnEverything()
    {
        Assert.Equal(new[] { "Around Grandma's" }, LocationFilter.Cycle(null, new[] { Asheville }).Select(c => c.Label));
        Assert.Null(LocationFilter.Next(LocationFilter.Cycle(null, null), null));
    }

    [Fact]
    public void Next_FromAFilterNotInTheCycle_GoesBackToEverything()
    {
        var cycle = LocationFilter.Cycle(Columbus, null);
        var aroundHere = LocationFilter.Around("Cleveland, OH", 41.50, -81.69, LocationFilter.AroundHereRadiusKm);
        Assert.Null(LocationFilter.Next(cycle, aroundHere));
    }

    [Theory]
    [InlineData(StartLocationView.Everything, null)]
    [InlineData(StartLocationView.NearHome, "Near home")]
    [InlineData(StartLocationView.AwayFromHome, "Away from home")]
    public void ForStart_FollowsTheSetting(StartLocationView view, string? expected)
    {
        Assert.Equal(expected, LocationFilter.ForStart(view, Columbus)?.Label);
        Assert.Null(LocationFilter.ForStart(view, null));
    }

    [Theory]
    [InlineData(StartLocationView.Everything, "", null)]
    [InlineData(StartLocationView.NearHome, "", "Near home")]
    [InlineData(StartLocationView.AwayFromHome, "", "Away from home")]
    [InlineData(StartLocationView.AroundPlace, "grandma's", "Around Grandma's")]
    [InlineData(StartLocationView.NotAroundPlace, "Grandma's", "Not around Grandma's")]
    [InlineData(StartLocationView.AroundPlace, "Nowhere", null)]
    public void ForStart_FromSettings_CoversHomeAndEveryPlace(StartLocationView view, string place, string? expected)
    {
        var settings = new AppSettings { Home = Columbus, Places = { Asheville }, StartLocation = view, StartPlace = place };
        Assert.Equal(expected, LocationFilter.ForStart(settings)?.Label);
    }

    [Fact]
    public void Normalize_DropsAStartPlaceThatIsNoLongerSaved()
    {
        var kept = new AppSettings { Places = { Asheville.Clone() }, StartLocation = StartLocationView.NotAroundPlace, StartPlace = " Grandma's " };
        kept.Normalize();
        Assert.Equal(StartLocationView.NotAroundPlace, kept.StartLocation);
        Assert.Equal("Grandma's", kept.StartPlace);

        var gone = new AppSettings { StartLocation = StartLocationView.AroundPlace, StartPlace = "Grandma's" };
        gone.Normalize();
        Assert.Equal(StartLocationView.Everything, gone.StartLocation);
        Assert.Equal("", gone.StartPlace);
    }

    [Fact]
    public void Picker_ShowsOnlyMatchingItems_AndCombinesWithOnThisDay()
    {
        var today = new DateTime(2026, 6, 15);
        MediaItem[] items =
        {
            InTown, NearbyTown, InAsheville, NoGps,
            At("town-onthisday", 39.96, -82.99) with { Taken = new DateTime(2019, 6, 14), TakenFromMetadata = true },
        };
        var picker = new MediaPicker(new PickerOptions(), new UserMarks(), () => today, seed: 7);
        picker.SetItems(items);
        Assert.Equal(5, picker.EligibleCount);

        picker.Location = LocationFilter.NearHome(Columbus);
        Assert.Equal(3, picker.EligibleCount);
        var picked = new HashSet<string>();
        while (picker.PickNext() is { } item)
            picked.Add(item.Path);
        Assert.Equal(new[] { InTown.Path, NearbyTown.Path, @"C:\p\town-onthisday.jpg" }.OrderBy(p => p), picked.OrderBy(p => p));

        picker.OnThisDayOnly = true;
        Assert.Equal(1, picker.EligibleCount);

        picker.OnThisDayOnly = false;
        picker.Location = LocationFilter.AwayFromHome(Columbus);
        Assert.Equal(1, picker.EligibleCount);

        picker.Location = null;
        Assert.Equal(5, picker.EligibleCount);
    }
}

public class GeoTextTests
{
    [Theory]
    [InlineData("35.5951, -82.5515", 35.5951, -82.5515)]
    [InlineData("35.5951 -82.5515", 35.5951, -82.5515)]
    [InlineData("(35.5951, -82.5515)", 35.5951, -82.5515)]
    [InlineData("35.5951° N, 82.5515° W", 35.5951, -82.5515)]
    [InlineData("33.86 S 151.21 E", -33.86, 151.21)]
    [InlineData("  -33.86;151.21 ", -33.86, 151.21)]
    public void ParsesCommonFormats(string text, double lat, double lon)
    {
        Assert.True(GeoText.TryParseCoordinates(text, out double gotLat, out double gotLon));
        Assert.Equal(lat, gotLat, 6);
        Assert.Equal(lon, gotLon, 6);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Asheville, NC")]
    [InlineData("95, 10")]
    [InlineData("10, 190")]
    [InlineData("35.5")]
    public void RejectsOtherText(string text)
    {
        Assert.False(GeoText.TryParseCoordinates(text, out _, out _));
    }

    [Fact]
    public void FormatsAndParsesBack()
    {
        string text = GeoText.FormatCoordinates(35.59512, -82.55154);
        Assert.Equal("35.5951, -82.5515", text);
        Assert.True(GeoText.TryParseCoordinates(text, out _, out _));
    }
}

public class FrequentPlacesTests
{
    private static IEnumerable<MediaItem> Around(double lat, double lon, int count, string tag) =>
        Enumerable.Range(0, count).Select(i => new MediaItem
        {
            Path = $@"C:\p\{tag}{i}.jpg",
            Latitude = lat + (i % 5 - 2) * 0.01,
            Longitude = lon + (i % 3 - 1) * 0.01,
        });

    [Fact]
    public void BusiestPlaceComesFirst_AndNearbyDuplicatesAreMerged()
    {
        var items = Around(39.96, -82.99, 300, "home")
            .Concat(Around(35.60, -82.55, 80, "grandma"))
            .Concat(Around(41.50, -81.69, 20, "beach"))
            .Concat(new[] { new MediaItem { Path = @"C:\p\nogps.jpg" }, new MediaItem { Path = @"C:\p\zero.jpg", Latitude = 0, Longitude = 0 } });

        IReadOnlyList<PhotoCluster> places = FrequentPlaces.Find(items);
        Assert.Equal(3, places.Count);
        Assert.InRange(ReverseGeocoder.DistanceKm(places[0].Latitude, places[0].Longitude, 39.96, -82.99), 0, 5);
        Assert.Equal(300, places[0].Count);
        Assert.InRange(ReverseGeocoder.DistanceKm(places[1].Latitude, places[1].Longitude, 35.60, -82.55), 0, 5);
        Assert.InRange(ReverseGeocoder.DistanceKm(places[2].Latitude, places[2].Longitude, 41.50, -81.69), 0, 5);
    }

    [Fact]
    public void NoLocations_NoPlaces()
    {
        Assert.Empty(FrequentPlaces.Find(new[] { new MediaItem { Path = @"C:\a.jpg" } }));
    }
}

public class PlaceSearchTests
{
    [Fact]
    public void FindsByNamePrefix_BiggestFirst_IgnoringCaseAndAccents()
    {
        var geo = new ReverseGeocoder(new List<(string, double, double, long)>
        {
            ("Paris, TX", 33.66, -95.55, 25_000),
            ("Paris, France", 48.85, 2.35, 2_100_000),
            ("Parish, NY", 43.4, -76.1, 0),
            ("Montréal, Canada", 45.5, -73.57, 1_700_000),
        });

        Assert.Equal(new[] { "Paris, France", "Paris, TX", "Parish, NY" }, geo.Search("paris").Select(r => r.Label));
        Assert.Equal("Paris, TX", geo.Search("Paris, tx").Single().Label);
        Assert.Equal("Montréal, Canada", geo.Search("montreal").Single().Label);
        Assert.Empty(geo.Search("   "));
    }

    [Fact]
    public void BundledData_FindsAsheville()
    {
        var (label, lat, _) = ReverseGeocoder.LoadEmbedded().Search("Asheville").First();
        Assert.Equal("Asheville, NC", label);
        Assert.InRange(lat, 35.5, 35.7);
    }
}
