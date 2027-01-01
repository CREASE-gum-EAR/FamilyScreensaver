using System.Text.Json.Serialization;
using FamilyScreensaver.Core.Layouts;

namespace FamilyScreensaver.Core.Settings;

public enum DisplayStyle
{
    Wall,
    Mosaic,

    /// <summary>Photo stacks (named Polaroid in settings files from before the rename, so kept as is).</summary>
    Polaroid,

    /// <summary>All of the others in turn. Only in older settings files; now it's <see cref="AppSettings.DisplayStyles"/>.</summary>
    Rotate,

    /// <summary>"Time &amp; Place Moments": one moment (the G cluster around a photo) at a time, fading to the next.</summary>
    Moments,

    /// <summary>"Splitting Cascade Random": one photo splits into two, each of those into two, and so on.</summary>
    CascadeRandom,

    /// <summary>"Splitting Cascade Time &amp; Place Moments": the same, with each round from one moment.</summary>
    CascadeMoments,
}

public enum MultiMonitorMode
{
    /// <summary>Each monitor runs its own layout and may show a different style.</summary>
    Independent,

    /// <summary>Every monitor shows the same style at the same time.</summary>
    SameStyle,
}

/// <summary>Allowed ranges for numeric settings; <see cref="AppSettings.Normalize"/> clamps to these.</summary>
public static class SettingLimits
{
    public const int RotateMinutesMin = 0, RotateMinutesMax = 240; // 0 = never
    public const int ScrollSpeedMin = 1, ScrollSpeedMax = 10;
    public const int MosaicFlipSecondsMin = 1, MosaicFlipSecondsMax = 60;
    public const int RowsMin = 2, RowsMax = 6;
    public const int MomentSecondsMin = 5, MomentSecondsMax = 120;
    public const int CascadeLevelsMin = 2, CascadeLevelsMax = 10;
    public const int CascadeSpeedUpPercentMin = 0, CascadeSpeedUpPercentMax = 50;

    /// <summary><see cref="AppSettings.MaxConcurrentVideos"/>: -1 = no limit, 0 = still frames only.</summary>
    public const int NoVideoLimit = -1, MaxConcurrentVideosMin = 0, MaxConcurrentVideosMax = 8;
    public const int BoostMin = 1, BoostMax = 20;
    public const int OnThisDayWindowDaysMin = 0, OnThisDayWindowDaysMax = 31;
    public const int InteractiveTimeoutSecondsMin = 3, InteractiveTimeoutSecondsMax = 30;
    public const int CaptionSizePercentMin = 50, CaptionSizePercentMax = 200;
    public const double RadiusKmMin = 1, RadiusKmMax = 500;
}

/// <summary>
/// User settings, stored as JSON in <see cref="AppPaths.SettingsFile"/>. Property initializers are the
/// defaults, so settings missing from an older file keep their default value.
/// </summary>
public sealed class AppSettings
{
    /// <summary>2: new defaults for rotation, auto-hide (5 s) and monitors (same style).
    /// 3: videos play the whole time they're on screen, with no limit on how many by default.
    /// 4: "On this day" window ±3 days.</summary>
    public const int CurrentVersion = 4;

    public int Version { get; set; } = CurrentVersion;

    /// <summary>Absolute paths of the photo/video folders to scan.</summary>
    public List<string> Folders { get; set; } = new() { DefaultPicturesFolder() };

    public bool IncludeSubfolders { get; set; } = true;
    public bool IncludeVideos { get; set; } = true;

    /// <summary>The styles to show, one or more, in the order of <see cref="StyleRotation.Cycle"/>.</summary>
    public List<DisplayStyle> DisplayStyles { get; set; } = StyleRotation.Cycle.ToList();

