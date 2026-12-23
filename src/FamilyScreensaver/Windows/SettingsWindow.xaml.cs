using System.IO;
using System.Windows;
using System.Windows.Controls;
using FamilyScreensaver.Core;
using FamilyScreensaver.Core.Calendars;
using FamilyScreensaver.Core.Diagnostics;
using FamilyScreensaver.Core.Geo;
using FamilyScreensaver.Core.Media;
using FamilyScreensaver.Core.Settings;
using FamilyScreensaver.Settings;
using Microsoft.Win32;

namespace FamilyScreensaver.Windows;

public partial class SettingsWindow : Window
{
    private readonly SettingsStore _store;
    private SettingsViewModel _model = null!;
    private CancellationTokenSource? _scanCancellation;
    private bool _closeAfterScan;

    public SettingsWindow(SettingsStore store)
    {
        InitializeComponent();
        _store = store;
        LogPathText.Text = Log.FilePath ?? string.Empty;
        VersionText.Text = Core.VersionHistory.Current;
        EarlierVersions.ItemsSource = Core.VersionHistory.Versions.Skip(1).ToList();

        // Ranges must be set before binding, or the slider clips values to its default 0–10 range.
        SetRange(RotateSlider, SettingLimits.RotateMinutesMin, SettingLimits.RotateMinutesMax);
        SetRange(ScrollSlider, SettingLimits.ScrollSpeedMin, SettingLimits.ScrollSpeedMax);
        SetRange(RowsSlider, SettingLimits.RowsMin, SettingLimits.RowsMax);
        SetRange(MosaicSlider, SettingLimits.MosaicFlipSecondsMin, SettingLimits.MosaicFlipSecondsMax);
        SetRange(MomentSlider, SettingLimits.MomentSecondsMin, SettingLimits.MomentSecondsMax);
        SetRange(TimeoutSlider, SettingLimits.InteractiveTimeoutSecondsMin, SettingLimits.InteractiveTimeoutSecondsMax);
        SetRange(CaptionSizeSlider, SettingLimits.CaptionSizePercentMin, SettingLimits.CaptionSizePercentMax);
        SetRange(FavoriteSlider, SettingLimits.BoostMin, SettingLimits.BoostMax);
        SetRange(OnThisDaySlider, SettingLimits.BoostMin, SettingLimits.BoostMax);
        SetRange(WindowSlider, SettingLimits.OnThisDayWindowDaysMin, SettingLimits.OnThisDayWindowDaysMax);

        SetRange(CalendarEverySlider, CalendarSettings.EveryMinutesMin, CalendarSettings.EveryMinutesMax);
        SetRange(CalendarShowSlider, CalendarSettings.ShowSecondsMin, CalendarSettings.ShowSecondsMax);
        SetRange(AgendaWidthSlider, CalendarSettings.AgendaWidthPercentMin, CalendarSettings.AgendaWidthPercentMax);
        SetRange(FutureWeeksSlider, CalendarSettings.FutureWeeksMin, CalendarSettings.FutureWeeksMax);
        foreach (Slider slider in new[] { CalendarFontSlider, AgendaFontSlider, DetailFontSlider })
            SetRange(slider, CalendarSettings.FontPercentMin, CalendarSettings.FontPercentMax);

        SetModel(new SettingsViewModel(_store.Load()));
        LoadHiddenItems();
        _geocoder = Task.Run(() =>
        {
            try
            {
                return ReverseGeocoder.LoadEmbedded();
            }
            catch (Exception ex)
            {
                Log.Error("Loading place names failed.", ex);
                return null;
            }
        });
        _ = NamePlacesAsync();
    }

    // ---------- Places ----------

    private readonly Task<ReverseGeocoder?> _geocoder;

    /// <summary>Shows "near Columbus, OH" instead of bare coordinates once the place data is loaded.</summary>
    private async Task NamePlacesAsync()
    {
        if (await _geocoder is not { } geocoder)
            return;
        foreach (PlaceEntry entry in _model.Places)
            entry.NameLocation(geocoder);
        if (PlaceList.SelectedItem is PlaceEntry selected)
            WhereBox.Text = selected.WhereText;
    }

    private PlaceEntry? SelectedPlace => PlaceList.SelectedItem as PlaceEntry;

