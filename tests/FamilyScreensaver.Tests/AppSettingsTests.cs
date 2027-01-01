using FamilyScreensaver.Core.Layouts;
using FamilyScreensaver.Core.Settings;

namespace FamilyScreensaver.Tests;

public class AppSettingsTests
{
    [Fact]
    public void Defaults_MatchSpec()
    {
        var s = new AppSettings();
        Assert.Equal(new[] { AppSettings.DefaultPicturesFolder() }, s.Folders);
        Assert.True(s.IncludeSubfolders);
        Assert.True(s.IncludeVideos);
        Assert.Equal(StyleRotation.Cycle, s.DisplayStyles);
        Assert.Equal(5, s.RotateMinutes);
        Assert.Equal(3, s.ScrollSpeed);
        Assert.Equal(4, s.MosaicFlipSeconds);
        Assert.Equal(3, s.Rows);
        Assert.Equal(SettingLimits.NoVideoLimit, s.MaxConcurrentVideos);
        Assert.True(s.ShowCaptions);
        Assert.Equal(4, s.OnThisDayBoost);
        Assert.Equal(3, s.OnThisDayWindowDays);
        Assert.Equal(3, s.FavoriteBoost);
        Assert.Equal(5, s.InteractiveTimeoutSeconds);
        Assert.Equal(MultiMonitorMode.SameStyle, s.MultiMonitorMode);
        Assert.Equal("", s.CaptionFont);
        Assert.Equal(100, s.CaptionSizePercent);
        Assert.True(s.ShowClock);
    }

    [Fact]
    public void Upgrade_FromVersion1_MovesOldDefaultsToNewOnes_KeepsChosenValues()
    {
        var old = new AppSettings { Version = 1, RotateMinutes = 10, InteractiveTimeoutSeconds = 60, MultiMonitorMode = MultiMonitorMode.Independent };
        old.Upgrade();
        Assert.Equal(5, old.RotateMinutes);
        Assert.Equal(5, old.InteractiveTimeoutSeconds);
        Assert.Equal(MultiMonitorMode.SameStyle, old.MultiMonitorMode);
        Assert.Equal(AppSettings.CurrentVersion, old.Version);

        var chosen = new AppSettings { Version = 1, RotateMinutes = 30, InteractiveTimeoutSeconds = 20 };
        chosen.Upgrade();
        Assert.Equal(30, chosen.RotateMinutes);
        Assert.Equal(20, chosen.InteractiveTimeoutSeconds);

        // Already on the current version: a value equal to an old default was chosen on purpose.
        var current = new AppSettings { RotateMinutes = 10, MultiMonitorMode = MultiMonitorMode.Independent };
        current.Upgrade();
        Assert.Equal(10, current.RotateMinutes);
        Assert.Equal(MultiMonitorMode.Independent, current.MultiMonitorMode);
    }

    [Fact]
    public void Defaults_AreUnchangedByNormalize()
    {
        var s = new AppSettings();
        var before = System.Text.Json.JsonSerializer.Serialize(s);
        s.Normalize();
        Assert.Equal(before, System.Text.Json.JsonSerializer.Serialize(s));
    }

    [Fact]
    public void Normalize_ClampsNumbers()
    {
        var s = new AppSettings
        {
            ScrollSpeed = 99,
            RotateMinutes = -3,
            MosaicFlipSeconds = -5,
            Rows = 12,
            MaxConcurrentVideos = 50,
            FavoriteBoost = 0,
            OnThisDayBoost = 500,
            OnThisDayWindowDays = 365,
            InteractiveTimeoutSeconds = 1,
            CaptionSizePercent = 999,
        };
        s.Normalize();

        Assert.Equal(SettingLimits.ScrollSpeedMax, s.ScrollSpeed);
        Assert.Equal(SettingLimits.RotateMinutesMin, s.RotateMinutes);
        Assert.Equal(SettingLimits.MosaicFlipSecondsMin, s.MosaicFlipSeconds);
        Assert.Equal(SettingLimits.RowsMax, s.Rows);
        Assert.Equal(SettingLimits.MaxConcurrentVideosMax, s.MaxConcurrentVideos);

        var negative = new AppSettings { MaxConcurrentVideos = -7 };
        negative.Normalize();
        Assert.Equal(SettingLimits.NoVideoLimit, negative.MaxConcurrentVideos);
        Assert.Equal(SettingLimits.BoostMin, s.FavoriteBoost);
        Assert.Equal(SettingLimits.BoostMax, s.OnThisDayBoost);
        Assert.Equal(SettingLimits.OnThisDayWindowDaysMax, s.OnThisDayWindowDays);
        Assert.Equal(SettingLimits.InteractiveTimeoutSecondsMin, s.InteractiveTimeoutSeconds);
        Assert.Equal(SettingLimits.CaptionSizePercentMax, s.CaptionSizePercent);
    }

    [Fact]
    public void Normalize_ResetsUndefinedEnums()
    {
        var s = new AppSettings { DisplayStyles = new() { (DisplayStyle)42, DisplayStyle.Rotate }, MultiMonitorMode = (MultiMonitorMode)7 };
        s.Normalize();
        Assert.Equal(new[] { DisplayStyle.Wall }, s.DisplayStyles);
        Assert.Equal(MultiMonitorMode.SameStyle, s.MultiMonitorMode);
    }

    [Fact]
    public void NormalizeFolders_CleansList()
    {
        var result = AppSettings.NormalizeFolders(new[]
        {
            @"C:\Photos",
            @"c:\photos\",          // duplicate (case + trailing slash)
            "  ",
            null,
            @"relative\path",       // not absolute
            @"D:\Videos\..\Family", // resolved
            @"\\server\share\pics",
            @"C:\",                 // root keeps its separator
        });

        Assert.Equal(new[] { @"C:\Photos", @"D:\Family", @"\\server\share\pics", @"C:\" }, result);
    }

    [Fact]
    public void NormalizeFolders_NullGivesEmpty()
    {
        Assert.Empty(AppSettings.NormalizeFolders(null));
    }

    [Fact]
    public void Normalize_AllowsEmptyFolderList()
    {
        var s = new AppSettings { Folders = new List<string>() };
        s.Normalize();
        Assert.Empty(s.Folders);
    }

    [Fact]
    public void Clone_CopiesFolderListIndependently()
    {
        var s = new AppSettings { Folders = new List<string> { @"C:\A" }, ScrollSpeed = 7 };
        AppSettings copy = s.Clone();
        copy.Folders.Add(@"C:\B");
        copy.ScrollSpeed = 2;

        Assert.Equal(new[] { @"C:\A" }, s.Folders);
        Assert.Equal(7, s.ScrollSpeed);
    }
}
