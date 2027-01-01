using System.Windows;
using System.Windows.Controls;
using FamilyScreensaver.Core;
using FamilyScreensaver.Core.Diagnostics;
using FamilyScreensaver.Core.Geo;
using FamilyScreensaver.Core.Media;
using FamilyScreensaver.Settings;

namespace FamilyScreensaver.Windows;

public partial class SettingsWindow
{
    private sealed record PlaceMatch(string Label, double Latitude, double Longitude, string Display);

    /// <summary>Shows "near Columbus, OH" instead of bare coordinates once the place data is loaded.</summary>
    private async Task NamePlacesAsync()
    {
        try
        {
            if (await _geocoder is not { } geocoder)
                return;
            foreach (PlaceEntry entry in _model.Places)
                entry.NameLocation(geocoder);
            if (PlaceList.SelectedItem is PlaceEntry selected)
                WhereBox.Text = selected.WhereText;
        }
        catch (Exception ex)
        {
            Log.Warn("Naming saved places failed.", ex);
        }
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
        try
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
                if (geocoder is not null)
                    entry.NameLocation(geocoder);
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
        catch (Exception ex)
        {
            Log.Error("Finding a place failed.", ex);
            WhereStatus.Text = "Couldn't look up that place (see the log).";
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
}
