using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using FamilyScreensaver.Core.Input;
using FamilyScreensaver.Core.Media;
using FamilyScreensaver.Core.Settings;
using FamilyScreensaver.Input;
using FamilyScreensaver.Interop;
using FamilyScreensaver.Layouts;

namespace FamilyScreensaver.Windows;

/// <summary>One borderless, topmost window covering a single monitor.</summary>
public partial class SaverWindow : Window
{
    private static readonly TimeSpan ControlsHintDuration = TimeSpan.FromSeconds(5);

    private readonly PixelRect _bounds;
    private DispatcherTimer? _controlsHintTimer;
    private bool _interactive;
    private bool _guideOpen;
    private bool _fullScreen;
    private bool _calendar;
    private double _uiScale = 1;

    internal SaverWindow(MonitorInfo monitor)
    {
        InitializeComponent();
        _bounds = monitor.Bounds;

        // Rough placement before the HWND exists; corrected to exact physical pixels in ApplyBounds.
        Left = _bounds.Left;
        Top = _bounds.Top;
        Width = _bounds.Width;
        Height = _bounds.Height;

        SourceInitialized += (_, _) => ApplyBounds();
        SizeChanged += (_, _) =>
        {
            // Text is designed for a 1080-DIP-high screen; scale up on bigger ones (e.g. 4K at 100%).
            double scale = Math.Max(1, ActualHeight / 1080.0);
            _uiScale = scale;
            OverlayRoot.LayoutTransform = new ScaleTransform(scale, scale);
            SelectionBox.BorderThickness = new Thickness(4 * scale);
            SelectionStar.FontSize = 30 * scale;
        };
        Loaded += (_, _) => StartControlsHintTimer();
    }

    internal LayoutHost? Host { get; private set; }

    /// <summary>The monitor this window covers, in physical pixels.</summary>
    internal PixelRect MonitorBounds => _bounds;

