using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FamilyScreensaver.Calendars;
using FamilyScreensaver.Core.Diagnostics;
using FamilyScreensaver.Core.Geo;
using FamilyScreensaver.Core.Input;
using FamilyScreensaver.Core.Media;
using FamilyScreensaver.Core.Settings;
using FamilyScreensaver.Input;
using FamilyScreensaver.Interop;
using FamilyScreensaver.Media;
using FamilyScreensaver.Windows;

namespace FamilyScreensaver.Interactive;

/// <summary>
/// Interactive mode orchestrator: wires keyboard/mouse commands to tile selection, full-screen viewing,
/// audio focus, filters, power/display rest, the guide overlay, and the family calendar. UI thread only.
/// </summary>
internal sealed class InteractiveController : IDisposable
{
    private static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan VideoJump = TimeSpan.FromSeconds(10);
    private const int RestCheckTicks = 13;       // about every 2 s (the tick is 150 ms)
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
    private readonly FilterController _filters;
    private readonly DisplayPowerController _power;
    private readonly TileSelector _selector;
    private readonly Dictionary<SaverWindow, FullScreenViewer> _viewers = new();
    private readonly DispatcherTimer _timer;
    private readonly Func<SaverWindow?, (IReadOnlyList<SaverWindow> Changed, DisplayStyle Style)> _nextStyle;

    private SaverWindow? _pointerWindow;
    private Point _lastPointer = new(double.NaN, double.NaN);
    private SaverWindow? _guideWindow;
    private FolderBrowser? _folder;
    private DispatcherTimer? _reselectTimer;
    private int _ticks;

    public InteractiveController(IReadOnlyList<SaverWindow> windows, InputController input, MediaLibrary library,
        ImageLoader loader, VideoTileController videos, PlaceNames places, CalendarController calendar, AppSettings settings,
        Func<SaverWindow?, (IReadOnlyList<SaverWindow> Changed, DisplayStyle Style)> nextStyle)
    {
        _windows = windows;
        _input = input;
        _library = library;
        _loader = loader;
        _videos = videos;
        _places = places;
        _calendar = calendar;
        _nextStyle = nextStyle;

        _filters = new FilterController(library, places, settings);
        _selector = new TileSelector(windows, ShowSelected);
        _power = new DisplayPowerController(videos, rest =>
        {
            foreach (FullScreenViewer viewer in _viewers.Values)
                viewer.Rest(rest);
        });
        _power.DisplayOffDue += (_, _) => DisplayOffDue?.Invoke(this, EventArgs.Empty);

        _calendar.OpenChanged += (_, _) => UpdateHold();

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

    /// <summary>The power plan's display-off time is up and nothing needs the display: turn the monitors off.</summary>
    public event EventHandler? DisplayOffDue;

    private bool IsInteractive => _input.Mode == SaverMode.Interactive;

    private SaverWindow MessageWindow => _selector.SelectedWindow ?? _pointerWindow ?? _windows[0];

    private FullScreenViewer? OpenVideoViewer => _viewers.Values.FirstOrDefault(v => v.IsOpen && v.HasVideo);

    /// <summary>
    /// If the screensaver started with a location filter that has nothing in it, show everything
    /// instead of an empty screen. Call once the library has loaded.
    /// </summary>
    public void DropEmptyLocationFilter()
    {
        if (_filters.DropEmptyStartFilter() is { } message)
            ApplyFilterChange(message);
    }

    private void OnModeChanged()
    {
        if (IsInteractive)
        {
            _power.UpdateDisplayRest(); // input: videos play again at once
            RefreshStatus();
            return;
        }

        // Back to the slideshow: close the guide and full-screen views, and drop the selection.
        CloseGuide();
        foreach (FullScreenViewer viewer in _viewers.Values)
            viewer.Close();
        _selector.Clear();
        UpdateHold();
    }

    private void OnTick()
    {
        _ticks++;
        if (_power.ExpireIfDue(DateTime.Now) is { } message)
        {
            if (IsInteractive)
                ToastAll(message);
            RefreshStatus();
        }
        // When resting, look at every tick whether someone is back, so the videos carry on at once.
        if (_ticks % RestCheckTicks == 0 || (_power.IsResting && NativeMethods.IdleTime() < TimeSpan.FromSeconds(1)))
            _power.UpdateDisplayRest();

        if (!IsInteractive)
            return;

        // Tiles can move (rewind, a new print dropping) or go away (scrolled off, replaced).
        _selector.Update(skipIfOpen: _selector.SelectedWindow is { } w && _viewers[w].IsOpen);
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
                case SaverCommand.ToggleOnThisDay:
                    ApplyFilterResult(_filters.ToggleOnThisDay());
                    break;
                case SaverCommand.KeepAwake:
                    ToastAll(_power.CycleKeepAwake());
                    RefreshStatus();
                    break;
                case SaverCommand.CycleLocation:
                    ApplyFilterResult(_filters.CycleLocation());
                    break;
                case SaverCommand.AroundHere:
                    MediaItem? item = _viewers.Values.Select(v => v.Item).FirstOrDefault(i => i is not null) ?? _selector.Selected;
                    (bool changed, string? message, bool targetOnly) = _filters.ToggleAroundHere(item);
                    if (changed && message is not null)
                        ApplyFilterChange(message);
                    else if (message is not null)
                        ToastOn(targetOnly ? MessageWindow : _windows[0], message);
                    break;
                case SaverCommand.FlipLocation:
                    ApplyFilterResult(_filters.FlipLocation());
                    break;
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
                    _selector.SelectAt(e.Window, e.Position);
                break;
            case PointerAction.Click:
                if (!fullScreen)
                    _selector.SelectAt(e.Window, e.Position);
                break;
            case PointerAction.DoubleClick:
                if (!fullScreen)
                    _selector.SelectAt(e.Window, e.Position);
                ToggleFullScreen();
                break;
            case PointerAction.Wheel:
                if (!fullScreen)
                    Scrub(-Math.Sign(e.WheelDelta) * WheelScrubStep * Math.Max(1, Math.Abs(e.WheelDelta) / 120), e.Window);
                break;
        }
    }

