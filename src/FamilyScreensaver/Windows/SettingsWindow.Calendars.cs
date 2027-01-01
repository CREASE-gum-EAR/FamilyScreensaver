using System.Windows;
using System.Windows.Controls;
using FamilyScreensaver.Core.Calendars;
using FamilyScreensaver.Core.Diagnostics;
using FamilyScreensaver.Core.Settings;
using FamilyScreensaver.Settings;

namespace FamilyScreensaver.Windows;

public partial class SettingsWindow
{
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
}
