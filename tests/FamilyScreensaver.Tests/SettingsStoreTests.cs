using FamilyScreensaver.Core.Layouts;
using FamilyScreensaver.Core.Settings;

namespace FamilyScreensaver.Tests;

[Collection("Log")]
public sealed class SettingsStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "FamilyScreensaverTests", Guid.NewGuid().ToString("N"));
    private readonly string _path;

    public SettingsStoreTests()
    {
        _path = Path.Combine(_dir, "settings.json");
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (DirectoryNotFoundException) { }
    }

    [Fact]
    public void RelativePath_Throws()
    {
        Assert.Throws<ArgumentException>(() => new SettingsStore("settings.json"));
    }

    [Fact]
    public void Load_MissingFile_ReturnsDefaults()
    {
        AppSettings s = new SettingsStore(_path).Load();
        Assert.Equal(3, s.ScrollSpeed);
        Assert.False(File.Exists(_path));
    }

    [Fact]
    public void SaveThenLoad_RoundTrips()
    {
        var store = new SettingsStore(_path);
        var saved = new AppSettings
        {
            Folders = new List<string> { @"C:\Family", @"E:\Videos" },
            IncludeVideos = false,
            DisplayStyles = new() { DisplayStyle.Moments, DisplayStyle.Polaroid, DisplayStyle.Moments },
            ScrollSpeed = 8,
            MultiMonitorMode = MultiMonitorMode.SameStyle,
            InteractiveTimeoutSeconds = 20,
        };
        store.Save(saved);

        AppSettings loaded = store.Load();
        Assert.Equal(saved.Folders, loaded.Folders);
        Assert.False(loaded.IncludeVideos);
        Assert.Equal(new[] { DisplayStyle.Polaroid, DisplayStyle.Moments }, loaded.DisplayStyles);
        Assert.Equal(8, loaded.ScrollSpeed);
        Assert.Equal(MultiMonitorMode.SameStyle, loaded.MultiMonitorMode);
        Assert.Equal(20, loaded.InteractiveTimeoutSeconds);
        Assert.False(File.Exists(_path + ".tmp"));
    }

    [Fact]
    public void Save_WritesEnumsAsNames()
    {
        new SettingsStore(_path).Save(new AppSettings { DisplayStyles = new() { DisplayStyle.Mosaic } });
        string json = File.ReadAllText(_path);
        Assert.Contains("\"Mosaic\"", json);
        Assert.DoesNotContain("\"DisplayStyle\"", json); // the old setting isn't written
    }

    [Fact]
    public void Save_NormalizesWithoutChangingCallersObject()
    {
        var settings = new AppSettings { ScrollSpeed = 50 };
        var store = new SettingsStore(_path);
        store.Save(settings);

        Assert.Equal(50, settings.ScrollSpeed);
        Assert.Equal(SettingLimits.ScrollSpeedMax, store.Load().ScrollSpeed);
    }

    [Fact]
    public void Load_PartialFile_KeepsDefaultsForMissingValues()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(_path, """
            {
              // comments and trailing commas are tolerated
              "ScrollSpeed": 9,
              "DisplayStyle": "Rotate",
            }
            """);

        AppSettings s = new SettingsStore(_path).Load();
        Assert.Equal(9, s.ScrollSpeed);
        Assert.Equal(StyleRotation.Cycle, s.DisplayStyles);
        Assert.Equal(SettingLimits.NoVideoLimit, s.MaxConcurrentVideos);
        Assert.Equal(new[] { AppSettings.DefaultPicturesFolder() }, s.Folders);
    }

    [Fact]
    public void Load_OldSingleStyle_BecomesTheOnlyOneChosen()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(_path, """{ "Version": 4, "DisplayStyle": "Polaroid" }""");
        Assert.Equal(new[] { DisplayStyle.Polaroid }, new SettingsStore(_path).Load().DisplayStyles);

        File.WriteAllText(_path, """{ "DisplayStyles": [] }""");
        Assert.Equal(new[] { DisplayStyle.Wall }, new SettingsStore(_path).Load().DisplayStyles);
    }

    [Fact]
    public void Load_Version2File_DropsClipLength_AndLiftsTheOldDefaultVideoLimit()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(_path, """{ "Version": 2, "VideoClipSeconds": 15, "MaxConcurrentVideos": 3 }""");

        AppSettings s = new SettingsStore(_path).Load();
        Assert.Equal(SettingLimits.NoVideoLimit, s.MaxConcurrentVideos);
        Assert.Equal(AppSettings.CurrentVersion, s.Version);

        File.WriteAllText(_path, """{ "Version": 2, "MaxConcurrentVideos": 2 }""");
        Assert.Equal(2, new SettingsStore(_path).Load().MaxConcurrentVideos); // chosen, so kept
    }

    [Fact]
    public void Load_Version3File_MovesTheOldOnThisDayWindowToThreeDays()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(_path, """{ "Version": 3, "OnThisDayWindowDays": 7 }""");
        Assert.Equal(3, new SettingsStore(_path).Load().OnThisDayWindowDays);

        File.WriteAllText(_path, """{ "Version": 3, "OnThisDayWindowDays": 10 }""");
        Assert.Equal(10, new SettingsStore(_path).Load().OnThisDayWindowDays); // chosen, so kept
    }

    [Fact]
    public void Load_OutOfRangeValues_AreClamped()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(_path, """{ "ScrollSpeed": 0, "Folders": null }""");

        AppSettings s = new SettingsStore(_path).Load();
        Assert.Equal(SettingLimits.ScrollSpeedMin, s.ScrollSpeed);
        Assert.Empty(s.Folders);
    }

    [Fact]
    public void Load_CorruptFile_ReturnsDefaultsAndKeepsBackup()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(_path, "{ this is not json");

        AppSettings s = new SettingsStore(_path).Load();
        Assert.Equal(3, s.ScrollSpeed);
        Assert.Equal("{ this is not json", File.ReadAllText(_path + ".bad"));
    }

    [Fact]
    public void Load_UnknownEnumName_ReturnsDefaults()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(_path, """{ "DisplayStyle": "Hologram" }""");

        Assert.Equal(StyleRotation.Cycle, new SettingsStore(_path).Load().DisplayStyles);
    }
}