    private void OnPlaceSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        PlaceEntry? entry = SelectedPlace;
        PlaceEditor.IsEnabled = entry is not null;
        RemovePlaceButton.IsEnabled = entry is not null;
        RemovePlaceButton.Content = entry?.IsHome == true ? "Clear" : "Remove";
        WhereBox.Text = entry?.WhereText ?? string.Empty;
        ShowMatches(null);
        WhereStatus.Text = entry is { HasLocation: false }
            ? "Type a town or paste coordinates, then press Find. Or use Suggest… to pick from places in your photos."
            : string.Empty;
    }

    private void OnAddPlaceClick(object sender, RoutedEventArgs e)
    {
        var entry = PlaceEntry.NewPlace("New place");
        _model.Places.Add(entry);
        PlaceList.SelectedItem = entry;
        PlaceList.ScrollIntoView(entry);
        PlaceNameBox.Focus();
        PlaceNameBox.SelectAll();
    }

    private void OnRemovePlaceClick(object sender, RoutedEventArgs e)
    {
        if (SelectedPlace is not { } entry)
            return;
        if (entry.IsHome)
        {
            entry.ClearLocation();
            OnPlaceSelectionChanged(this, null!);
        }
        else
        {
            _model.Places.Remove(entry);
        }
    }

    private void OnWhereKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Enter)
        {
            e.Handled = true; // don't press OK
            OnFindPlaceClick(sender, e);
        }
    }

    private async void OnFindPlaceClick(object sender, RoutedEventArgs e)
    {
        if (SelectedPlace is not { } entry)
            return;
        string text = WhereBox.Text.Trim();
        ShowMatches(null);
        if (text.Length == 0)
        {
            WhereStatus.Text = "Type a town, or coordinates like 35.5951, -82.5515.";
            return;
        }

        ReverseGeocoder? geocoder = await _geocoder;
        if (GeoText.TryParseCoordinates(text, out double lat, out double lon))
        {
            entry.SetLocation(lat, lon, null);
            entry.NameLocation(geocoder!);
            WhereBox.Text = entry.WhereText;
            WhereStatus.Text = $"Set to {GeoText.FormatCoordinates(lat, lon)}.";
            return;
        }
        if (geocoder is null)
        {
            WhereStatus.Text = "Town names aren't available (see the log). Paste coordinates instead, like 35.5951, -82.5515.";
            return;
        }

        IReadOnlyList<(string Label, double Latitude, double Longitude)> matches = geocoder.Search(text, 12);
        if (matches.Count == 0)
        {
            WhereStatus.Text = $"No town found for \"{text}\". Try a bigger town nearby, \"Town, ST\", or coordinates from a map app.";
            return;
        }
        Apply(entry, matches[0]);
        if (matches.Count > 1)
        {
            ShowMatches(matches.Select(m => new PlaceMatch(m.Label, m.Latitude, m.Longitude, m.Label)).ToList(), selectFirst: true);
            WhereStatus.Text = "Not the right one? Pick another town with that name above.";
        }
    }

    private void OnMatchSelected(object sender, SelectionChangedEventArgs e)
    {
        if (MatchList.SelectedItem is PlaceMatch match && SelectedPlace is { } entry)
            Apply(entry, (match.Label, match.Latitude, match.Longitude));
    }

    private void Apply(PlaceEntry entry, (string Label, double Latitude, double Longitude) place)
    {
        entry.SetLocation(place.Latitude, place.Longitude, place.Label);
        WhereBox.Text = entry.WhereText;
        if (!entry.IsHome && entry.Name is "New place" or "")
            entry.Name = place.Label.Split(',')[0];
        WhereStatus.Text = string.Empty;
    }

    private void ShowMatches(IReadOnlyList<PlaceMatch>? matches, bool selectFirst = false)
    {
        MatchList.SelectionChanged -= OnMatchSelected;
        MatchList.ItemsSource = matches;
        MatchList.SelectedIndex = matches is not null && selectFirst ? 0 : -1;
        MatchList.SelectionChanged += OnMatchSelected;
        MatchList.Visibility = matches is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private sealed record PlaceMatch(string Label, double Latitude, double Longitude, string Display);

    /// <summary>Lists the places with the most photos (from the saved photo index) to pick from.</summary>
    private async void OnSuggestClick(object sender, RoutedEventArgs e)
    {
        // Suggest for the selected place; with none selected, for home (or a new place once home is set).
        PlaceEntry? entry = SelectedPlace;
        if (entry is null)
        {
            PlaceEntry home = _model.Places.First(p => p.IsHome);
            entry = home.HasLocation ? PlaceEntry.NewPlace("New place") : home;
            if (!entry.IsHome)
                _model.Places.Add(entry);
            PlaceList.SelectedItem = entry;
        }

        SuggestButton.IsEnabled = false;
        WhereStatus.Text = "Looking through your photos…";
        try
        {
            IReadOnlyList<PhotoCluster> clusters = await Task.Run(() =>
                FrequentPlaces.Find(new IndexCacheStore(AppPaths.IndexFile).Load().Items, max: 8));
            ReverseGeocoder? geocoder = await _geocoder;
            if (clusters.Count == 0)
            {
                WhereStatus.Text = "No photos with a location found yet. Let the screensaver run, or press Rescan now on the Photos tab, then try again.";
                return;
            }

            List<PlaceMatch> matches = clusters.Select(c =>
            {
                string name = geocoder?.Find(c.Latitude, c.Longitude) ?? GeoText.FormatCoordinates(c.Latitude, c.Longitude);
                return new PlaceMatch(name, c.Latitude, c.Longitude, $"{name}  —  {c.Count:N0} photos");
            }).ToList();

            // An empty place takes the top suggestion straight away; otherwise the user picks.
            bool fill = !entry.HasLocation;
            if (fill)
                Apply(entry, (matches[0].Label, matches[0].Latitude, matches[0].Longitude));
            ShowMatches(matches, selectFirst: fill);
            WhereStatus.Text = fill
                ? "Your most photographed place. Pick another from the list above if that's not right."
                : "Where you've taken the most photos. Pick one from the list above.";
            MatchList.IsDropDownOpen = !fill;
        }
        catch (Exception ex)
        {
            Log.Error("Suggesting places failed.", ex);
            WhereStatus.Text = "Couldn't read the photo index (see the log).";
        }
        finally
        {
            SuggestButton.IsEnabled = true;
        }
    }

    // ---------- Calendars ----------

    private CalendarEntry? SelectedCalendar => CalendarList.SelectedItem as CalendarEntry;

    private void OnCalendarSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        CalendarEditor.IsEnabled = RemoveCalendarButton.IsEnabled = SelectedCalendar is not null;
        CalendarStatusText.Text = "";
        UpdateCalendarMoveButtons();
    }

    private void UpdateCalendarMoveButtons()
    {
        int at = CalendarList.SelectedIndex;
        CalendarUpButton.IsEnabled = at > 0;
        CalendarDownButton.IsEnabled = at >= 0 && at < _model.Calendars.Count - 1;
    }

    private void OnCalendarUpClick(object sender, RoutedEventArgs e) => MoveCalendar(-1);

    private void OnCalendarDownClick(object sender, RoutedEventArgs e) => MoveCalendar(1);

    private void MoveCalendar(int by)
    {
        int from = CalendarList.SelectedIndex, to = from + by;
        if (from < 0 || to < 0 || to >= _model.Calendars.Count)
            return;
        _model.Calendars.Move(from, to);
        CalendarList.SelectedIndex = to;
        CalendarList.ScrollIntoView(CalendarList.SelectedItem);
        UpdateCalendarMoveButtons();
    }

    private void OnAddCalendarClick(object sender, RoutedEventArgs e)
    {
        string color = CalendarSettings.SourceColors.FirstOrDefault(c => _model.Calendars.All(x => x.Color != c)) ?? CalendarSettings.SourceColors[0];
        var entry = new CalendarEntry(new CalendarSource { Name = "New calendar", Color = color });
        _model.Calendars.Add(entry);
        CalendarList.SelectedItem = entry;
        CalendarList.ScrollIntoView(entry);
        UpdateCalendarMoveButtons();
        CalendarNameBox.Focus();
        CalendarNameBox.SelectAll();
    }

    private void OnRemoveCalendarClick(object sender, RoutedEventArgs e)
    {
        if (SelectedCalendar is { } entry)
            _model.Calendars.Remove(entry);
        UpdateCalendarMoveButtons();
    }

    /// <summary>Fetches the selected calendar now, to check its link.</summary>
    private async void OnTestCalendarClick(object sender, RoutedEventArgs e)
    {
        if (SelectedCalendar is not { } entry)
            return;
        CalendarSource source = entry.ToSource();
        TestCalendarButton.IsEnabled = false;
        CalendarStatusText.Text = "Checking…";
        string result;
        try
        {
            string text = await CalendarDownload.GetAsync(source.Link, CancellationToken.None);
            List<CalendarItem> items = await Task.Run(() => CalendarReader.Read(text, source, DateTime.Today, DateTime.Today.AddDays(30)));
            result = items.Count switch
            {
                0 => "It works. Nothing is on it for the next 30 days.",
                1 => $"It works: 1 event in the next 30 days ({items[0].Title}).",
                _ => $"It works: {items.Count:N0} events in the next 30 days, starting with {items[0].Title}.",
            };
        }
        catch (Exception ex) when (ex is CalendarException or FormatException)
        {
            result = ex.Message;
        }
        catch (Exception ex)
        {
            Log.Warn($"Testing a calendar failed: {ex.GetType().Name}."); // the message could contain the secret link
            result = "This calendar couldn't be read.";
        }
        TestCalendarButton.IsEnabled = true;
        if (SelectedCalendar == entry)
            CalendarStatusText.Text = result;
    }

    // ---------- Hidden items ----------

    private readonly System.Collections.ObjectModel.ObservableCollection<HiddenEntry> _hidden = new();
    private readonly HashSet<string> _toUnhide = new(StringComparer.OrdinalIgnoreCase);
    private readonly CancellationTokenSource _thumbnails = new();
    private readonly Media.ImageLoader _thumbnailLoader = new(maxConcurrentDecodes: 2);

    private void LoadHiddenItems()
    {
        HiddenList.ItemsSource = _hidden;
        foreach (string path in new UserMarksStore(AppPaths.MarksFile).Load().HiddenPaths())
            _hidden.Add(new HiddenEntry(path));
        UpdateHiddenCount();

        // Thumbnails load in the background, a couple at a time, in list order.
        _ = Task.Run(async () =>
        {
            foreach (HiddenEntry entry in _hidden.ToList())
            {
                if (_thumbnails.IsCancellationRequested)
                    return;
                try
                {
                    await entry.LoadAsync(_thumbnailLoader, _thumbnails.Token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        });
    }

    private void UpdateHiddenCount()
    {
        HiddenCount.Text = _hidden.Count == 0
            ? "Nothing is hidden."
            : $"{_hidden.Count:N0} hidden" + (_toUnhide.Count > 0 ? $" · {_toUnhide.Count:N0} will be unhidden when you press OK" : "");
    }

    private void OnHiddenSelectionChanged(object sender, SelectionChangedEventArgs e) =>
        UnhideButton.IsEnabled = HiddenList.SelectedItems.Count > 0;

    private void OnUnhideClick(object sender, RoutedEventArgs e)
    {
        foreach (HiddenEntry entry in HiddenList.SelectedItems.Cast<HiddenEntry>().ToList())
        {
            _toUnhide.Add(entry.Path);
            _hidden.Remove(entry);
        }
        UpdateHiddenCount();
    }

    /// <summary>Applies unhides to the marks file as it is now (the screensaver may have changed it).</summary>
    private void SaveUnhides()
    {
        if (_toUnhide.Count == 0)
            return;
        var store = new UserMarksStore(AppPaths.MarksFile);
        UserMarks marks = store.Load();
        foreach (string path in _toUnhide)
            marks.SetHidden(path, false);
        store.Save(marks);
        Log.Info($"Unhid {_toUnhide.Count} item(s) in settings.");
    }

    protected override void OnClosed(EventArgs e)
    {
        _thumbnails.Cancel();
        base.OnClosed(e);
    }

    private static void SetRange(Slider slider, int min, int max)
    {
        slider.Minimum = min;
        slider.Maximum = max;
    }

    private void SetModel(SettingsViewModel model)
    {
        _model = model;
        DataContext = model;
        ShowStartChoices();
    }

    private bool _fillingStartChoices;

    private void ShowStartChoices()
    {
        _fillingStartChoices = true;
        StartWithBox.ItemsSource = _model.StartChoices;
        StartWithBox.SelectedItem = _model.SelectedStart;
        _fillingStartChoices = false;
    }

    /// <summary>Places may have been added, renamed or removed since the list was built.</summary>
    private void OnStartWithDropDownOpened(object? sender, EventArgs e)
    {
        _fillingStartChoices = true;
        _model.RefreshStartChoices();
        _fillingStartChoices = false;
        ShowStartChoices();
    }

    private void OnStartWithChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_fillingStartChoices && StartWithBox.SelectedItem is StartChoice choice)
            _model.SelectedStart = choice;
    }

    private void OnAddFolderClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Choose folders with photos and videos",
            Multiselect = true,
        };
        if (dialog.ShowDialog(this) == true)
            _model.AddFolders(dialog.FolderNames);
    }

    private void OnRemoveFolderClick(object sender, RoutedEventArgs e)
    {
        foreach (FolderEntry entry in FolderList.SelectedItems.Cast<FolderEntry>().ToList())
            _model.Folders.Remove(entry);
    }

    private void OnFolderSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        RemoveFolderButton.IsEnabled = FolderList.SelectedItems.Count > 0;
    }

    private void OnResetClick(object sender, RoutedEventArgs e)
    {
        AppSettings current = _model.ToSettings();
        var defaults = new AppSettings
        {
            Folders = current.Folders, Home = current.Home, Places = current.Places,
            StartLocation = current.StartLocation, StartPlace = current.StartPlace,
            Calendar = new CalendarSettings { Sources = current.Calendar.Sources },
        };
        SetModel(new SettingsViewModel(defaults));
        _ = NamePlacesAsync();
    }

    private void OnOkClick(object sender, RoutedEventArgs e)
    {
        try
        {
            _model.RefreshStartChoices(); // a removed place can't stay the start choice
            _store.Save(_model.ToSettings());
            SaveUnhides();
            Close();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Could not save settings.", ex);
            MessageBox.Show(this, $"Your settings could not be saved:\n\n{ex.Message}",
                "Family Screensaver", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnCancelClick(object sender, RoutedEventArgs e) => Close();

    private async void OnRescanClick(object sender, RoutedEventArgs e)
    {
        if (_scanCancellation is not null)
        {
            _scanCancellation.Cancel();
            RescanButton.IsEnabled = false;
            ScanStatus.Text = "Stopping…";
            return;
        }

        // Scan the folders as currently shown in the dialog, even if not saved yet.
        AppSettings settings = _model.ToSettings();
        settings.Normalize();
        var indexer = new MediaIndexer(IndexerOptions.FromSettings(settings),
            new IndexCacheStore(AppPaths.IndexFile), new MetadataReader());

        _scanCancellation = new CancellationTokenSource();
        RescanButton.Content = "Stop";
        ScanStatus.Text = "Loading the saved index…";
        try
        {
            await Task.Run(indexer.LoadCache);
            var progress = new Progress<ScanProgress>(p => ScanStatus.Text = p.EnumerationComplete
                ? $"Reading new and changed files: {p.Read:N0} of {p.ToRead:N0}…"
                : $"Looking for files: {p.FilesFound:N0} found…");
            ScanResult result = await indexer.ScanAsync(progress, _scanCancellation.Token);
            ScanStatus.Text = Describe(result);
        }
        catch (Exception ex)
        {
            Log.Error("Rescan failed.", ex);
            ScanStatus.Text = $"The scan failed: {ex.Message}";
        }
        finally
        {
            _scanCancellation.Dispose();
            _scanCancellation = null;
            RescanButton.Content = "Rescan now";
            RescanButton.IsEnabled = true;
        }

        if (_closeAfterScan)
            Close();
    }

    private static string Describe(ScanResult r)
    {
        if (r.Cancelled)
            return $"Stopped. {r.Total:N0} photos and videos indexed so far; the rest will be read next time.";

        string text = $"{r.Total:N0} photos and videos. {r.Added:N0} new, {r.Updated:N0} changed, {r.Removed:N0} removed.";
        if (r.Unreadable > 0)
            text += $" {r.Unreadable:N0} couldn't be opened (see Log).";
        if (r.MissingFolders.Count > 0)
            text += $" Not available: {string.Join(", ", r.MissingFolders)}.";
        return text;
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        // Let a running scan stop and save its progress before the app exits.
        if (_scanCancellation is not null)
        {
            e.Cancel = true;
            _closeAfterScan = true;
            _scanCancellation.Cancel();
            ScanStatus.Text = "Stopping…";
            IsEnabled = false;
        }
        base.OnClosing(e);
    }

    private void OnViewLogClick(object sender, RoutedEventArgs e)
    {
        new LogWindow { Owner = this }.ShowDialog();
    }
}
