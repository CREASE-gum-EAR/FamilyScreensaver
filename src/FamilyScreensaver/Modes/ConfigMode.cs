using System.Windows;
using System.Windows.Interop;
using FamilyScreensaver.Core;
using FamilyScreensaver.Core.Settings;
using FamilyScreensaver.Interop;
using FamilyScreensaver.Windows;

namespace FamilyScreensaver.Modes;

/// <summary><c>/c</c>, <c>/c:&lt;hwnd&gt;</c> or no arguments: show the settings dialog.</summary>
internal static class ConfigMode
{
    public static IDisposable? Start(App app, nint owner)
    {
        var window = new SettingsWindow(new SettingsStore(AppPaths.SettingsFile));

        if (owner != 0 && NativeMethods.IsWindow(owner))
        {
            new WindowInteropHelper(window).Owner = owner;
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        window.Closed += (_, _) => app.RequestExit();
        window.Show();
        return null;
    }
}