    // ---------- Selection & full-screen browsing ----------

    private void Navigate(NavDirection direction)
    {
        // In full screen, ← → step through the photos in the item's own folder, in date order.
        if (direction is NavDirection.Left or NavDirection.Right &&
            _viewers.FirstOrDefault(v => v.Value.IsOpen) is { Key: { } fullWindow, Value: { } fullViewer })
        {
            BrowseFolder(fullWindow, fullViewer, direction == NavDirection.Left ? -1 : 1);
            return;
        }

        if (!_selector.Navigate(direction, _pointerWindow ?? _windows[0]))
            return;

        // In full screen, ↑ ↓ step through the photos on screen.
        if (_viewers.Values.FirstOrDefault(v => v.IsOpen) is { } viewer)
        {
            if (viewer != _viewers[_selector.SelectedWindow!])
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
        _selector.SetSelectionWithoutBounds(window, next);
        viewer.Show(next, placeholder: null);
        if (next.Kind == MediaKind.Video)
            SilenceAll(except: viewer); // a full-screen video starts with sound: the only one
        ShowFullScreenInfo(window, next);
        UpdateHold();
    }

    private FolderBrowser FolderFor(MediaItem item)
    {
        if (_folder is null || !_folder.Contains(item))
            _folder = FolderBrowser.For(item, _library.AllItems, _library.Marks.IsHidden);
        return _folder;
    }

    private void ShowSelected(SaverWindow window, MediaItem item, Rect bounds)
    {
        bool favorite = _library.Marks.IsFavorite(item.Path);
        window.ShowSelection(bounds, favorite);
        (string title, string detail) = Describe(item, favorite);
        window.ShowInfo(title, detail);
    }

    private void ShowFullScreenInfo(SaverWindow window, MediaItem item)
    {
        (string title, string detail) = Describe(item, _library.Marks.IsFavorite(item.Path));
        FolderBrowser folder = FolderFor(item);
        string folderName = Path.GetFileName(folder.Folder.TrimEnd(Path.DirectorySeparatorChar));
        detail = $"← → more from “{folderName}” ({folder.PositionOf(item):N0} of {folder.Count:N0})  ·  {detail}";
        window.ShowInfo(title, detail);
    }

    private (string Title, string Detail) Describe(MediaItem item, bool favorite)
    {
        var title = new List<string>
        {
            item.TakenFromMetadata ? item.Taken.ToString("MMMM d, yyyy", CultureInfo.CurrentCulture) : "Date unknown",
        };
        if (_places.Find(item) is { } place)
            title.Add(place);

        bool sound = item.Kind == MediaKind.Video &&
                     ((_videos.AudioTile is { } audio && MediaItem.SamePath(audio.Item, item))
                      || _viewers.Values.Any(v => v.HasSound && MediaItem.SamePath(v.Item, item)));
        if (item.Kind == MediaKind.Video)
        {
            string length = item.DurationSeconds is { } seconds ? " " + FormatDuration(seconds) : string.Empty;
            title.Add($"Video{length}{(sound ? " · sound on" : "")}");
        }
        if (favorite)
            title.Add("★ Favorite");

        string detail = item.Kind == MediaKind.Video
            ? (sound ? "M to mute" : "M for sound") + "  ·  " + item.Path
            : item.Path;
        return (string.Join("  ·  ", title), detail);
    }

    private static string FormatDuration(double seconds)
    {
        var t = TimeSpan.FromSeconds(seconds);
        return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture) : t.ToString(@"m\:ss", CultureInfo.InvariantCulture);
    }

