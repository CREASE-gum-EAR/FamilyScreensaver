using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using FamilyScreensaver.Core;
using FamilyScreensaver.Core.Calendars;
using FamilyScreensaver.Core.Diagnostics;
using FamilyScreensaver.Core.Input;
using FamilyScreensaver.Core.Settings;
using FamilyScreensaver.Input;
using FamilyScreensaver.Layouts;
using FamilyScreensaver.Windows;

namespace FamilyScreensaver.Calendars;

/// <summary>
/// The family calendar over the photos: keeps the calendars up to date in the background, brings the
/// calendar up on every screen on a timer (or with K), and handles keys and clicks while it shows.
/// UI thread only.
/// </summary>
internal sealed class CalendarController : IDisposable
{
    private static readonly TimeSpan RefreshEvery = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan RetryEvery = TimeSpan.FromMinutes(2);

    private readonly IReadOnlyList<SaverWindow> _windows;
    private readonly InputController _input;
    private readonly CalendarSettings _settings;
    private readonly CalendarFeeds _feeds;
    private readonly CalendarSchedule _schedule;
    private readonly Dictionary<SaverWindow, CalendarView> _views = new();
    private readonly DispatcherTimer _timer;
    private readonly CancellationTokenSource _stop = new();
    private bool _disposed;

    private int _pageOffset;
    private int _agendaOffset;
    private bool _agendaActive;
    private CalendarItem? _open;
    private SaverWindow? _openWindow;
    private SaverWindow? _pointerWindow;
    private Point _lastPointer;
    private int _drawnMinute;

    public CalendarController(IReadOnlyList<SaverWindow> windows, InputController input, AppSettings settings)
    {
        _windows = windows;
        _input = input;
        _settings = settings.Calendar;
        _feeds = new CalendarFeeds(_settings.Sources, AppPaths.CalendarFolder);
        _schedule = new CalendarSchedule(TimeSpan.FromMinutes(_settings.EveryMinutes), TimeSpan.FromSeconds(_settings.ShowSeconds), DateTime.UtcNow);

        FontFamily font = Captions.FontFor(settings.CaptionFont) ?? Captions.DefaultFont;
        foreach (SaverWindow window in windows)
        {
            var view = new CalendarView(_settings, font);
            window.CalendarArea.Children.Add(view);
            _views[window] = view;
        }

        _feeds.Changed += (_, _) =>
        {
            if (!_disposed)
                _timer!.Dispatcher.BeginInvoke(Draw);
        };
        _input.ModeChanged += (_, _) =>
        {
            if (_input.Mode != SaverMode.Interactive)
                SetOpen(null, null);
            Draw();
        };
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => OnTick();
        _timer.Start();
        _ = Task.Run(KeepUpToDateAsync);
    }

    /// <summary>The calendar came up or went away.</summary>
    public event EventHandler? ShowingChanged;

    /// <summary>An event's details were opened or closed.</summary>
    public event EventHandler? OpenChanged;

    public bool IsShowing => _schedule.IsShowing;

    /// <summary>An event's details are open: interactive mode shouldn't time out.</summary>
    public bool IsEventOpen => _open is not null;

    /// <summary>Why K has nothing to show, or null if it does.</summary>
    public string? NothingToShow =>
        _settings.Sources.Count == 0 ? "Add your family's calendars in Screen Saver Settings › Calendar"
        : !_settings.ShowCalendar && !_settings.ShowAgenda ? "Turn on the calendar or agenda in Screen Saver Settings › Calendar"
        : null;

    private async Task KeepUpToDateAsync()
    {
        try
        {
            // Also with no calendars: this deletes the saved copies of ones that were removed.
            _feeds.LoadSaved();
            while (_settings.Sources.Count > 0)
            {
                await _feeds.RefreshAsync(_stop.Token);
                await Task.Delay(_feeds.Snapshot.Calendars.Any(c => c.Problem is not null) ? RetryEvery : RefreshEvery, _stop.Token);
            }
        }
        catch (OperationCanceledException)
        {
            // The screensaver is closing.
        }
        catch (Exception ex)
        {
            Log.Warn($"Updating the calendars stopped: {ex.GetType().Name}."); // the message could contain a link
        }
    }

    private void OnTick()
    {
        bool ready = NothingToShow is null && _feeds.Snapshot.Calendars.Any(c => c.Updated is not null);
        if (_schedule.Tick(DateTime.UtcNow, _input.Mode == SaverMode.Interactive, ready))
            OnShowingChanged();
        else if (IsShowing && DateTime.Now.Minute != _drawnMinute)
            Draw(); // what's over, and at midnight which day is today
    }

    /// <summary>K: the calendar, or back to the photos.</summary>
    public void Toggle()
    {
        if (IsShowing)
            _schedule.Hide(DateTime.UtcNow);
        else
            _schedule.Show(DateTime.UtcNow);
        OnShowingChanged();
    }

