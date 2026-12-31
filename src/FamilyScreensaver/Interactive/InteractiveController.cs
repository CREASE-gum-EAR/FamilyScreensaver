using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FamilyScreensaver.Calendars;
using FamilyScreensaver.Core.Diagnostics;
using FamilyScreensaver.Core.Geo;
using FamilyScreensaver.Core.Input;
using FamilyScreensaver.Core.Layouts;
using FamilyScreensaver.Core.Media;
using FamilyScreensaver.Core.Settings;
using FamilyScreensaver.Input;
using FamilyScreensaver.Interop;
using FamilyScreensaver.Layouts;
using FamilyScreensaver.Media;
using FamilyScreensaver.Windows;

namespace FamilyScreensaver.Interactive;

/// <summary>
/// Interactive mode: selecting tiles (arrow keys or mouse) across all monitors, and the actions on
/// them (full screen, sound, favorite, hide), plus the global ones ("On this day", keep the screen on,
/// help, rewind/fast-forward). UI thread only.
/// </summary>
internal sealed class InteractiveController : IDisposable
{
    private static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(150);
    private const double ScrubStep = 0.25;       // screens per key press
    private const double WheelScrubStep = 0.15;  // screens per wheel notch
    private const double PointerSelectDistance = 4;

    private readonly IReadOnlyList<SaverWindow> _windows;
    private readonly InputController _input;
    private readonly MediaLibrary _library;
    private readonly ImageLoader _loader;
    private readonly VideoTileController _videos;
    private readonly PlaceNames _places;
    private readonly CalendarController _calendar;
    private readonly IReadOnlyList<LocationFilter> _locationCycle;
    private readonly Dictionary<SaverWindow, FullScreenViewer> _viewers = new();
    private readonly KeepAwakeSchedule _keepAwake = new();
    private readonly DispatcherTimer _timer;
    private readonly Func<SaverWindow?, (IReadOnlyList<SaverWindow> Changed, DisplayStyle Style)> _nextStyle;

    private SaverWindow? _selectedWindow;
    private MediaItem? _selected;
    private Rect _selectedBounds;
    private SaverWindow? _pointerWindow;
    private Point _lastPointer = new(double.NaN, double.NaN);
    private SaverWindow? _guideWindow;
    private bool _aroundHere;
    private int _ticks;