    // ---------- Actions ----------

    /// <summary>The item an action applies to: what's full screen, else the selection.</summary>
    private (MediaItem Item, SaverWindow Window)? Target()
    {
        foreach ((SaverWindow window, FullScreenViewer viewer) in _viewers)
        {
            if (viewer.Item is { } item)
                return (item, window);
        }
        return _selector.Selected is not null && _selector.SelectedWindow is not null
            ? (_selector.Selected, _selector.SelectedWindow)
            : null;
    }

    private void ToggleFullScreen()
    {
        if (_viewers.Values.FirstOrDefault(v => v.IsOpen) is { } open)
        {
            open.Close();
            // After browsing a folder the item may not be on screen; then the selection goes.
            _selector.Update(skipIfOpen: false);
            if (_selector.Selected is not null && _selector.SelectedWindow is not null)
                ShowSelected(_selector.SelectedWindow, _selector.Selected, _selector.SelectedBounds);
            UpdateHold();
            return;
        }
        if (_selector.Selected is null)
        {
            ToastOn(MessageWindow, "Select a photo first (arrow keys or mouse)");
            return;
        }
        OpenFullScreen();
    }

    private void OpenFullScreen()
    {
        if (_selector.Selected is not { } item || _selector.SelectedWindow is not { } window)
            return;
        BitmapSource? placeholder = TileSelector.FindSelectedImage(window, item);
        FullScreenViewer viewer = _viewers[window];
        viewer.Show(item, placeholder);
        if (item.Kind == MediaKind.Video)
            SilenceAll(except: viewer); // a full-screen video starts with sound: the only one
        ShowFullScreenInfo(window, item);
        UpdateHold();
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
        if (viewer.IsOpen && MediaItem.SamePath(viewer.Item, target.Item))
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
        if (_videos.AudioTile is { } tile)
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
        Rect oldBounds = _selector.SelectedBounds;
        bool wasSelected = MediaItem.SamePath(item, _selector.Selected);
        foreach (SaverWindow w in _windows)
            w.Host?.RemoveItem(item);
        if (wasSelected)
            _selector.Clear();

        ToastOn(window, saved ? "Hidden — it won't be shown again (undo in Settings)" : "Couldn't save (see the log)");
        UpdateHold();

        // Once it has faded out, select whatever is nearest where it was.
        if (wasSelected)
        {
            _reselectTimer?.Stop();
            var later = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
            _reselectTimer = later;
            later.Tick += (_, _) =>
            {
                later.Stop();
                if (_reselectTimer == later)
                    _reselectTimer = null;
                if (!IsInteractive || _selector.Selected is not null)
                    return;
                _selector.SelectNearest(window, oldBounds.X + oldBounds.Width / 2, oldBounds.Y + oldBounds.Height / 2);
            };
            later.Start();
        }
    }