    /// <summary>The single style in files saved before <see cref="DisplayStyles"/>; <see cref="Upgrade"/> moves it there.</summary>
    [JsonPropertyName("DisplayStyle"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DisplayStyle? OldDisplayStyle { get; set; }

    /// <summary>Minutes between styles when there's more than one in <see cref="DisplayStyles"/>; 0 = never change.</summary>
    public int RotateMinutes { get; set; } = 5;

    /// <summary>1 (slowest) to 10 (fastest).</summary>
    public int ScrollSpeed { get; set; } = 3;

    /// <summary>Seconds between tile changes in the mosaic, and before the first split of a cascade.</summary>
    public int MosaicFlipSeconds { get; set; } = 4;

    /// <summary>"Time &amp; Place Moments": how long each moment stays on screen.</summary>
    public int MomentSeconds { get; set; } = 20;

    /// <summary>"Splitting Cascade": how many times the screen halves; 2 ends with 4 photos, 5 with 32, 10 with 1,024.</summary>
    public int CascadeLevels { get; set; } = 5;

    /// <summary>"Splitting Cascade": how much shorter the waits between splits get at each level; 0 = a steady pace.
    /// The first wait is <see cref="MosaicFlipSeconds"/>.</summary>
    public int CascadeSpeedUpPercent { get; set; } = 15;

    /// <summary>
    /// Rows of photos on the wall and the mosaic, whatever the screen's resolution; photo stacks size
    /// their photos to match. Fewer rows = bigger photos.
    /// </summary>
    public int Rows { get; set; } = 3;

    /// <summary>Videos playing at once; the rest show a still frame. -1 = no limit, 0 = stills only.</summary>
    public int MaxConcurrentVideos { get; set; } = SettingLimits.NoVideoLimit;

    public bool ShowCaptions { get; set; } = true;

    /// <summary>
    /// The font for the whole screensaver: captions, calendar and controls. Empty = the default, Arial.
    /// (Named when only captions used it; kept so existing settings files still load.)
    /// </summary>
    public string CaptionFont { get; set; } = "";

    /// <summary>Caption text size relative to normal, in percent (captions also scale with the tile).</summary>
    public int CaptionSizePercent { get; set; } = 100;

    /// <summary>Show a card with the current time and date among the photos, in every display style.</summary>
    public bool ShowClock { get; set; } = true;

    /// <summary>Weight multiplier for "on this day" items; 1 turns the boost off.</summary>
    public int OnThisDayBoost { get; set; } = 4;

    public int OnThisDayWindowDays { get; set; } = 3;
    public int FavoriteBoost { get; set; } = 3;
    public int InteractiveTimeoutSeconds { get; set; } = 5;
    public MultiMonitorMode MultiMonitorMode { get; set; } = MultiMonitorMode.SameStyle;

    /// <summary>Home and its radius, for "Near home" / "Away from home". Null until the user sets it.</summary>
    public SavedPlace? Home { get; set; }

    /// <summary>Other places to show photos around (L cycles through them).</summary>
    public List<SavedPlace> Places { get; set; } = new();

    /// <summary>Which photos to start with, by where they were taken (needs <see cref="Home"/> or a place).</summary>
    public StartLocationView StartLocation { get; set; } = StartLocationView.Everything;

    /// <summary>For <see cref="StartLocationView.AroundPlace"/> / <see cref="StartLocationView.NotAroundPlace"/>: the place's name.</summary>
    public string StartPlace { get; set; } = "";

    /// <summary>The family calendar.</summary>
    public CalendarSettings Calendar { get; set; } = new();

    /// <summary>The user's Pictures folder (follows OneDrive/known-folder redirection).</summary>
    public static string DefaultPicturesFolder()
    {
        string pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        return string.IsNullOrEmpty(pictures)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Pictures")
            : pictures;
    }

    public AppSettings Clone()
    {
        var copy = (AppSettings)MemberwiseClone();
        copy.Folders = new List<string>(Folders ?? new List<string>());
        copy.DisplayStyles = new List<DisplayStyle>(DisplayStyles ?? new List<DisplayStyle>());
        copy.Home = Home?.Clone();
        copy.Places = (Places ?? new List<SavedPlace>()).Select(p => p.Clone()).ToList();
        copy.Calendar = (Calendar ?? new CalendarSettings()).Clone();
        return copy;
    }

    /// <summary>
    /// Brings a file saved by an older version up to date: a setting still at that version's default
    /// (so most likely never chosen) moves to the new default. Call before <see cref="Normalize"/>.
    /// </summary>
    public void Upgrade()
    {
        if (Version < 2)
        {
            if (RotateMinutes == 10)
                RotateMinutes = 5;
            if (InteractiveTimeoutSeconds == 60)
                InteractiveTimeoutSeconds = 5;
            if (MultiMonitorMode == MultiMonitorMode.Independent)
                MultiMonitorMode = MultiMonitorMode.SameStyle;
        }
        if (Version < 3 && MaxConcurrentVideos == 3)
            MaxConcurrentVideos = SettingLimits.NoVideoLimit;
        if (Version < 4 && OnThisDayWindowDays == 7)
            OnThisDayWindowDays = 3;
        if (OldDisplayStyle is { } style)
        {
            DisplayStyles = style == DisplayStyle.Rotate ? StyleRotation.Cycle.ToList() : new List<DisplayStyle> { style };
            OldDisplayStyle = null;
        }
        Version = CurrentVersion;
    }

    /// <summary>
    /// Repairs values that a hand-edited or older file may contain: clamps numbers to
    /// <see cref="SettingLimits"/>, resets unknown enum values, and cleans the folder list
    /// (drops blank and relative paths and case-insensitive duplicates).
    /// </summary>
    public void Normalize()
    {
        Folders = NormalizeFolders(Folders);
        Calendar ??= new CalendarSettings();
        Calendar.Normalize();

        DisplayStyles = StyleRotation.Cycle.Where(s => DisplayStyles?.Contains(s) == true).ToList();
        if (DisplayStyles.Count == 0)
            DisplayStyles.Add(DisplayStyle.Wall);
        if (!Enum.IsDefined(MultiMonitorMode))
            MultiMonitorMode = MultiMonitorMode.SameStyle;

        RotateMinutes = Math.Clamp(RotateMinutes, SettingLimits.RotateMinutesMin, SettingLimits.RotateMinutesMax);
        ScrollSpeed = Math.Clamp(ScrollSpeed, SettingLimits.ScrollSpeedMin, SettingLimits.ScrollSpeedMax);
        MosaicFlipSeconds = Math.Clamp(MosaicFlipSeconds, SettingLimits.MosaicFlipSecondsMin, SettingLimits.MosaicFlipSecondsMax);
        Rows = Math.Clamp(Rows, SettingLimits.RowsMin, SettingLimits.RowsMax);
        MomentSeconds = Math.Clamp(MomentSeconds, SettingLimits.MomentSecondsMin, SettingLimits.MomentSecondsMax);
        CascadeLevels = Math.Clamp(CascadeLevels, SettingLimits.CascadeLevelsMin, SettingLimits.CascadeLevelsMax);
        CascadeSpeedUpPercent = Math.Clamp(CascadeSpeedUpPercent, SettingLimits.CascadeSpeedUpPercentMin, SettingLimits.CascadeSpeedUpPercentMax);

        MaxConcurrentVideos = MaxConcurrentVideos < 0
            ? SettingLimits.NoVideoLimit
            : Math.Min(MaxConcurrentVideos, SettingLimits.MaxConcurrentVideosMax);
        OnThisDayBoost = Math.Clamp(OnThisDayBoost, SettingLimits.BoostMin, SettingLimits.BoostMax);
        FavoriteBoost = Math.Clamp(FavoriteBoost, SettingLimits.BoostMin, SettingLimits.BoostMax);
        OnThisDayWindowDays = Math.Clamp(OnThisDayWindowDays, SettingLimits.OnThisDayWindowDaysMin, SettingLimits.OnThisDayWindowDaysMax);
        InteractiveTimeoutSeconds = Math.Clamp(InteractiveTimeoutSeconds,
            SettingLimits.InteractiveTimeoutSecondsMin, SettingLimits.InteractiveTimeoutSecondsMax);
        CaptionSizePercent = Math.Clamp(CaptionSizePercent, SettingLimits.CaptionSizePercentMin, SettingLimits.CaptionSizePercentMax);
        CaptionFont = CaptionFont?.Trim() ?? "";

        if (!Enum.IsDefined(StartLocation))
            StartLocation = StartLocationView.Everything;
        if (Home is not null && !Home.IsValid)
            Home = null;
        if (Home is not null)
        {
            Home.Name = "Home";
            Home.RadiusKm = ClampRadius(Home.RadiusKm);
        }
        Places = (Places ?? new List<SavedPlace>())
            .Where(p => p is not null && p.IsValid && !string.IsNullOrWhiteSpace(p.Name))
            .Select(p =>
            {
                p.Name = p.Name.Trim();
                p.RadiusKm = ClampRadius(p.RadiusKm);
                return p;
            })
            .ToList();

        StartPlace = StartPlace?.Trim() ?? "";
        if (StartLocation is StartLocationView.AroundPlace or StartLocationView.NotAroundPlace &&
            !Places.Any(p => string.Equals(p.Name, StartPlace, StringComparison.OrdinalIgnoreCase)))
            StartLocation = StartLocationView.Everything;
        if (StartLocation is not (StartLocationView.AroundPlace or StartLocationView.NotAroundPlace))
            StartPlace = "";
    }

    private static double ClampRadius(double km) =>
        double.IsFinite(km) ? Math.Clamp(km, SettingLimits.RadiusKmMin, SettingLimits.RadiusKmMax) : 30;

    /// <summary>Trims, makes absolute, removes trailing separators and case-insensitive duplicates.</summary>
    public static List<string> NormalizeFolders(IEnumerable<string?>? folders)
    {
        var result = new List<string>();
        if (folders is null)
            return result;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string? folder in folders)
        {
            if (string.IsNullOrWhiteSpace(folder))
                continue;

            string path = folder.Trim();
            if (!Path.IsPathFullyQualified(path))
                continue;

            try
            {
                path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                continue;
            }

            if (seen.Add(path))
                result.Add(path);
        }

        return result;
    }
}