    private void OnShowingChanged()
    {
        SetOpen(null, null);
        if (IsShowing)
        {
            _pageOffset = _agendaOffset = 0;
            _agendaActive = !_settings.ShowCalendar;
            Draw();
        }
        foreach (SaverWindow window in _windows)
            window.SetCalendarVisible(IsShowing);
        ShowingChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Draw()
    {
        if (!IsShowing || _stop.IsCancellationRequested)
            return;
        DateTime now = DateTime.Now;
        _drawnMinute = now.Minute;
        var state = new CalendarViewState(_feeds.Snapshot, now, _pageOffset, _agendaOffset, _agendaActive,
            _input.Mode == SaverMode.Interactive, null);
        foreach ((SaverWindow window, CalendarView view) in _views)
            view.Render(window == _openWindow ? state with { Open = _open } : state, new Size(window.ActualWidth, window.ActualHeight));
    }

    // ---------- Keys and mouse ----------

    /// <summary>Handles a key while the calendar shows. False: it's one that works everywhere (Q, ?, C, K).</summary>
    public bool OnCommand(SaverCommand command)
    {
        if (!IsShowing)
            return false;
        switch (command)
        {
            case SaverCommand.KeepAwake or SaverCommand.ToggleHelp or SaverCommand.OpenSettings or SaverCommand.ToggleCalendar:
                return false;
            case SaverCommand.SelectUp or SaverCommand.Rewind:
                Move(-1);
                break;
            case SaverCommand.SelectDown or SaverCommand.Forward:
                Move(1);
                break;
            case SaverCommand.SelectLeft or SaverCommand.SelectRight:
                bool left = command == SaverCommand.SelectLeft;
                if (IsEventOpen)
                    Move(left ? -1 : 1);
                else if (_settings.ShowCalendar && _settings.ShowAgenda)
                    Activate(agenda: left == (_settings.AgendaSide == AgendaSide.Left));
                break;
            case SaverCommand.ToggleFullScreen:
                if (!CloseEvent() && FirstInView() is { } item)
                    SetOpen(item, _pointerWindow ?? _windows[0]);
                Draw();
                break;
        }
        return true; // the rest are about photos, which can't be seen now
    }

    public void OnPointer(PointerEventArgs e)
    {
        if (e.Action == PointerAction.Move)
        {
            // Drawing something new under a still mouse also counts as a move: ignore it, or it would undo
            // choosing a pane with the arrow keys.
            if (e.Window == _pointerWindow && (e.Position - _lastPointer).Length < 4)
                return;
            _lastPointer = e.Position;
        }
        _pointerWindow = e.Window;
        CalendarView view = _views[e.Window];
        (object? hit, CalendarSpot? pane) = view.HitAt(e.Window.TranslatePoint(e.Position, view));
        if (pane is { } over)
            Activate(over == CalendarSpot.AgendaPane);

        if (e.Action == PointerAction.Wheel)
        {
            if (IsEventOpen)
                view.ScrollNotes(-Math.Sign(e.WheelDelta));
            else
                Move(-Math.Sign(e.WheelDelta));
        }
        else if (e.Action is PointerAction.Click or PointerAction.DoubleClick)
        {
            switch (hit)
            {
                // The second half of a double-click lands on the box that the first half opened.
                case CalendarItem item:
                    SetOpen(item, e.Window);
                    Draw();
                    break;
                case CalendarSpot.Previous: Move(-1); break;
                case CalendarSpot.Next: Move(1); break;
                case CalendarSpot.Box: break;
                default:
                    if (e.Action == PointerAction.Click)
                        CloseEvent();
                    break;
            }
        }
    }

    /// <summary>Closes the event's details; false if none were open.</summary>
    public bool CloseEvent()
    {
        if (_open is null)
            return false;
        SetOpen(null, null);
        Draw();
        return true;
    }

    private void SetOpen(CalendarItem? item, SaverWindow? window)
    {
        bool changed = item is null != _open is null;
        _open = item;
        _openWindow = window;
        if (changed)
            OpenChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Activate(bool agenda)
    {
        if (_agendaActive == agenda)
            return;
        _agendaActive = agenda;
        Draw();
    }

    /// <summary>One step back or forward: to the next event if one is open, otherwise scrolling the active pane.</summary>
    private void Move(int step)
    {
        IReadOnlyList<CalendarItem> items = _feeds.Snapshot.Items;
        if (_open is not null)
        {
            if (Step(items, _open, step) is { } next)
                _open = next;
            else
                (_openWindow ?? _windows[0]).ShowToast(step < 0 ? "Nothing earlier" : "Nothing later");
        }
        else if (_agendaActive)
        {
            int now = CalendarPages.Agenda(items, DateTime.Now).Now;
            _agendaOffset = Math.Clamp(_agendaOffset + step, -now, Math.Max(0, items.Count - 1 - now));
        }
        else
        {
            _pageOffset = CalendarPages.ClampOffset(_settings, DateOnly.FromDateTime(DateTime.Now), _pageOffset + step);
        }
        Draw();
    }

    private static CalendarItem? Step(IReadOnlyList<CalendarItem> items, CalendarItem from, int step)
    {
        int at = -1;
        for (int i = 0; i < items.Count && at < 0; i++)
        {
            if (items[i] == from)
                at = i;
        }
        if (at < 0) // changed by a refresh meanwhile: carry on from its time
            return step > 0 ? items.FirstOrDefault(i => i.Start >= from.Start) : items.LastOrDefault(i => i.Start < from.Start);
        at += step;
        return at >= 0 && at < items.Count ? items[at] : null;
    }

    /// <summary>What Enter opens: the first event in the active pane, or in the calendar the next one still to come.</summary>
    private CalendarItem? FirstInView()
    {
        IReadOnlyList<CalendarItem> items = _feeds.Snapshot.Items;
        DateTime now = DateTime.Now;
        if (_agendaActive)
        {
            (IReadOnlyList<CalendarItem> agenda, int current) = CalendarPages.Agenda(items, now);
            return agenda.ElementAtOrDefault(current + _agendaOffset);
        }
        CalendarPage page = CalendarPages.Page(_settings, DateOnly.FromDateTime(now), _pageOffset);
        List<CalendarItem> shown = items.Where(i => i.FirstDay <= page.Last && i.LastDay >= page.First).ToList();
        return shown.FirstOrDefault(i => i.End > now) ?? shown.FirstOrDefault();
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _timer.Stop();
        _stop.Cancel();
        _stop.Dispose();
    }
}
