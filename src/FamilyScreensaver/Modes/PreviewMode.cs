using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using FamilyScreensaver.Core;
using FamilyScreensaver.Core.Diagnostics;
using FamilyScreensaver.Core.Geo;
using FamilyScreensaver.Core.Layouts;
using FamilyScreensaver.Core.Settings;
using FamilyScreensaver.Interop;
using FamilyScreensaver.Layouts;
using FamilyScreensaver.Media;

namespace FamilyScreensaver.Modes;

/// <summary>
/// <c>/p &lt;hwnd&gt;</c>: a live miniature of the screensaver in the little monitor picture of the
/// Screen Saver Settings dialog, as a WS_CHILD window. The chosen style runs at a "virtual" screen size
/// and is scaled down, so it looks like the real thing. It uses the cached index only (no folder scan),
/// photos only, no captions. The dialog keeps one parent window for as long as it is open and closes only
/// our child window when it wants a preview gone, so <see cref="PreviewLifetime"/> decides when to exit.
/// </summary>
internal sealed class PreviewMode : IDisposable
{
    /// <summary>The preview pretends to be a screen this wide (DIPs), then scales to fit.</summary>
    private const double VirtualWidth = 1280;

    /// <summary>Window property on the parent holding the process id of the newest preview in it.</summary>
    private const string NewestPreviewProperty = "FamilyScreensaver.NewestPreview";

    private readonly HwndSource _source;
    private readonly DispatcherTimer _parentWatch;
    private readonly MediaLibrary _library;
    private readonly ImageLoader _loader;
    private readonly VideoTileController _videos;
    private readonly LayoutHost _host;
    private readonly TextBlock _title;

    private PreviewMode(App app, IntPtr parent)
    {
        NativeMethods.GetClientRect(parent, out NativeMethods.RECT client);
        int width = Math.Max(1, client.Right - client.Left);
        int height = Math.Max(1, client.Bottom - client.Top);

        AppSettings settings = new SettingsStore(AppPaths.SettingsFile).Load().Clone();
        settings.ShowCaptions = false;     // unreadable at this size
        settings.ShowClock = false;        // the preview shows only photos
        settings.MaxConcurrentVideos = 0;  // never play video in the preview
        _library = new MediaLibrary(settings);
        _library.Picker.PhotosOnly = true;
        _library.Picker.Location = LocationFilter.ForStart(settings);
        _loader = new ImageLoader(maxConcurrentDecodes: 2);
        _videos = new VideoTileController(_library.Picker, settings);
        var services = new LayoutServices(_library.Picker, _loader, _videos, new PlaceNames(), settings);

        // Same shape as the preview box, VirtualWidth wide.
        var layoutPanel = new Grid { Width = VirtualWidth, Height = VirtualWidth * height / width, ClipToBounds = true };
        _host = new LayoutHost(layoutPanel, services);

        _title = new TextBlock
        {
            Text = "Family\nScreensaver",
            TextAlignment = TextAlignment.Center,
            Foreground = Brushes.White,
            FontWeight = FontWeights.SemiBold,
        };
        var background = new LinearGradientBrush(Color.FromRgb(0x1E, 0x2A, 0x44), Color.FromRgb(0x05, 0x05, 0x08), 90);
        background.Freeze();
        var root = new Grid
        {
            Background = background,
            Children =
            {
                new Viewbox { Margin = new Thickness(12), Child = _title },
                new Viewbox { Stretch = Stretch.Fill, Child = layoutPanel },
            },
        };

        var parameters = new HwndSourceParameters("FamilyScreensaverPreview")
        {
            ParentWindow = parent,
            WindowStyle = NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.WS_CLIPCHILDREN,
            PositionX = 0,
            PositionY = 0,
            Width = width,
            Height = height,
        };
        _source = new HwndSource(parameters) { RootVisual = root };
        if (!NativeMethods.SetProp(parent, NewestPreviewProperty, Environment.ProcessId))
            Log.Info("Could not mark the preview window; an older preview may keep running until its window closes.");

        DisplayStyle style = StyleRotation.First(settings.DisplayStyles, settings.MultiMonitorMode, 0);
        root.Dispatcher.BeginInvoke(() =>
        {
            root.UpdateLayout();
            _host.ShowStyle(style);
        }, DispatcherPriority.Loaded);
        _library.Start(rescan: false);

        _parentWatch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _parentWatch.Tick += (_, _) =>
        {
            string? exitReason = PreviewLifetime.ExitReason(
                parentExists: NativeMethods.IsWindow(parent),
                ownWindowExists: !_source.IsDisposed,
                newestPreviewId: NativeMethods.GetProp(parent, NewestPreviewProperty),
                ownId: Environment.ProcessId);
            if (exitReason is not null)
            {
                Log.Info($"Preview closing: {exitReason}.");
                _parentWatch!.Stop();
                app.RequestExit();
                return;
            }
            // The title card shows until photos arrive.
            _title.Visibility = _host.HasContent ? Visibility.Hidden : Visibility.Visible;
        };
        _parentWatch.Start();
        Log.Info($"Preview running ({width}×{height} px, style {style}).");
    }

    public static PreviewMode? Start(App app, nint parent)
    {
        if (parent == 0 || !NativeMethods.IsWindow(parent))
        {
            app.RequestExit();
            return null;
        }

        return new PreviewMode(app, parent);
    }

    public void Dispose()
    {
        _parentWatch.Stop();
        _host.Dispose();
        _videos.Dispose();
        _library.Dispose();
        _loader.Dispose();
        _source.Dispose();
    }
}
