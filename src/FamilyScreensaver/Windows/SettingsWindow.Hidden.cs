using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using FamilyScreensaver.Core;
using FamilyScreensaver.Core.Diagnostics;
using FamilyScreensaver.Core.Settings;
using FamilyScreensaver.Settings;

namespace FamilyScreensaver.Windows;

public partial class SettingsWindow
{
    private readonly ObservableCollection<HiddenEntry> _hidden = new();
    private readonly HashSet<string> _toUnhide = new(StringComparer.OrdinalIgnoreCase);
    private readonly CancellationTokenSource _thumbnails = new();
    private readonly Media.ImageLoader _thumbnailLoader = new(maxConcurrentDecodes: 2);
    private Task? _thumbnailTask;

    private void LoadHiddenItems()
    {
        HiddenList.ItemsSource = _hidden;
        foreach (string path in new UserMarksStore(AppPaths.MarksFile).Load().HiddenPaths())
            _hidden.Add(new HiddenEntry(path));
        UpdateHiddenCount();

        // Thumbnails load in the background, a couple at a time, in list order.
        List<HiddenEntry> snapshot = _hidden.ToList();
        _thumbnailTask = Task.Run(async () =>
        {
            foreach (HiddenEntry entry in snapshot)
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

    private void DisposeHiddenItems()
    {
        _thumbnails.Cancel();
        if (_thumbnailTask is null)
        {
            _thumbnails.Dispose();
            _thumbnailLoader.Dispose();
        }
        else
        {
            _ = _thumbnailTask.ContinueWith(_ =>
            {
                _thumbnails.Dispose();
                _thumbnailLoader.Dispose();
            }, TaskScheduler.Default);
        }
    }
}
