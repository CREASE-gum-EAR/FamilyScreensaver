namespace FamilyScreensaver.Core.Setup;

/// <summary>A Windows extension from the Microsoft Store, and what to tell someone who doesn't have it.</summary>
public sealed record CodecExtension(string Name, string StoreId, string Needed)
{
    public static readonly CodecExtension Heif = new(
        "HEIF Image Extension", "9PMMSR1CGPWG",
        "iPhones and some other phones save photos as HEIC files. Without this extension, those photos can't be shown. It's free.");

    public static readonly CodecExtension Hevc = new(
        "HEVC Video Extensions", "9NMZLZ57R3T7",
        "Many phones record HEVC (H.265) videos, and HEIC photos use HEVC too. Without this extension, they may not play or show. Microsoft charges a small price for it (US$0.99 when this was written).");

    public string StoreLink => $"ms-windows-store://pdp/?ProductId={StoreId}";

    public string Question =>
        $"A Windows extension is missing, or isn't working: {Name}\n\n{Needed}\n\nEverything else works without it. Open its Microsoft Store page?";
}

/// <summary>Works out which Windows extensions setup should suggest.</summary>
public static class CodecPlan
{
    /// <param name="heicWorks">A HEIC photo could be decoded.</param>
    /// <param name="heifInstalled">Microsoft's HEIF extension is installed.</param>
    /// <param name="hevcWorks">Windows has an HEVC video decoder.</param>
    public static IReadOnlyList<CodecExtension> Missing(bool heicWorks, bool heifInstalled, bool hevcWorks)
    {
        var missing = new List<CodecExtension>();
        // A HEIC photo needs both extensions, so a failure is only HEIF's fault if it's absent or HEVC is fine.
        if (!heicWorks && (!heifInstalled || hevcWorks))
            missing.Add(CodecExtension.Heif);
        if (!hevcWorks)
            missing.Add(CodecExtension.Hevc);
        return missing;
    }
}
