using System.IO;
using System.Windows;
using System.Windows.Controls;
using FamilyScreensaver.Core;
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
    private readonly Task<ReverseGeocoder?> _geocoder;
    private SettingsViewModel _model = null!;
    private CancellationTokenSource? _scanCancellation;
    private bool _closeAfterScan;
    private bool _fillingStartChoices;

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
        SetRange(CascadeLevelsSlider, SettingLimits.CascadeLevelsMin, SettingLimits.CascadeLevelsMax);
        SetRange(CascadeSpeedSlider, SettingLimits.CascadeSpeedUpPercentMin, SettingLimits.CascadeSpeedUpPercentMax);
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
        foreach (StyleEntry style in model.Styles)
            style.Changed += UpdateStyleNote;
        UpdateStyleNote();
    }

    private void OnRotateChanged(object sender, RoutedPropertyChangedEventArgs<double> e) => UpdateStyleNote();

    /// <summary>Says what happens when the ticked styles alone don't make it clear.</summary>
    private void UpdateStyleNote()
    {
        if (_model is null) // the slider is still being set up
            return;
        int chosen = _model.Styles.Count(s => s.IsChosen);
        RotateSlider.IsEnabled = chosen > 1;
        StyleNote.Text =
            chosen == 0 ? "Nothing is ticked, so the scrolling collage wall will be shown."
            : chosen > 1 && RotateSlider.Value < 1 ? "The style won't change by itself until you set \u201CChange style every\u201D below. The D key goes to the next one."
            : "";
        StyleNote.Visibility = StyleNote.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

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

    protected override void OnClosed(EventArgs e)
    {
        DisposeHiddenItems();
        base.OnClosed(e);
    }

    private void OnViewLogClick(object sender, RoutedEventArgs e)
    {
        new LogWindow { Owner = this }.ShowDialog();
    }
}
