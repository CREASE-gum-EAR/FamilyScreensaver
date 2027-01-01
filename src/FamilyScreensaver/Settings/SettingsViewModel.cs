using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using FamilyScreensaver.Core.Settings;

namespace FamilyScreensaver.Settings;

/// <summary>A labelled enum value for combo boxes.</summary>
public sealed record Choice<T>(T Value, string Label);

/// <summary>One "Start with" option; <see cref="Place"/> is set for the around / not-around choices.</summary>
public sealed record StartChoice(StartLocationView View, PlaceEntry? Place, string Label);

/// <summary>A display style and whether it's ticked.</summary>
public sealed class StyleEntry(DisplayStyle style, string label)
{
    private bool _isChosen;

    public DisplayStyle Style { get; } = style;
    public string Label { get; } = label;
    public bool IsChosen
    {
        get => _isChosen;
        set
        {
            _isChosen = value;
            Changed?.Invoke();
        }
    }

    public event Action? Changed;
}

/// <summary>A folder in the settings list; checks in the background whether it is reachable.</summary>
public sealed class FolderEntry : INotifyPropertyChanged
{
    private string _status = "";

    public FolderEntry(string path)
    {
        Path = path;
        // Directory.Exists can block for seconds on an offline network drive; keep it off the UI thread.
        _ = Task.Run(() => Directory.Exists(path)).ContinueWith(
            t => Status = t.Result ? "" : "(not found)",
            TaskScheduler.FromCurrentSynchronizationContext());
    }

    public string Path { get; }

