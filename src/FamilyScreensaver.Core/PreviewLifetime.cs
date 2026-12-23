namespace FamilyScreensaver.Core;

/// <summary>
/// When a <c>/p</c> preview should exit. The Screen Saver Settings dialog reuses one parent window for
/// every preview it starts, so waiting for the parent to be destroyed is not enough.
/// </summary>
public static class PreviewLifetime
{
    /// <summary>Why the preview should exit now, or null to keep running.</summary>
    /// <param name="parentExists">Whether the dialog's preview box still exists.</param>
    /// <param name="ownWindowExists">
    /// Whether our child window still exists. The dialog closes it when it starts another preview or
    /// another screensaver is chosen, but that alone doesn't end the process.
    /// </param>
    /// <param name="newestPreviewId">Process id of the newest preview in the same parent; 0 if unknown.</param>
    /// <param name="ownId">Our own process id.</param>
    public static string? ExitReason(bool parentExists, bool ownWindowExists, nint newestPreviewId, nint ownId)
    {
        if (!parentExists)
            return "the settings dialog closed";
        if (!ownWindowExists)
            return "the settings dialog closed this preview";
        if (newestPreviewId != 0 && newestPreviewId != ownId)
            return "a newer preview started";
        return null;
    }
}
