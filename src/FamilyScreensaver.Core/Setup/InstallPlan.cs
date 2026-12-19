namespace FamilyScreensaver.Core.Setup;

public enum InstallAction
{
    /// <summary>Nothing is installed yet.</summary>
    Install,

    /// <summary>An older version is installed.</summary>
    Upgrade,

    /// <summary>This same version is installed.</summary>
    Reinstall,

    /// <summary>A newer version is installed.</summary>
    Downgrade,
}

/// <summary>What the setup program should offer, given what's already on the PC.</summary>
public static class InstallPlan
{
    /// <param name="installed">The installed file's version; null if there is none.</param>
    /// <param name="offered">The version of the setup program.</param>
    public static InstallAction For(Version? installed, Version offered)
    {
        if (installed is null)
            return InstallAction.Install;
        return offered.CompareTo(installed) switch
        {
            > 0 => InstallAction.Upgrade,
            0 => InstallAction.Reinstall,
            _ => InstallAction.Downgrade,
        };
    }

    /// <summary>The question to ask before installing.</summary>
    public static string Question(InstallAction action, string? installedName, string offeredName) => action switch
    {
        InstallAction.Upgrade =>
            $"Family Photo Screensaver is already installed.\n\nInstalled:\t{installedName}\nNew:\t{offeredName}\n\nUpgrade to the new version? Your settings are kept.",
        InstallAction.Reinstall =>
            $"This version of Family Photo Screensaver is already installed:\n\n{offeredName}\n\nInstall it again? Your settings are kept.",
        InstallAction.Downgrade =>
            $"A newer version of Family Photo Screensaver is already installed.\n\nInstalled:\t{installedName}\nThis one:\t{offeredName}\n\nReplace it with this older version?",
        _ => $"Install Family Photo Screensaver?\n\n{offeredName}",
    };
}