    public string Status
    {
        get => _status;
        private set
        {
            _status = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Status)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>
/// Backs the settings window. Scalar settings bind straight to <see cref="Settings"/> (a working copy);
/// the folder list needs change notification so it lives in <see cref="Folders"/>.
/// </summary>
public sealed class SettingsViewModel
{
    public SettingsViewModel(AppSettings settings)
    {
        Settings = settings.Clone();
        Folders = new ObservableCollection<FolderEntry>(Settings.Folders.Select(f => new FolderEntry(f)));
        Places = new ObservableCollection<PlaceEntry>(
            new[] { PlaceEntry.ForHome(Settings.Home) }.Concat(Settings.Places.Select(PlaceEntry.ForPlace)));

        Calendars = new ObservableCollection<CalendarEntry>(Settings.Calendar.Sources.Select(s => new CalendarEntry(s)));

        foreach (StyleEntry entry in Styles)
            entry.IsChosen = Settings.DisplayStyles.Contains(entry.Style);

        RefreshStartChoices();
        SelectedStart = StartChoices.FirstOrDefault(c => c.View == Settings.StartLocation &&
                            (c.Place is null || string.Equals(c.Place.Name, Settings.StartPlace, StringComparison.OrdinalIgnoreCase)))
                        ?? StartChoices[0];
    }

    public ObservableCollection<CalendarEntry> Calendars { get; }

    public static IReadOnlyList<Choice<CalendarRange>> CalendarRanges { get; } = new[]
    {
        new Choice<CalendarRange>(CalendarRange.Weeks, "This week and the weeks after it"),
        new Choice<CalendarRange>(CalendarRange.Month, "The current month"),
    };

    public static IReadOnlyList<Choice<AgendaSide>> AgendaSides { get; } = new[]
    {
        new Choice<AgendaSide>(AgendaSide.Left, "Left of the calendar"),
        new Choice<AgendaSide>(AgendaSide.Right, "Right of the calendar"),
    };

    public static IReadOnlyList<Choice<DayOfWeek>> WeekStarts { get; } = new[]
    {
        new Choice<DayOfWeek>(DayOfWeek.Sunday, "Sunday"),
        new Choice<DayOfWeek>(DayOfWeek.Monday, "Monday"),
    };

    /// <summary>Home (always first), then the other saved places.</summary>
    public ObservableCollection<PlaceEntry> Places { get; }

    /// <summary>
    /// "Start with": everything; near / away from home (once home is set); then, for each saved place,
    /// around it and everything but it. Rebuilt with <see cref="RefreshStartChoices"/> as places change.
    /// </summary>
    public ObservableCollection<StartChoice> StartChoices { get; } = new();

    public StartChoice? SelectedStart { get; set; }

    /// <summary>Rebuilds <see cref="StartChoices"/> from the places as they are now, keeping the selection if it still exists.</summary>
    public void RefreshStartChoices()
    {
        StartChoice? current = SelectedStart;
        StartChoices.Clear();
        StartChoices.Add(new StartChoice(StartLocationView.Everything, null, "Photos from everywhere"));
        PlaceEntry home = Places.First(p => p.IsHome);
        if (home.HasLocation)
        {
            StartChoices.Add(new StartChoice(StartLocationView.NearHome, null, "Only photos taken near home"));
            StartChoices.Add(new StartChoice(StartLocationView.AwayFromHome, null, "Only photos taken away from home"));
        }
        foreach (PlaceEntry place in Places.Where(p => !p.IsHome && p.HasLocation && !string.IsNullOrWhiteSpace(p.Name)))
        {
            string name = place.Name.Trim();
            StartChoices.Add(new StartChoice(StartLocationView.AroundPlace, place, $"Only photos taken around {name}"));
            StartChoices.Add(new StartChoice(StartLocationView.NotAroundPlace, place, $"Everything except around {name}"));
        }
        SelectedStart = current is null ? null
            : StartChoices.FirstOrDefault(c => c.View == current.View && c.Place == current.Place) ?? StartChoices[0];
    }

    public AppSettings Settings { get; }

    public ObservableCollection<FolderEntry> Folders { get; }

    public IReadOnlyList<StyleEntry> Styles { get; } = new[]
    {
        new StyleEntry(DisplayStyle.Wall, "Scrolling collage wall"),
        new StyleEntry(DisplayStyle.Mosaic, "Shifting mosaic grid"),
        new StyleEntry(DisplayStyle.Polaroid, "Photo stacks"),
        new StyleEntry(DisplayStyle.Moments, "Time & Place Moments"),
        new StyleEntry(DisplayStyle.CascadeRandom, "Splitting Cascade Random"),
        new StyleEntry(DisplayStyle.CascadeMoments, "Splitting Cascade Time & Place Moments"),
    };

    public static IReadOnlyList<Choice<MultiMonitorMode>> MultiMonitorModes { get; } = new[]
    {
        new Choice<MultiMonitorMode>(MultiMonitorMode.SameStyle, "Same style on every screen"),
        new Choice<MultiMonitorMode>(MultiMonitorMode.Independent, "Each screen on its own (styles may differ)"),
    };

    public static IReadOnlyList<Choice<int>> VideoLimits { get; } =
        new[] { new Choice<int>(SettingLimits.NoVideoLimit, "No limit (every video on screen plays)") }
            .Concat(Enumerable.Range(1, SettingLimits.MaxConcurrentVideosMax)
                .Select(n => new Choice<int>(n, n == 1 ? "1 video" : $"{n} videos")))
            .Append(new Choice<int>(0, "None (show still frames only)"))
            .ToList();

    /// <summary>"Default", then every installed font by name.</summary>
    public static IReadOnlyList<FontChoice> CaptionFonts { get; } = BuildFontList();

    private static IReadOnlyList<FontChoice> BuildFontList()
    {
        var fonts = new List<FontChoice>
        {
            new("", "Default (Arial)", new System.Windows.Media.FontFamily("Arial")),
        };
        foreach (var family in System.Windows.Media.Fonts.SystemFontFamilies
                     .Select(f => (Family: f, Name: f.FamilyNames.TryGetValue(System.Windows.Markup.XmlLanguage.GetLanguage("en-us"), out string? n) ? n : f.Source))
                     .GroupBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
                     .Select(g => g.First())
                     .OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            fonts.Add(new FontChoice(family.Name, family.Name, family.Family));
        }
        return fonts;
    }

    /// <summary>Adds folders not already in the list. Returns how many were added.</summary>
    public int AddFolders(IEnumerable<string> paths)
    {
        var existing = Folders.Select(f => f.Path).ToList();
        int added = 0;
        foreach (string path in AppSettings.NormalizeFolders(paths))
        {
            if (existing.Contains(path, StringComparer.OrdinalIgnoreCase))
                continue;
            existing.Add(path);
            Folders.Add(new FolderEntry(path));
            added++;
        }
        return added;
    }

    /// <summary>The edited settings, ready to save.</summary>
    public AppSettings ToSettings()
    {
        AppSettings result = Settings.Clone();
        result.Folders = Folders.Select(f => f.Path).ToList();
        result.DisplayStyles = Styles.Where(s => s.IsChosen).Select(s => s.Style).ToList();
        result.Home = Places.First(p => p.IsHome).ToSavedPlace();
        result.Places = Places.Where(p => !p.IsHome && !string.IsNullOrWhiteSpace(p.Name))
                              .Select(p => p.ToSavedPlace())
                              .OfType<SavedPlace>()
                              .ToList();
        result.Calendar.Sources = Calendars.Select(c => c.ToSource()).ToList();
        StartChoice start = SelectedStart ?? StartChoices[0];
        result.StartLocation = start.View;
        result.StartPlace = start.Place?.Name.Trim() ?? "";
        return result;
    }
}