    /// <summary>
    /// Creates the layout host. Nothing shows until <see cref="ShowFirst"/>.
    /// </summary>
    internal void AttachLayouts(LayoutServices services)
    {
        Host = new LayoutHost(LayoutPanel, services);
        Loaded += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            // After ApplyBounds and any DPI change, so the size and DPI are final.
            UpdateLayout();
            _sizeFinal = true;
            if (_firstStyle is { } style)
                Host.ShowStyle(style);
        }, DispatcherPriority.Loaded);
    }

    private bool _sizeFinal;
    private DisplayStyle? _firstStyle;

    /// <summary>Starts the slideshow with <paramref name="style"/>, once the window has its final size.</summary>
    internal void ShowFirst(DisplayStyle style)
    {
        _firstStyle = style;
        if (_sizeFinal)
            Host?.ShowStyle(style);
    }

    private IReadOnlyList<SourceFolder>? _shownSources;

    /// <summary>
    /// Lists the photo folders, marking the ones that weren't found, with <paramref name="footer"/>
    /// underneath; null hides the list.
    /// </summary>
    internal void SetSources(IReadOnlyList<SourceFolder>? sources, string footer = "")
    {
        SourcesFooter.Text = footer;
        if (ReferenceEquals(sources, _shownSources))
            return;
        _shownSources = sources;
        SourcesPanel.Visibility = sources is null ? Visibility.Collapsed : Visibility.Visible;
        SourcesList.Children.Clear();
        if (sources is null)
            return;

        SourcesTitle.Text = sources.Any(s => s.Found) ? "Some photo folders weren't found" : "Your photo folders weren't found";
        foreach (SourceFolder source in sources)
        {
            var line = new TextBlock { FontSize = 20, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 4) };
            line.Inlines.Add(new Run(source.Path) { Foreground = Brushes.White });
            if (!source.Found)
                line.Inlines.Add(new Run("  (not\u00A0found)") { Foreground = NotFoundBrush });
            SourcesList.Children.Add(line);
        }
    }

    // The settings window's dark red can't be read on black.
    private static readonly Brush NotFoundBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x6B)));

    private static Brush Freeze(Brush brush)
    {
        brush.Freeze();
        return brush;
    }

    /// <summary>A centered message (e.g. no photos found); null hides it.</summary>
    internal void SetStatus(string? text)
    {
        StatusText.Text = text ?? string.Empty;
        StatusText.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
    }

    internal void UpdateOverlay(OverlayState state)
    {
        _interactive = state.Mode == SaverMode.Interactive;

        ExitHint.Visibility = state.ExitHintVisible ? Visibility.Visible : Visibility.Collapsed;
        ExitHintText.Text = state.EscapeArmed ? "Press Esc again to exit" : "Press Esc twice to exit";

        if (_interactive)
            HideControlsHint(animate: false);
        RefreshPanels();
    }

    /// <summary>Where layouts' tiles and the full-screen view live, for hit testing and bounds.</summary>
    internal Grid LayoutArea => LayoutPanel;

    internal Grid FullScreenArea => FullScreenLayer;

    internal Grid CalendarArea => CalendarLayer;

    /// <summary>Fades the family calendar in or out over the photos.</summary>
    internal void SetCalendarVisible(bool visible)
    {
        _calendar = visible;
        CalendarLayer.IsHitTestVisible = visible;
        if (visible)
            CalendarLayer.Visibility = Visibility.Visible;
        var fade = new DoubleAnimation(visible ? 1 : 0, TimeSpan.FromSeconds(0.7));
        fade.Completed += (_, _) =>
        {
            if (!_calendar)
                CalendarLayer.Visibility = Visibility.Collapsed;
        };
        CalendarLayer.BeginAnimation(OpacityProperty, fade);
        RefreshPanels();
    }

    // The full-screen video's control bar (wired up by VideoControls).
    internal Button VideoPlay => VideoPlayButton;
    internal TextBlock VideoPlayIcon => VideoPlayGlyph;
    internal TextBlock VideoPositionText => VideoPosition;
    internal Slider VideoScrubBar => VideoSlider;
    internal TextBlock VideoDurationText => VideoDuration;
    internal Button VideoSound => VideoSoundButton;
    internal TextBlock VideoSoundIcon => VideoSoundGlyph;

    /// <summary>How far the info bar, toast and exit hint move up while the video controls show.</summary>
    private const double VideoControlsRoom = 64;

    /// <summary>Shows or hides the video control bar, moving the info bar and messages above it.</summary>
    internal void SetVideoControlsVisible(bool visible)
    {
        VideoControlsBar.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        double lift = visible ? VideoControlsRoom : 0;
        InfoBar.Margin = new Thickness(0, 0, 0, 24 + lift);
        Toast.Margin = new Thickness(0, 0, 0, 110 + lift);
        ExitHint.Margin = new Thickness(0, 0, 0, 170 + lift);
    }

    /// <summary>True if <paramref name="source"/> is part of the video control bar (its clicks go to it).</summary>
    internal bool IsInVideoControls(object? source) =>
        VideoControlsBar.Visibility == Visibility.Visible &&
        source is Visual element &&
        (element == VideoControlsBar || VideoControlsBar.IsAncestorOf(element));

    /// <summary>Shows or hides the guide (? / F1), scrolled to the top; it only shows in interactive mode.</summary>
    internal void SetGuideOpen(bool open)
    {
        _guideOpen = open;
        if (open)
            Guide.Scroller.ScrollToTop();
        RefreshPanels();
    }

    internal bool IsGuideOpen => _guideOpen;

    /// <summary>Scrolls the guide by a number of lines (positive = down).</summary>
    internal void ScrollGuideLines(int lines) =>
        Guide.Scroller.ScrollToVerticalOffset(Guide.Scroller.VerticalOffset + lines * 48);

    /// <summary>Scrolls the guide by a number of pages (positive = down).</summary>
    internal void ScrollGuidePages(int pages) =>
        Guide.Scroller.ScrollToVerticalOffset(Guide.Scroller.VerticalOffset + pages * Guide.Scroller.ViewportHeight * 0.9);

    internal void ScrollGuideToEnd(bool end)
    {
        if (end)
            Guide.Scroller.ScrollToEnd();
        else
            Guide.Scroller.ScrollToTop();
    }

    internal void SetFullScreen(bool open)
    {
        _fullScreen = open;
        FullScreenLayer.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        RefreshPanels();
    }

    internal void SetHelpStatus(string status, string? warnings, string onThisDayState, string locationState,
        string flipState, string clusterState, string keepAwakeState)
    {
        HelpStatus.Text = status;
        HelpWarnings.Text = warnings ?? string.Empty;
        HelpWarnings.Visibility = string.IsNullOrEmpty(warnings) ? Visibility.Collapsed : Visibility.Visible;
        OnThisDayState.Text = onThisDayState;
        LocationState.Text = locationState;
        FlipState.Text = flipState;
        ClusterState.Text = clusterState;
        KeepAwakeState.Text = keepAwakeState;
    }

    /// <summary>The "auto resumes after N seconds" number in the help.</summary>
    internal void SetAutoResumeSeconds(int seconds) => AutoResumeSeconds.Text = seconds.ToString(CultureInfo.CurrentCulture);

    /// <summary>Shows which filters are on ("On this day · Near home"), or hides the badge (null).</summary>
    internal void SetFilterBadge(string? text)
    {
        FilterBadgeText.Text = text ?? string.Empty;
        FilterBadge.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Draws the selection highlight around <paramref name="bounds"/> (window DIPs), or hides it.</summary>
    internal void ShowSelection(Rect? bounds, bool favorite)
    {
        if (bounds is not { } r || _fullScreen)
        {
            SelectionBox.Visibility = Visibility.Collapsed;
            SelectionStar.Visibility = Visibility.Collapsed;
            return;
        }

        double pad = 4 * _uiScale;
        Canvas.SetLeft(SelectionBox, r.X - pad);
        Canvas.SetTop(SelectionBox, r.Y - pad);
        SelectionBox.Width = r.Width + pad * 2;
        SelectionBox.Height = r.Height + pad * 2;
        SelectionBox.Visibility = Visibility.Visible;

        Canvas.SetLeft(SelectionStar, r.X + 10 * _uiScale);
        Canvas.SetTop(SelectionStar, r.Y + 4 * _uiScale);
        SelectionStar.Visibility = favorite ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Describes the selected item at the bottom of the screen; null title hides it.</summary>
    internal void ShowInfo(string? title, string? detail)
    {
        InfoTitle.Text = title ?? string.Empty;
        InfoDetail.Text = detail ?? string.Empty;
        InfoDetail.Visibility = string.IsNullOrEmpty(detail) ? Visibility.Collapsed : Visibility.Visible;
        InfoBar.Visibility = title is null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>A short message that fades away by itself.</summary>
    internal void ShowToast(string text)
    {
        ToastText.Text = text;
        Toast.Visibility = Visibility.Visible;
        var fade = new DoubleAnimationUsingKeyFrames();
        fade.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        fade.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(2.2))));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(2.8))));
        fade.Completed += (_, _) =>
        {
            if (Toast.Opacity == 0)
                Toast.Visibility = Visibility.Collapsed;
        };
        Toast.BeginAnimation(OpacityProperty, fade);
    }

    private void RefreshPanels()
    {
        bool showGuide = _interactive && _guideOpen;
        bool showHelp = _interactive && !_guideOpen && !_fullScreen && !_calendar;
        // These are about the photos; the calendar has its own hint at the bottom.
        StatusText.Opacity = SourcesPanel.Opacity = _calendar ? 0 : 1;
        FilterBadge.Opacity = _calendar ? 0 : 0.8;
        Guide.Visibility = showGuide ? Visibility.Visible : Visibility.Collapsed;
        HelpPanel.Visibility = showHelp ? Visibility.Visible : Visibility.Collapsed;
        HelpHint.Visibility = _interactive && !showHelp && !showGuide && !_calendar ? Visibility.Visible : Visibility.Collapsed;
        if (!_interactive)
        {
            ShowSelection(null, false);
            ShowInfo(null, null);
        }
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        // WPF resizes to Windows' suggested rect on a DPI change; snap back to the monitor afterwards.
        Dispatcher.BeginInvoke(ApplyBounds, DispatcherPriority.Loaded);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!App.IsExiting)
            e.Cancel = true;
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _controlsHintTimer?.Stop();
        base.OnClosed(e);
    }

    private void ApplyBounds()
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero)
            return;

        NativeMethods.SetWindowPos(hwnd, NativeMethods.HWND_TOPMOST,
            _bounds.Left, _bounds.Top, _bounds.Width, _bounds.Height, NativeMethods.SWP_NOACTIVATE);
    }

    private void StartControlsHintTimer()
    {
        _controlsHintTimer = new DispatcherTimer { Interval = ControlsHintDuration };
        _controlsHintTimer.Tick += (_, _) => HideControlsHint(animate: true);
        _controlsHintTimer.Start();
    }

    private void HideControlsHint(bool animate)
    {
        _controlsHintTimer?.Stop();
        if (ControlsHint.Visibility != Visibility.Visible)
            return;

        if (!animate)
        {
            ControlsHint.BeginAnimation(OpacityProperty, null);
            ControlsHint.Visibility = Visibility.Collapsed;
            return;
        }

        var fade = new DoubleAnimation(0, TimeSpan.FromSeconds(1));
        fade.Completed += (_, _) => ControlsHint.Visibility = Visibility.Collapsed;
        ControlsHint.BeginAnimation(OpacityProperty, fade);
    }
}
