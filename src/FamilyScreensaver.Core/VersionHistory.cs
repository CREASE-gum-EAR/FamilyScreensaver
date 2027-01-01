namespace FamilyScreensaver.Core;

/// <summary>
/// Every released version, newest first; Settings › About / Log shows the first as the current version and
/// the rest below it. When releasing, add the new one at the top and update Version / InformationalVersion
/// in src/FamilyScreensaver/FamilyScreensaver.csproj and CHANGELOG.md to match (a test checks they agree).
/// </summary>
public static class VersionHistory
{
    public static readonly IReadOnlyList<string> Versions = new[]
    {
        "2027-01-01 Clock and New Cascade Styles",
        "2026-12-31 Reconnecting Folders",
        "2026-12-24 Easier-to-See Months",
        "2026-12-23 Family Calendar & Agenda",
        "2026-12-19 Installer & Monitor Timer Fix",
        "2026-12-18 Monitor Power-Off Fix",
        "2026-12-15 Video Fullscreen Un-Mute & Auto-Loop",
        "2026-12-09 Fixed Time & Place Moments Randomness",
        "2026.12.08 First Release",
    };

    public static string Current => Versions[0];
}
