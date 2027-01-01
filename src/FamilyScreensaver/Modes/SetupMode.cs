using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using FamilyScreensaver.Core.Diagnostics;
using FamilyScreensaver.Core.Setup;
using FamilyScreensaver.Interop;
using Microsoft.Win32;

namespace FamilyScreensaver.Modes;

/// <summary>
/// Installing and uninstalling. The setup program is this same program under another name
/// (FamilyScreensaverSetup.exe); installing copies it to System32 as FamilyScreensaver.scr.
/// <para>
/// Each job runs in two parts. The first runs as the user: it asks the questions and chooses the
/// screensaver, which is a per-user setting. It starts the second part as administrator, which only changes
/// files in System32 and Program Files and the "Installed apps" entry.
/// </para>
/// </summary>
internal static class SetupMode
{
    public const string InstallFilesArgument = "/install-files";
    public const string UninstallFilesArgument = "/uninstall-files";

    private const string Title = "Family Photo Screensaver Setup";
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\FamilyScreensaver";
    private const int ErrorCancelled = 1223; // the user said no to Windows' administrator prompt

    private static string ScreensaverFile => Path.Combine(Environment.SystemDirectory, "FamilyScreensaver.scr");

    private static string ProgramFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "FamilyScreensaver");

    /// <summary>A full copy of the program: "Installed apps" needs an .exe, as Windows starts a .scr as a screensaver.</summary>
    private static string UninstallerFile => Path.Combine(ProgramFolder, "Uninstall.exe");

    /// <summary>Where versions up to 2026-12-18 were put by the publish script.</summary>
    private static string OldPerUserFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "FamilyScreensaver", "FamilyScreensaver.scr");

    private static string ThisProgram =>
        Environment.ProcessPath ?? throw new InvalidOperationException("The program's own path is unknown.");

    // ---------- As the user ----------

    public static int Install() => Run(() =>
    {
        string? existing = new[] { ScreensaverFile, OldPerUserFile }.FirstOrDefault(File.Exists);
        InstallAction action = InstallPlan.For(existing is null ? null : VersionOf(existing), VersionOf(ThisProgram));
        string question = InstallPlan.Question(action, existing is null ? null : NameOf(existing), NameOf(ThisProgram));
        bool yes = MessageBox.Show(question, Title, MessageBoxButton.YesNo,
            action == InstallAction.Downgrade ? MessageBoxImage.Warning : MessageBoxImage.Question,
            action == InstallAction.Downgrade ? MessageBoxResult.No : MessageBoxResult.Yes) == MessageBoxResult.Yes;
        if (!yes || !RunAsAdministrator(InstallFilesArgument))
            return;

        RemoveOldPerUserCopy();
        MessageBox.Show(
            "Family Photo Screensaver is installed.\n\nScreen Saver Settings opens next. Click Settings… there to choose your photo folders.",
            Title, MessageBoxButton.OK, MessageBoxImage.Information);

        OfferMissingCodecs(CodecCheck.Missing());

        // Makes it the chosen screensaver for this user and opens Screen Saver Settings.
        Process.Start(new ProcessStartInfo(
            Path.Combine(Environment.SystemDirectory, "rundll32.exe"), $"desk.cpl,InstallScreenSaver {ScreensaverFile}")
        { UseShellExecute = false })?.Dispose();
    });

    public static int Uninstall() => Run(() =>
    {
        if (MessageBox.Show("Uninstall Family Photo Screensaver?", Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes
            || !RunAsAdministrator(UninstallFilesArgument))
            return;

        using (RegistryKey? desktop = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop", writable: true))
        {
            // Only if it's still the chosen one; Windows may have stored a shortened path, so compare names.
            if (desktop?.GetValue("SCRNSAVE.EXE") is string chosen
                && Path.GetFileName(chosen).StartsWith("Family", StringComparison.OrdinalIgnoreCase))
                desktop.DeleteValue("SCRNSAVE.EXE", throwOnMissingValue: false);
        }
        MessageBox.Show(
            "Family Photo Screensaver was uninstalled.\n\nYour settings, favorites and hidden items are still in %AppData%\\FamilyScreensaver, in case you install it again. You can delete that folder if you don't want them.",
            Title, MessageBoxButton.OK, MessageBoxImage.Information);
    });

    // ---------- As administrator ----------

    public static int InstallFiles() => Run(() =>
    {
        DeleteAtRestart(FileInstaller.Install(ThisProgram, ScreensaverFile));
        Directory.CreateDirectory(ProgramFolder);
        DeleteAtRestart(FileInstaller.Install(ThisProgram, UninstallerFile));

        using RegistryKey key = Registry.LocalMachine.CreateSubKey(UninstallKey);
        key.SetValue("DisplayName", "Family Photo Screensaver");
        key.SetValue("DisplayVersion", VersionOf(ThisProgram).ToString(3));
        key.SetValue("Publisher", "CREASE-gum-EAR");
        key.SetValue("DisplayIcon", UninstallerFile);
        key.SetValue("InstallLocation", ProgramFolder);
        key.SetValue("UninstallString", $"\"{UninstallerFile}\" /uninstall");
        key.SetValue("EstimatedSize", (int)(2 * new FileInfo(ThisProgram).Length / 1024), RegistryValueKind.DWord);
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        Log.Info($"Installed {NameOf(ThisProgram)} to {ScreensaverFile}.");
    });

    public static int UninstallFiles() => Run(() =>
    {
        DeleteAtRestart(FileInstaller.Remove(ScreensaverFile));
        // This is the program that's running, so it can only go at the next restart.
        DeleteAtRestart(FileInstaller.Remove(UninstallerFile));
        DeleteAtRestart(Directory.Exists(ProgramFolder) ? ProgramFolder : null); // Windows skips it if it isn't empty by then
        Registry.LocalMachine.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false);
        Log.Info("Uninstalled.");
    });

    // ---------- Helpers ----------

    /// <summary>Unlike a screensaver, setup must say what went wrong. Returns the process exit code.</summary>
    private static int Run(Action action)
    {
        try
        {
            action();
            return 0;
        }
        catch (Exception ex)
        {
            Log.Error("Setup failed.", ex);
            MessageBox.Show($"Setup couldn't finish.\n\n{ex.Message}", Title, MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }
    }

    /// <summary>False if the user declined, or the second part failed (it has already said why).</summary>
    private static bool RunAsAdministrator(string argument)
    {
        try
        {
            using Process? process = Process.Start(new ProcessStartInfo(ThisProgram, argument) { UseShellExecute = true, Verb = "runas" });
            process?.WaitForExit();
            return process?.ExitCode == 0;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            MessageBox.Show("Nothing was changed: Windows needs an administrator's permission for this.",
                Title, MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }
    }

    /// <summary>Asks about one extension at a time, because the Store shows one page at a time.</summary>
    private static void OfferMissingCodecs(IReadOnlyList<CodecExtension> missing)
    {
        foreach (CodecExtension extension in missing)
        {
            if (MessageBox.Show(extension.Question, Title, MessageBoxButton.YesNo, MessageBoxImage.Information) != MessageBoxResult.Yes)
                continue;
            try
            {
                Process.Start(new ProcessStartInfo(extension.StoreLink) { UseShellExecute = true })?.Dispose();
            }
            catch (Win32Exception ex)
            {
                // Some PCs have no Store; the screensaver itself is already installed.
                Log.Warn("Couldn't open the Microsoft Store.", ex);
                MessageBox.Show($"The Microsoft Store couldn't be opened. You can search for \"{extension.Name}\" there later.",
                    Title, MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
    }

    private static void RemoveOldPerUserCopy()
    {
        try
        {
            if (!File.Exists(OldPerUserFile))
                return;
            File.Delete(OldPerUserFile);
            string folder = Path.GetDirectoryName(OldPerUserFile)!;
            if (!Directory.EnumerateFileSystemEntries(folder).Any())
                Directory.Delete(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn("Couldn't remove the previous copy of the screensaver; it is no longer used.", ex);
        }
    }

    private static void DeleteAtRestart(string? path)
    {
        if (path is not null && !NativeMethods.DeleteAtRestart(path))
            Log.Warn($"Couldn't arrange to delete '{path}' at the next restart.");
    }

    private static Version VersionOf(string file)
    {
        FileVersionInfo info = FileVersionInfo.GetVersionInfo(file);
        return new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart);
    }

    private static string NameOf(string file) =>
        FileVersionInfo.GetVersionInfo(file).ProductVersion is { Length: > 0 } name ? name : VersionOf(file).ToString();
}
