using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using FamilyScreensaver.Core;
using FamilyScreensaver.Core.Diagnostics;
using FamilyScreensaver.Modes;

namespace FamilyScreensaver;

public partial class App : Application
{
    private IDisposable? _mode;

    /// <summary>
    /// True once the app has decided to exit (Esc twice, session end, fatal error). Saver windows
    /// refuse to close (e.g. Alt+F4) until this is set.
    /// </summary>
    public static bool IsExiting { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        Log.FilePath = AppPaths.LogFile;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            Log.Error("Unhandled exception (AppDomain); the process is terminating.", args.ExceptionObject as Exception);
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            args.SetObserved();
            Log.Error("Unobserved task exception.", args.Exception);
        };

        try
        {
            LaunchArgs launch = LaunchArgsParser.Parse(e.Args, Environment.ProcessPath);
            Log.Info($"Starting in {launch.Mode} mode (args: '{string.Join(' ', e.Args)}').");

            int? setupResult = launch.Mode switch
            {
                LaunchMode.Setup => SetupMode.Install(),
                LaunchMode.InstallFiles => SetupMode.InstallFiles(),
                LaunchMode.Uninstall => SetupMode.Uninstall(),
                LaunchMode.UninstallFiles => SetupMode.UninstallFiles(),
                _ => null,
            };
            if (setupResult is { } exitCode)
            {
                Shutdown(exitCode);
                return;
            }

            _mode = launch.Mode switch
            {
                LaunchMode.Screensaver => ScreensaverMode.Start(this),
                LaunchMode.Preview => PreviewMode.Start(this, launch.WindowHandle),
                _ => ConfigMode.Start(this, launch.WindowHandle),
            };
        }
        catch (Exception ex)
        {
            ExitAfterFatalError("Startup failed.", ex);
        }
    }

    /// <summary>Exit normally (e.g. after Esc was pressed twice).</summary>
    public void RequestExit()
    {
        IsExiting = true;
        Shutdown();
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        Log.Info($"Windows session ending ({e.ReasonSessionEnding}); exiting.");
        IsExiting = true;
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        IsExiting = true;
        try
        {
            _mode?.Dispose();
        }
        catch (Exception ex)
        {
            Log.Error("Error while shutting down.", ex);
        }

        Mouse.OverrideCursor = null;
        Log.Info($"Exited (code {e.ApplicationExitCode}).");
        base.OnExit(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        ExitAfterFatalError("Unhandled exception on the UI thread.", e.Exception);
    }

    private void ExitAfterFatalError(string message, Exception ex)
    {
        Log.Error(message + " Exiting.", ex);
        IsExiting = true;
        Shutdown(1);
    }
}