    public InteractiveController(IReadOnlyList<SaverWindow> windows, InputController input, MediaLibrary library,
        ImageLoader loader, VideoTileController videos, PlaceNames places, CalendarController calendar, AppSettings settings,
        Func<SaverWindow?, (IReadOnlyList<SaverWindow> Changed, DisplayStyle Style)> nextStyle)
    {
        _nextStyle = nextStyle;
        _places = places;
        _calendar = calendar;
        _calendar.OpenChanged += (_, _) => UpdateHold();
        _locationCycle = LocationFilter.Cycle(settings.Home, settings.Places);
        _windows = windows;
        _input = input;
        _library = library;
        _loader = loader;
        _videos = videos;

        foreach (SaverWindow window in windows)
        {
            window.SetAutoResumeSeconds(settings.InteractiveTimeoutSeconds);
            var viewer = new FullScreenViewer(window, loader, videos);
            viewer.StateChanged += (_, _) => UpdateHold();
            viewer.SoundRequested += (_, _) => ToggleSound();
            _viewers[window] = viewer;
        }

        _input.CommandReceived += OnCommand;
        // Esc closes what is open (full screen, a calendar event); only Esc twice outside those exits.
        _input.EscapeHandler = () =>
        {
            if (_calendar.CloseEvent())
                return true;
            if (!_viewers.Values.Any(v => v.IsOpen))
                return false;
            ToggleFullScreen();
            return true;
        };
        _input.Pointer += OnPointer;
        _input.ModeChanged += (_, _) => OnModeChanged();
        _videos.AudioChanged += (_, _) => UpdateHold();

        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TickInterval };
        _timer.Tick += (_, _) => OnTick();
        _timer.Start();
        UpdateBadges();
    }

    /// <summary>C: the user wants to leave the screensaver for its Settings window.</summary>
    public event EventHandler? SettingsRequested;

    private bool IsInteractive => _input.Mode == SaverMode.Interactive;

    private void OnModeChanged()
    {
        if (IsInteractive)
        {
            UpdateDisplayRest(); // input: videos play again at once
            RefreshStatus();
            return;
        }

        // Back to the slideshow: close the guide and full-screen views, and drop the selection.
        CloseGuide();
        foreach (FullScreenViewer viewer in _viewers.Values)
            viewer.Close();
        ClearSelection();
        UpdateHold();
    }

    private void OnTick()
    {
        _ticks++;
        if (_keepAwake.Expire(DateTime.Now))
        {
            ApplyKeepAwake();
            Log.Info("Keep-screen-on time is up.");
            if (IsInteractive)
                ToastAll("Keep-screen-on time is up");
            RefreshStatus();
        }
        // When resting, look at every tick whether someone is back, so the videos carry on at once.
        if (_ticks % RestCheckTicks == 0 || (_videos.IsResting && NativeMethods.IdleTime() < TimeSpan.FromSeconds(1)))
            UpdateDisplayRest();

        if (!IsInteractive)
            return;

        // Tiles can move (rewind, a new print dropping) or go away (scrolled off, replaced).
        UpdateSelection();
        if (_ticks % 13 == 0)
            RefreshStatus();
    }

    // ---------- Commands ----------

    private void OnCommand(object? sender, SaverCommand command)
    {
        try
        {
            if (_calendar.OnCommand(command))
                return;
            switch (command)
            {
                case SaverCommand.ToggleCalendar: ToggleCalendar(); break;
                case SaverCommand.SelectLeft: Navigate(NavDirection.Left); break;
                case SaverCommand.SelectRight: Navigate(NavDirection.Right); break;
                case SaverCommand.SelectUp: Navigate(NavDirection.Up); break;
                case SaverCommand.SelectDown: Navigate(NavDirection.Down); break;
                case SaverCommand.ToggleFullScreen: ToggleFullScreen(); break;
                case SaverCommand.ToggleMute: ToggleSound(); break;
                case SaverCommand.ToggleFavorite: ToggleFavorite(); break;
                case SaverCommand.Hide: HideSelected(); break;
                case SaverCommand.ToggleOnThisDay: ToggleOnThisDay(); break;
                case SaverCommand.KeepAwake: CycleKeepAwake(); break;
                case SaverCommand.CycleLocation: CycleLocation(); break;
                case SaverCommand.AroundHere: ToggleAroundHere(); break;
                case SaverCommand.FlipLocation: FlipLocation(); break;
                case SaverCommand.OpenSettings: SettingsRequested?.Invoke(this, EventArgs.Empty); break;
                case SaverCommand.NextStyle: NextStyle(); break;
                case SaverCommand.ToggleHelp: ToggleHelp(); break;
                case SaverCommand.Rewind:
                    if (!SeekFullScreenVideo(-VideoJump))
                        Scrub(-ScrubStep, null);
                    break;
                case SaverCommand.Forward:
                    if (!SeekFullScreenVideo(VideoJump))
                        Scrub(ScrubStep, null);
                    break;
                case SaverCommand.PlayPause: PlayPause(); break;
            }
        }
        catch (Exception ex)
        {
            // An action failing must never take the screensaver down.
            Log.Error($"Interactive command {command} failed.", ex);
        }
    }

    private void OnPointer(object? sender, PointerEventArgs e)
    {
        if (_guideWindow is not null)
            return; // the guide covers the photos; the mouse only scrolls it
        _pointerWindow = e.Window;
        if (_calendar.IsShowing)
        {
            _calendar.OnPointer(e);
            return;
        }
        bool fullScreen = _viewers[e.Window].IsOpen;
        switch (e.Action)
        {
            case PointerAction.Move:
                if (!double.IsNaN(_lastPointer.X) && (e.Position - _lastPointer).Length < PointerSelectDistance)
                    return;
                _lastPointer = e.Position;
                if (!fullScreen)
                    SelectAt(e.Window, e.Position);
                break;
            case PointerAction.Click:
                if (!fullScreen)
                    SelectAt(e.Window, e.Position);
                break;
            case PointerAction.DoubleClick:
                if (!fullScreen)
                    SelectAt(e.Window, e.Position);
                ToggleFullScreen();
                break;
            case PointerAction.Wheel:
                if (!fullScreen)
                    Scrub(-Math.Sign(e.WheelDelta) * WheelScrubStep * Math.Max(1, Math.Abs(e.WheelDelta) / 120), e.Window);
                break;
        }
    }

    // ---------- Selection ----------

    private readonly record struct TileBounds(SelectableTile Tile, Rect Bounds);

    private static List<TileBounds> VisibleTiles(SaverWindow window)
    {
        var result = new List<TileBounds>();
        if (window.Host is null)
            return result;
        var screen = new Rect(0, 0, window.ActualWidth, window.ActualHeight);
        foreach (SelectableTile tile in window.Host.GetSelectableTiles())
        {
            if (BoundsIn(window, tile.Element) is { } bounds && bounds.IntersectsWith(screen))
                result.Add(new TileBounds(tile, bounds));
        }
        return result;
    }

    private static Rect? BoundsIn(SaverWindow window, FrameworkElement element)
    {
        if (!element.IsVisible || element.ActualWidth <= 0)
            return null;
        try
        {
            return element.TransformToAncestor(window).TransformBounds(new Rect(element.RenderSize));
        }
        catch (InvalidOperationException)
        {
            return null; // no longer in this window
        }
    }

    private static CellRect ToCell(Rect r) => new(r.X, r.Y, r.Width, r.Height);

    private void Navigate(NavDirection direction)
    {
        // In full screen, ← → step through the photos in the item's own folder, in date order.
        if (direction is NavDirection.Left or NavDirection.Right &&
            _viewers.FirstOrDefault(v => v.Value.IsOpen) is { Key: { } fullWindow, Value: { } fullViewer })
        {
            BrowseFolder(fullWindow, fullViewer, direction == NavDirection.Left ? -1 : 1);
            return;
        }

        if (_selected is null || _selectedWindow is null)
        {
            // Start in the middle of the screen the mouse was last on (or the main one).
            SaverWindow window = _pointerWindow ?? _windows[0];
            List<TileBounds> start = VisibleTiles(window);
            int first = SpatialNavigator.Nearest(start.Select(t => ToCell(t.Bounds)).ToList(), window.ActualWidth / 2, window.ActualHeight / 2);
            if (first >= 0)
                Select(window, start[first]);
            else
                ToastOn(window, "Nothing to select yet");
            return;
        }

        SaverWindow fromWindow = _selectedWindow;
        List<TileBounds> tiles = VisibleTiles(fromWindow);
        var rects = tiles.Select(t => ToCell(t.Bounds)).ToList();
        int current = tiles.FindIndex(t => SameItem(t.Tile.Item, _selected));
        if (current < 0)
        {
            rects.Add(ToCell(_selectedBounds));
            current = rects.Count - 1;
        }

        int next = SpatialNavigator.Next(rects, current, direction);
        if (next >= 0 && next < tiles.Count)
        {
            Select(_selectedWindow, tiles[next]);
        }
        else if (NeighborWindow(_selectedWindow, direction) is { } other)
        {
            // Off the edge of this screen: carry on onto the next monitor that way.
            List<TileBounds> otherTiles = VisibleTiles(other);
            Rect from = _selectedBounds;
            double along = direction is NavDirection.Left or NavDirection.Right
                ? (from.Y + from.Height / 2) / Math.Max(1, _selectedWindow.ActualHeight) * other.ActualHeight
                : (from.X + from.Width / 2) / Math.Max(1, _selectedWindow.ActualWidth) * other.ActualWidth;
            int entry = SpatialNavigator.EnterFrom(otherTiles.Select(t => ToCell(t.Bounds)).ToList(), direction,
                other.ActualWidth, other.ActualHeight, along);
            if (entry >= 0)
                Select(other, otherTiles[entry]);
        }
        else
        {
            return;
        }

        // In full screen, ↑ ↓ step through the photos on screen.
        if (_viewers.Values.FirstOrDefault(v => v.IsOpen) is { } viewer)
        {
            if (viewer != _viewers[_selectedWindow!])
                viewer.Close();
            OpenFullScreen();
        }
    }

    /// <summary>
    /// Shows the photo or video before or after the full-screen one in its folder (by date taken), even
    /// if the screensaver's filters would leave it out. Hidden items are skipped.
    /// </summary>
    private void BrowseFolder(SaverWindow window, FullScreenViewer viewer, int delta)
    {
        if (viewer.Item is not { } current)
            return;
        FolderBrowser folder = FolderFor(current);
        if (folder.Step(current, delta) is not { } next)
        {
            ToastOn(window, delta < 0 ? "This is the earliest one in its folder" : "This is the latest one in its folder");
            return;
        }

        SilenceAll(except: null);
        _selectedWindow?.ShowSelection(null, false);
        _selectedWindow = window;
        _selected = next;
        viewer.Show(next, placeholder: null);
        if (next.Kind == MediaKind.Video)
            SilenceAll(except: viewer); // a full-screen video starts with sound: the only one
        ShowFullScreenInfo(window, next);
        UpdateHold();
    }

    private FolderBrowser? _folder;

    /// <summary>The folder list for <paramref name="item"/>, reused while browsing the same folder.</summary>
    private FolderBrowser FolderFor(MediaItem item)
    {
        if (_folder is null || !_folder.Contains(item))
            _folder = FolderBrowser.For(item, _library.AllItems, _library.Marks.IsHidden);
        return _folder;
    }

    /// <summary>The info bar for a full-screen item, with where it is in its folder.</summary>
    private void ShowFullScreenInfo(SaverWindow window, MediaItem item)
    {
        (string title, string detail) = Describe(item, _library.Marks.IsFavorite(item.Path));
        FolderBrowser folder = FolderFor(item);
        string folderName = Path.GetFileName(folder.Folder.TrimEnd(Path.DirectorySeparatorChar));
        detail = $"← → more from “{folderName}” ({folder.PositionOf(item):N0} of {folder.Count:N0})  ·  {detail}";
        window.ShowInfo(title, detail);
    }

    /// <summary>The monitor next to <paramref name="window"/>'s in <paramref name="direction"/>, if any.</summary>
    private SaverWindow? NeighborWindow(SaverWindow window, NavDirection direction)
    {
        PixelRect from = window.MonitorBounds;
        double fx = from.Left + from.Width / 2.0, fy = from.Top + from.Height / 2.0;
        SaverWindow? best = null;
        double bestDistance = double.MaxValue;
        foreach (SaverWindow other in _windows)
        {
            if (other == window)
                continue;
            PixelRect to = other.MonitorBounds;
            double tx = to.Left + to.Width / 2.0, ty = to.Top + to.Height / 2.0;
            bool inDirection = direction switch
            {
                NavDirection.Left => to.Left + to.Width <= from.Left + 1,
                NavDirection.Right => to.Left >= from.Left + from.Width - 1,
                NavDirection.Up => to.Top + to.Height <= from.Top + 1,
                _ => to.Top >= from.Top + from.Height - 1,
            };
            double distance = (tx - fx) * (tx - fx) + (ty - fy) * (ty - fy);
            if (inDirection && distance < bestDistance)
            {
                bestDistance = distance;
                best = other;
            }
        }
        return best;
    }

    private void SelectAt(SaverWindow window, Point point)
    {
        List<TileBounds> tiles = VisibleTiles(window);
        // Later tiles are drawn on top (the newest Polaroid print), so search from the end.
        for (int i = tiles.Count - 1; i >= 0; i--)
        {
            if (tiles[i].Bounds.Contains(point))
            {
                if (!(SameItem(tiles[i].Tile.Item, _selected) && window == _selectedWindow))
                    Select(window, tiles[i]);
                return;
            }
        }
    }

    private void Select(SaverWindow window, TileBounds tile)
    {
        if (_selectedWindow is not null && _selectedWindow != window)
        {
            _selectedWindow.ShowSelection(null, false);
            _selectedWindow.ShowInfo(null, null);
        }
        _selectedWindow = window;
        _selected = tile.Tile.Item;
        _selectedBounds = tile.Bounds;
        ShowSelected();
    }

    private void ClearSelection()
    {
        _selectedWindow?.ShowSelection(null, false);
        _selectedWindow?.ShowInfo(null, null);
        _selectedWindow = null;
        _selected = null;
    }

    /// <summary>Follows the selected tile as it moves; drops the selection when it leaves the screen.</summary>
    private void UpdateSelection()
    {
        if (_selected is null || _selectedWindow is null || _viewers[_selectedWindow].IsOpen)
            return;
        TileBounds? tile = VisibleTiles(_selectedWindow).Cast<TileBounds?>().FirstOrDefault(t => SameItem(t!.Value.Tile.Item, _selected));
        if (tile is null)
        {
            ClearSelection();
            return;
        }
        if (tile.Value.Bounds != _selectedBounds)
        {
            _selectedBounds = tile.Value.Bounds;
            ShowSelected();
        }
    }

    private void ShowSelected()
    {
        if (_selected is null || _selectedWindow is null)
            return;
        bool favorite = _library.Marks.IsFavorite(_selected.Path);
        _selectedWindow.ShowSelection(_selectedBounds, favorite);
        (string title, string detail) = Describe(_selected, favorite);
        _selectedWindow.ShowInfo(title, detail);
    }

    private (string Title, string Detail) Describe(MediaItem item, bool favorite)
    {
        var title = new List<string>
        {
            item.TakenFromMetadata ? item.Taken.ToString("MMMM d, yyyy", CultureInfo.CurrentCulture) : "Date unknown",
        };
        if (_places.Find(item) is { } place)
            title.Add(place);
        if (item.Kind == MediaKind.Video)
        {
            string length = item.DurationSeconds is { } seconds ? " " + FormatDuration(seconds) : string.Empty;
            bool sound = _videos.AudioTile is { } audio && SameItem(audio.Item, item)
                || _viewers.Values.Any(v => v.HasSound && SameItem(v.Item, item));
            title.Add($"Video{length}{(sound ? " · sound on" : "")}");
        }
        if (favorite)
            title.Add("★ Favorite");

        string detail = item.Path;
        if (item.Kind == MediaKind.Video)
        {
            bool sound = _videos.AudioTile is { } audio && SameItem(audio.Item, item)
                || _viewers.Values.Any(v => v.HasSound && SameItem(v.Item, item));
            detail = (sound ? "M to mute" : "M for sound") + "  ·  " + detail;
        }
        return (string.Join("  ·  ", title), detail);
    }

    private static string FormatDuration(double seconds)
    {
        var t = TimeSpan.FromSeconds(seconds);
        return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture) : t.ToString(@"m\:ss", CultureInfo.InvariantCulture);
    }

    private static bool SameItem(MediaItem? a, MediaItem? b) =>
        a is not null && b is not null && string.Equals(a.Path, b.Path, StringComparison.OrdinalIgnoreCase);

    // ---------- Actions ----------

    /// <summary>The item an action applies to: what's full screen, else the selection.</summary>
    private (MediaItem Item, SaverWindow Window)? Target()
    {
        foreach ((SaverWindow window, FullScreenViewer viewer) in _viewers)
        {
            if (viewer.Item is { } item)
                return (item, window);
        }
        return _selected is not null && _selectedWindow is not null ? (_selected, _selectedWindow) : null;
    }

    private SaverWindow MessageWindow => _selectedWindow ?? _pointerWindow ?? _windows[0];

    private void ToggleFullScreen()
    {
        if (_viewers.Values.FirstOrDefault(v => v.IsOpen) is { } open)
        {
            open.Close();
            // After browsing a folder the item may not be on screen; then the selection goes.
            UpdateSelection();
            ShowSelected();
            UpdateHold();
            return;
        }
        if (_selected is null)
        {
            ToastOn(MessageWindow, "Select a photo first (arrow keys or mouse)");
            return;
        }
        OpenFullScreen();
    }

    private void OpenFullScreen()
    {
        if (_selected is null || _selectedWindow is null)
            return;
        BitmapSource? placeholder = VisibleTiles(_selectedWindow)
            .Where(t => SameItem(t.Tile.Item, _selected))
            .Select(t => FindImage(t.Tile.Element))
            .FirstOrDefault();
        FullScreenViewer viewer = _viewers[_selectedWindow];
        viewer.Show(_selected, placeholder);
        if (_selected.Kind == MediaKind.Video)
            SilenceAll(except: viewer); // a full-screen video starts with sound: the only one
        ShowFullScreenInfo(_selectedWindow, _selected);
        UpdateHold();
    }

    private static BitmapSource? FindImage(DependencyObject root)
    {
        if (root is Image { Source: BitmapSource source })
            return source;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            if (FindImage(VisualTreeHelper.GetChild(root, i)) is { } found)
                return found;
        }
        return null;
    }

    private void ToggleSound()
    {
        if (Target() is not { } target)
        {
            ToastOn(MessageWindow, "Select a video first");
            return;
        }
        if (target.Item.Kind != MediaKind.Video)
        {
            ToastOn(target.Window, "M turns on sound for a selected video");
            return;
        }

        FullScreenViewer viewer = _viewers[target.Window];
        bool on;
        if (viewer.IsOpen && SameItem(viewer.Item, target.Item))
        {
            if (!viewer.HasSound)
                SilenceAll(except: viewer);
            on = viewer.ToggleSound();
        }
        else if (_videos.Find(target.Item) is { } tile)
        {
            if (_videos.AudioTile != tile)
                SilenceAll(except: null);
            on = _videos.ToggleAudio(tile);
        }
        else
        {
            ToastOn(target.Window, "That video isn't on screen any more");
            return;
        }

        ToastOn(target.Window, on ? "🔊 Sound on — playing to the end" : "🔇 Sound off");
        ShowSelectedOrFullScreenInfo(target.Window);
        UpdateHold();
    }

    /// <summary>Only one video ever has sound.</summary>
    private void SilenceAll(FullScreenViewer? except)
    {
        foreach (FullScreenViewer viewer in _viewers.Values)
        {
            if (viewer != except && viewer.HasSound)
                viewer.ToggleSound();
        }
        if (except is not null && _videos.AudioTile is { } tile)
            _videos.ToggleAudio(tile);
    }

    private void ToggleFavorite()
    {
        if (Target() is not { } target)
        {
            ToastOn(MessageWindow, "Select a photo first (arrow keys or mouse)");
            return;
        }
        bool favorite = !_library.Marks.IsFavorite(target.Item.Path);
        _library.Marks.SetFavorite(target.Item.Path, favorite);
        bool saved = _library.SaveMarks();
        Log.Info($"{(favorite ? "Favorited" : "Unfavorited")} '{target.Item.Path}'.");
        ToastOn(target.Window, !saved ? "Couldn't save favorites (see the log)"
            : favorite ? "★ Added to favorites" : "Removed from favorites");
        ShowSelectedOrFullScreenInfo(target.Window);
    }

    private void HideSelected()
    {
        if (Target() is not { } target)
        {
            ToastOn(MessageWindow, "Select a photo first (arrow keys or mouse)");
            return;
        }

        MediaItem item = target.Item;
        SaverWindow window = target.Window;
        _library.Marks.SetHidden(item.Path, true);
        bool saved = _library.SaveMarks();
        Log.Info($"Hid '{item.Path}'.");

        _viewers[window].Close();
        _folder = null; // the folder list skips hidden items; rebuild it next time
        Rect oldBounds = _selectedBounds;
        bool wasSelected = SameItem(item, _selected);
        foreach (SaverWindow w in _windows)
            w.Host?.RemoveItem(item);
        if (wasSelected)
            ClearSelection();

        ToastOn(window, saved ? "Hidden — it won't be shown again (undo in Settings)" : "Couldn't save (see the log)");
        UpdateHold();

        // Once it has faded out, select whatever is nearest where it was.
        if (wasSelected)
        {
            var later = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
            later.Tick += (_, _) =>
            {
                later.Stop();
                if (!IsInteractive || _selected is not null)
                    return;
                List<TileBounds> tiles = VisibleTiles(window);
                int nearest = SpatialNavigator.Nearest(tiles.Select(t => ToCell(t.Bounds)).ToList(),
                    oldBounds.X + oldBounds.Width / 2, oldBounds.Y + oldBounds.Height / 2);
                if (nearest >= 0)
                    Select(window, tiles[nearest]);
            };
            later.Start();
        }
    }

    private void ToggleOnThisDay()
    {
        MediaPicker picker = _library.Picker;
        bool on = !picker.OnThisDayOnly;
        int count = picker.OnThisDayCount;
        if (on && count == 0)
        {
            ToastAll("Nothing from around today's date in earlier years");
            return;
        }

        picker.OnThisDayOnly = on;
        Log.Info($"\"On this day\" only: {(on ? "on" : "off")}.");
        ApplyFilterChange(on
            ? $"On this day: {picker.EligibleCount:N0} photos and videos from around today's date in earlier years"
            : picker.Location is { } location ? $"{location.Label}: {picker.EligibleCount:N0} photos and videos" : "Showing everything again");
    }

    /// <summary>
    /// L: everything → near home → around each saved place → everything. Keeps N's "not" while stepping
    /// through places.
    /// </summary>
    private void CycleLocation()
    {
        if (_locationCycle.Count == 0)
        {
            ToastAll("Set your home and favorite places in Screen Saver Settings › Places");
            return;
        }

        MediaPicker picker = _library.Picker;
        bool flipped = picker.Location?.IsFlipped == true && !_aroundHere;
        LocationFilter? next = _aroundHere ? null : picker.Location;
        var empty = new List<string>();
        // Skip places with nothing to show (e.g. no photos with a location there).
        for (int i = 0; i <= _locationCycle.Count; i++)
        {
            next = LocationFilter.Next(_locationCycle, next);
            if (flipped && next is not null)
                next = next.Flip();
            picker.Location = next;
            if (next is null || picker.EligibleCount > 0)
                break;
            empty.Add(next.Label);
        }
        _aroundHere = false;
        Log.Info($"Location filter: {next?.Label ?? "everything"}.");

        string message = next is null
            ? "Showing photos from everywhere"
            : $"{next.Label}: {picker.EligibleCount:N0} photos and videos";
        if (empty.Count > 0)
            message += $"  (nothing for {string.Join(", ", empty)})";
        ApplyFilterChange(message);
    }

    /// <summary>N: flip the current place — near home ↔ away from home, around X ↔ not around X.</summary>
    private void FlipLocation()
    {
        MediaPicker picker = _library.Picker;
        LocationFilter? current = picker.Location;
        LocationFilter? flipped = current?.Flip()
            ?? (_locationCycle.Count > 0 && _locationCycle[0].Label == "Near home" ? _locationCycle[0].Flip() : null);
        if (flipped is null)
        {
            ToastAll("Pick a place with L (or a photo's spot with G) first — then N shows everything but that");
            return;
        }

        picker.Location = flipped;
        if (picker.EligibleCount == 0)
        {
            picker.Location = current;
            ToastAll($"Nothing to show for \"{flipped.Label}\"");
            return;
        }
        Log.Info($"Location filter: {flipped.Label}.");
        ApplyFilterChange($"{flipped.Label}: {picker.EligibleCount:N0} photos and videos  (N again to flip back)");
    }

    /// <summary>
    /// G: only the cluster of items taken around where and when the selected one was (within 15 miles,
    /// no gap over 1 hour); again (or with nothing selected) to go back.
    /// </summary>
    private void ToggleAroundHere()
    {
        MediaPicker picker = _library.Picker;
        MediaItem? item = _viewers.Values.Select(v => v.Item).FirstOrDefault(i => i is not null) ?? _selected;
        if (_aroundHere && (item is null || picker.Location?.Unflipped.Matches(item) == true))
        {
            picker.Location = null;
            _aroundHere = false;
            ApplyFilterChange("Showing photos from everywhere");
            return;
        }

        if (item is null)
        {
            ToastOn(MessageWindow, "Select a photo first, then G shows photos from around where it was taken");
            return;
        }
        if (item.Latitude is not { } lat || item.Longitude is not { } lon)
        {
            ToastOn(MessageWindow, "This one has no location saved in it");
            return;
        }

        string name = _places.Find(item) ?? GeoText.FormatCoordinates(lat, lon);
        LocationFilter? cluster = LocationFilter.Cluster(item, _library.AllItems, name);
        if (cluster is null)
            return;
        picker.Location = cluster;
        if (picker.EligibleCount == 0)
        {
            // Only the selected item itself, and it's hidden or filtered out: nothing else nearby then.
            picker.Location = null;
            _aroundHere = false;
            ApplyFilterChange("No other photos from that place and time — showing everything");
            return;
        }
        _aroundHere = true;
        Log.Info($"Cluster filter: {cluster.Label} ({cluster.Members?.Count ?? 0} items).");
        ApplyFilterChange($"{cluster.Label}: {picker.EligibleCount:N0} photos and videos  (G again for everything)");
    }

    /// <summary>
    /// If the screensaver started with a location filter that has nothing in it, show everything
    /// instead of an empty screen. Call once the library has loaded.
    /// </summary>
    public void DropEmptyLocationFilter()
    {
        MediaPicker picker = _library.Picker;
        if (picker.Location is not { } location || picker.EligibleCount > 0)
            return;
        Log.Info($"Nothing to show for \"{location.Label}\"; showing everything.");
        picker.Location = null;
        ApplyFilterChange($"Nothing to show for \"{location.Label}\" — showing everything");
    }

    /// <summary>D: Wall → Mosaic → Photo stacks → Time &amp; Place Moments on every screen (or just the one under the mouse).</summary>
    private void NextStyle()
    {
        foreach (FullScreenViewer viewer in _viewers.Values)
            viewer.Close();
        ClearSelection();
        (IReadOnlyList<SaverWindow> changed, DisplayStyle style) = _nextStyle(_pointerWindow ?? _selectedWindow);
        string name = style switch
        {
            DisplayStyle.Wall => "Collage wall",
            DisplayStyle.Mosaic => "Mosaic",
            DisplayStyle.Polaroid => "Photo stacks",
            DisplayStyle.Moments => "Time & Place Moments",
            _ => style.ToString(),
        };
        foreach (SaverWindow window in changed)
            window.ShowToast(name);
        RefreshStatus();
        UpdateHold();
    }

    /// <summary>A filter changed: start each screen afresh so it shows at once.</summary>
    private void ApplyFilterChange(string toast)
    {
        foreach (FullScreenViewer viewer in _viewers.Values)
            viewer.Close();
        ClearSelection();
        foreach (SaverWindow window in _windows)
            window.Host?.Reload();
        UpdateBadges();
        ToastAll(toast);
        RefreshStatus();
        UpdateHold();
    }

    private void UpdateBadges()
    {
        string? badge = FilterDescription();
        foreach (SaverWindow window in _windows)
            window.SetFilterBadge(badge);
    }

    /// <summary>"On this day · Near home", or null when showing everything.</summary>
    private string? FilterDescription()
    {
        MediaPicker picker = _library.Picker;
        var parts = new List<string>();
        if (picker.OnThisDayOnly)
            parts.Add("On this day");
        if (picker.Location is { } location)
            parts.Add(location.Label);
        return parts.Count == 0 ? null : string.Join("  ·  ", parts);
    }

    private void CycleKeepAwake()
    {
        _keepAwake.Next(DateTime.Now);
        ApplyKeepAwake();
        string message = _keepAwake.Until is { } until
            ? $"Screen stays on for {Describe(_keepAwake.Duration)} (until {until.ToString("t", CultureInfo.CurrentCulture)}) — Q to change"
            : "Keep screen on: off — Windows' usual timers apply";
        Log.Info(message);
        ToastAll(message);
        RefreshStatus();
    }

    private static string Describe(TimeSpan duration) =>
        duration.TotalHours >= 1
            ? $"{duration.TotalHours:0.#} hour{(duration.TotalHours == 1 ? "" : "s")}"
            : $"{duration.TotalMinutes:0} minutes";

    /// <summary>About every 2 s (the tick is 150 ms).</summary>
    private const int RestCheckTicks = 13;

    private TimeSpan? _restTimeout;
    private TimeSpan? _displayOffTimeout;
    private DateTime _restTimeoutRead = DateTime.MinValue;
    private bool _displayOffRequested;

    /// <summary>The power plan's display-off time is up and nothing needs the display: turn the monitors off.</summary>
    public event EventHandler? DisplayOffDue;

    /// <summary>
    /// Freezes the videos, full-screen ones too, once the user has been idle for the power plan's display-off (or sleep) time,
    /// so the video player stops keeping the monitor on, then asks for the monitors to be turned off. Any
    /// input brings the videos back (see <see cref="DisplayRest"/>).
    /// </summary>
    private void UpdateDisplayRest()
    {
        if (DateTime.UtcNow - _restTimeoutRead > TimeSpan.FromMinutes(1))
        {
            // Re-read now and then: the plan, or plugged in vs. battery, can change while running.
            (TimeSpan? displayOff, TimeSpan? sleep) = NativeMethods.PowerTimeouts();
            if (int.TryParse(Environment.GetEnvironmentVariable("FAMILYSCREENSAVER_DISPLAY_TIMEOUT_SECONDS"), out int testSeconds))
                displayOff = TimeSpan.FromSeconds(testSeconds); // for testing without changing the power plan
            _displayOffTimeout = displayOff;
            _restTimeout = DisplayRest.Timeout(displayOff, sleep);
            _restTimeoutRead = DateTime.UtcNow;
        }

        TimeSpan idle = NativeMethods.IdleTime();
        bool keepAwake = _keepAwake.IsActive(DateTime.Now);
        bool rest = DisplayRest.ShouldRest(idle, _restTimeout, keepAwake);
        if (rest != _videos.IsResting)
        {
            _videos.Rest(rest);
            foreach (FullScreenViewer viewer in _viewers.Values)
                viewer.Rest(rest);
            _displayOffRequested = false;
            Log.Info(rest
                ? $"Idle past the power plan's {_restTimeout:g} display timeout: videos frozen so the monitor can turn off."
                : "Videos playing again.");
            return; // the video player needs a moment to let go of the display; look again at the next check
        }

        // Once per idle stretch. If Windows doesn't do it, its own countdown still will.
        if (rest && !_displayOffRequested
            && DisplayRest.ShouldTurnDisplayOff(idle, _displayOffTimeout, keepAwake, NativeMethods.IsDisplayRequested()))
        {
            _displayOffRequested = true;
            DisplayOffDue?.Invoke(this, EventArgs.Empty);
        }
    }

    private void ApplyKeepAwake()
    {
        uint flags = _keepAwake.IsActive(DateTime.Now)
            ? NativeMethods.ES_CONTINUOUS | NativeMethods.ES_DISPLAY_REQUIRED | NativeMethods.ES_SYSTEM_REQUIRED
            : NativeMethods.ES_CONTINUOUS;
        NativeMethods.SetThreadExecutionState(flags);
    }

    /// <summary>? / F1: open the guide on the screen in use; while it's open, keys scroll or close it.</summary>
    private void ToggleHelp()
    {
        if (_guideWindow is not null)
        {
            CloseGuide();
            return;
        }
        _guideWindow = _pointerWindow ?? _selectedWindow ?? _windows[0];
        _guideWindow.SetGuideOpen(true);
        _input.KeyInterceptor = GuideKey;
        _input.WheelInterceptor = delta =>
        {
            _guideWindow?.ScrollGuideLines(-Math.Sign(delta) * 3);
            return true;
        };
        UpdateHold();
    }

    private void CloseGuide()
    {
        _guideWindow?.SetGuideOpen(false);
        _guideWindow = null;
        _input.KeyInterceptor = null;
        _input.WheelInterceptor = null;
        UpdateHold();
    }

    /// <summary>Keys while the guide is open. C still goes to Settings; everything else is swallowed.</summary>
    private bool GuideKey(System.Windows.Input.Key key)
    {
        if (_guideWindow is not { } window)
            return false;
        switch (key)
        {
            case System.Windows.Input.Key.Escape:
            case System.Windows.Input.Key.OemQuestion:
            case System.Windows.Input.Key.F1:
            case System.Windows.Input.Key.Space:
            case System.Windows.Input.Key.Back:
                CloseGuide();
                return true;
            case System.Windows.Input.Key.Down: window.ScrollGuideLines(1); return true;
            case System.Windows.Input.Key.Up: window.ScrollGuideLines(-1); return true;
            case System.Windows.Input.Key.PageDown: window.ScrollGuidePages(1); return true;
            case System.Windows.Input.Key.PageUp: window.ScrollGuidePages(-1); return true;
            case System.Windows.Input.Key.End: window.ScrollGuideToEnd(true); return true;
            case System.Windows.Input.Key.Home: window.ScrollGuideToEnd(false); return true;
            case System.Windows.Input.Key.C: return false;
            default: return true;
        }
    }

    /// <summary>K: the family calendar on every screen, or back to the photos.</summary>
    private void ToggleCalendar()
    {
        if (!_calendar.IsShowing)
        {
            if (_calendar.NothingToShow is { } why)
            {
                ToastOn(MessageWindow, why);
                return;
            }
            // It covers the photos, so whatever was open or playing sound there stops.
            foreach (FullScreenViewer viewer in _viewers.Values)
                viewer.Close();
            if (_videos.AudioTile is { } tile)
                _videos.ToggleAudio(tile);
            ClearSelection();
        }
        _calendar.Toggle();
        UpdateHold();
    }

    private static readonly TimeSpan VideoJump = TimeSpan.FromSeconds(10);

    private FullScreenViewer? OpenVideoViewer => _viewers.Values.FirstOrDefault(v => v.IsOpen && v.HasVideo);

    /// <summary>[ ] with a video full screen: back or ahead in the video. False if no video is full screen.</summary>
    private bool SeekFullScreenVideo(TimeSpan delta)
    {
        if (OpenVideoViewer is not { } viewer)
            return false;
        viewer.SeekBy(delta);
        UpdateHold();
        return true;
    }

    /// <summary>P: play or pause the full-screen video.</summary>
    private void PlayPause()
    {
        if (OpenVideoViewer is { } viewer)
        {
            viewer.TogglePlay();
            UpdateHold();
        }
        else
        {
            ToastOn(MessageWindow, "P plays and pauses a video shown full screen (F)");
        }
    }

    private void Scrub(double screens, SaverWindow? only)
    {
        bool any = false;
        foreach (SaverWindow window in _windows)
        {
            if (only is null || window == only)
                any |= window.Host?.Scrub(screens) == true;
        }
        if (!any)
            ToastOn(only ?? MessageWindow, "Rewind and fast-forward work in the Wall and Time & Place Moments styles");
    }

    // ---------- Status ----------

    private void ShowSelectedOrFullScreenInfo(SaverWindow window)
    {
        if (_viewers[window].Item is { } item)
            ShowFullScreenInfo(window, item);
        else
        {
            ShowSelected();
        }
    }

    private void RefreshStatus()
    {
        MediaPicker picker = _library.Picker;
        string status = $"{picker.EligibleCount:N0} photos and videos{(FilterDescription() is { } filter ? $" ({filter})" : "")}";
        int problems = _library.ScanUnreadableCount + _loader.FailedCount + _videos.FailedCount;
        if (problems > 0)
            status += $"  ·  {problems:N0} file{(problems == 1 ? "" : "s")} couldn't be shown this session (see the log in Settings)";

        IReadOnlyList<string> missing = _library.MissingFolders;
        string? warnings = missing.Count == 0
            ? null
            : string.Join(Environment.NewLine, missing.Select(f => $"⚠ Folder not available (unplugged or offline?): {f}"));

        string onThisDay = picker.OnThisDayOnly ? "  — on" : $"  ({picker.OnThisDayCount:N0} items)";
        string keepAwake = _keepAwake.Until is { } until
            ? $"  — until {until.ToString("t", CultureInfo.CurrentCulture)}"
            : "  — off";

        LocationFilter? current = picker.Location;
        string location = current is not null && !_aroundHere ? $"  — {current.Unflipped.Label}"
            : _locationCycle.Count == 0 ? "  (set places in Settings)" : string.Empty;
        string flip = current?.IsFlipped == true ? $"  — on ({current.Label})" : string.Empty;
        string cluster = _aroundHere && current is not null ? $"  — {current.Unflipped.Label}" : string.Empty;

        foreach (SaverWindow window in _windows)
            window.SetHelpStatus(status, warnings, onThisDay, location, flip, cluster, keepAwake);
    }

    /// <summary>
    /// Don't time out of interactive mode while something is full screen, a video has sound, or the guide or
    /// a calendar event is open. Windows' own display-off time still applies (see <see cref="UpdateDisplayRest"/>).
    /// </summary>
    private void UpdateHold() =>
        _input.HoldInteractive = _guideWindow is not null || _calendar.IsEventOpen || _videos.AudioTile is not null || _viewers.Values.Any(v => v.IsOpen);

    private static void ToastOn(SaverWindow window, string text) => window.ShowToast(text);

    private void ToastAll(string text)
    {
        foreach (SaverWindow window in _windows)
            window.ShowToast(text);
    }

    public void Dispose()
    {
        _timer.Stop();
        foreach (FullScreenViewer viewer in _viewers.Values)
            viewer.Close();
        NativeMethods.SetThreadExecutionState(NativeMethods.ES_CONTINUOUS);
    }
}