    private void ApplyFilterResult((bool Changed, string Message) result)
    {
        if (result.Changed)
            ApplyFilterChange(result.Message);
        else
            ToastAll(result.Message);
    }

    /// <summary>D: Wall → Mosaic → Photo stacks → Time &amp; Place Moments → the two Splitting Cascades on every screen (or just the one under the mouse).</summary>
    private void NextStyle()
    {
        foreach (FullScreenViewer viewer in _viewers.Values)
            viewer.Close();
        _selector.Clear();
        (IReadOnlyList<SaverWindow> changed, DisplayStyle style) = _nextStyle(_pointerWindow ?? _selector.SelectedWindow);
        string name = style switch
        {
            DisplayStyle.Wall => "Collage wall",
            DisplayStyle.Mosaic => "Mosaic",
            DisplayStyle.Polaroid => "Photo stacks",
            DisplayStyle.Moments => "Time & Place Moments",
            DisplayStyle.CascadeRandom => "Splitting Cascade Random",
            DisplayStyle.CascadeMoments => "Splitting Cascade Time & Place Moments",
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
        _selector.Clear();
        foreach (SaverWindow window in _windows)
            window.Host?.Reload();
        UpdateBadges();
        ToastAll(toast);
        RefreshStatus();
        UpdateHold();
    }

    private void UpdateBadges()
    {
        string? badge = _filters.Description();
        foreach (SaverWindow window in _windows)
            window.SetFilterBadge(badge);
    }

    // ---------- Guide & calendar ----------

    /// <summary>? / F1: open the guide on the screen in use; while it's open, keys scroll or close it.</summary>
    private void ToggleHelp()
    {
        if (_guideWindow is not null)
        {
            CloseGuide();
            return;
        }
        _guideWindow = _pointerWindow ?? _selector.SelectedWindow ?? _windows[0];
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
            _selector.Clear();
        }
        _calendar.Toggle();
        UpdateHold();
    }

    private bool SeekFullScreenVideo(TimeSpan delta)
    {
        if (OpenVideoViewer is not { } viewer)
            return false;
        viewer.SeekBy(delta);
        UpdateHold();
        return true;
    }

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
        else if (_selector.Selected is not null && _selector.SelectedWindow is not null)
            ShowSelected(_selector.SelectedWindow, _selector.Selected, _selector.SelectedBounds);
    }

    private void RefreshStatus()
    {
        MediaPicker picker = _library.Picker;
        string status = $"{picker.EligibleCount:N0} photos and videos{(_filters.Description() is { } filter ? $" ({filter})" : "")}";
        int problems = _library.ScanUnreadableCount + _loader.FailedCount + _videos.FailedCount;
        if (problems > 0)
            status += $"  ·  {problems:N0} file{(problems == 1 ? "" : "s")} couldn't be shown this session (see the log in Settings)";

        IReadOnlyList<string> missing = _library.MissingFolders;
        string? warnings = missing.Count == 0
            ? null
            : string.Join(Environment.NewLine, missing.Select(f => $"⚠ Folder not available (unplugged or offline?): {f}"));

        (string onThisDay, string location, string flip, string cluster) = _filters.StatusTexts();
        string keepAwake = _power.StatusText;

        foreach (SaverWindow window in _windows)
            window.SetHelpStatus(status, warnings, onThisDay, location, flip, cluster, keepAwake);
    }

    /// <summary>
    /// Don't time out of interactive mode while something is full screen, a video has sound, or the guide or
    /// a calendar event is open. Windows' own display-off time still applies.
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
        _reselectTimer?.Stop();
        _reselectTimer = null;
        foreach (FullScreenViewer viewer in _viewers.Values)
            viewer.Close();
        _power.Dispose();
    }
}
