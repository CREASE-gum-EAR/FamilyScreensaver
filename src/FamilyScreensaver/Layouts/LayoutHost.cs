using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using FamilyScreensaver.Core.Diagnostics;
using FamilyScreensaver.Core.Media;
using FamilyScreensaver.Core.Settings;

namespace FamilyScreensaver.Layouts;

/// <summary>
/// Owns the layout on one monitor and switches between styles (for Rotate) with a crossfade: the new
/// layout starts underneath while the old one fades out, then the old one is stopped.
/// </summary>
internal sealed class LayoutHost : IDisposable
{
    private static readonly Duration TransitionDuration = new(TimeSpan.FromSeconds(2.5));

    private readonly Panel _panel;
    private readonly LayoutServices _services;
    private readonly List<(ILayoutEngine Layout, Canvas Canvas)> _retiring = new();
    private Canvas? _currentCanvas;
    private bool _paused;

    public LayoutHost(Panel panel, LayoutServices services)
    {
        _panel = panel;
        _services = services;
    }

    public ILayoutEngine? Current { get; private set; }

    public DisplayStyle? CurrentStyle { get; private set; }

    public bool HasContent => Current?.HasContent == true;

    public IReadOnlyList<SelectableTile> GetSelectableTiles() =>
        Current?.GetSelectableTiles() ?? Array.Empty<SelectableTile>();

    public void RemoveItem(MediaItem item) => Current?.RemoveItem(item);

    public bool Scrub(double screens) => Current?.Scrub(screens) ?? false;

    /// <summary>Starts the current style afresh (e.g. after the selection rules changed), crossfading.</summary>
    public void Reload()
    {
        if (CurrentStyle is { } style)
            ShowStyle(style, force: true);
    }

    /// <summary>Shows <paramref name="style"/>, crossfading from the current style if there is one.</summary>
    public void ShowStyle(DisplayStyle style, bool force = false)
    {
        if (style == CurrentStyle && !force)
            return;

        var canvas = new Canvas { ClipToBounds = true };
        _panel.Children.Insert(0, canvas); // underneath the current layout
        _panel.UpdateLayout();

        ILayoutEngine layout = Create(style);
        layout.Initialize(canvas, new Size(_panel.ActualWidth, _panel.ActualHeight), _services);
        layout.Start();
        if (_paused)
            layout.Pause();

        ILayoutEngine? oldLayout = Current;
        Canvas? oldCanvas = _currentCanvas;
        Current = layout;
        CurrentStyle = style;
        _currentCanvas = canvas;

        if (oldLayout is null || oldCanvas is null)
            return;

        if (!force)
            Log.Info($"Switching display style to {style}.");
        // The old layout stops changing at once (and its videos stop) while it fades out.
        oldLayout.Pause();
        oldCanvas.IsHitTestVisible = false;
        var retiring = (oldLayout, oldCanvas);
        _retiring.Add(retiring);
        var fade = new DoubleAnimation(0, TransitionDuration) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
        fade.Completed += (_, _) =>
        {
            if (!_retiring.Remove(retiring))
                return;
            oldLayout.Dispose();
            _panel.Children.Remove(oldCanvas);
        };
        oldCanvas.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    public void Pause()
    {
        _paused = true;
        Current?.Pause();
    }

    public void Resume()
    {
        _paused = false;
        Current?.Resume();
    }

    public void Dispose()
    {
        foreach ((ILayoutEngine layout, Canvas canvas) in _retiring)
        {
            canvas.BeginAnimation(UIElement.OpacityProperty, null);
            layout.Dispose();
        }
        _retiring.Clear();
        Current?.Dispose();
        Current = null;
        _panel.Children.Clear();
    }

    private static ILayoutEngine Create(DisplayStyle style) => style switch
    {
        DisplayStyle.Mosaic => new MosaicGridLayout(),
        DisplayStyle.Polaroid => new PhotoStackLayout(),
        DisplayStyle.Moments => new MomentsLayout(),
        DisplayStyle.CascadeRandom => new CascadeLayout(moments: false),
        DisplayStyle.CascadeMoments => new CascadeLayout(moments: true),
        _ => new CollageWallLayout(),
    };
}
