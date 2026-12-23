namespace FamilyScreensaver.Core.Media;

/// <summary>One of the folders chosen in Settings, and whether it could be reached when last checked.</summary>
public sealed record SourceFolder(string Path, bool Found);

/// <summary>Checks whether the photo folders can be reached (unplugged USB drive, offline network share).</summary>
public static class SourceFolders
{
    /// <summary>
    /// Checks every folder at the same time. An offline network drive can take many seconds to say so, so a
    /// folder that hasn't answered within <paramref name="timeout"/> counts as not found.
    /// </summary>
    /// <param name="exists">For tests; <see cref="Directory.Exists"/> by default.</param>
    public static async Task<IReadOnlyList<SourceFolder>> CheckAsync(
        IReadOnlyList<string> folders, TimeSpan timeout, Func<string, bool>? exists = null)
    {
        exists ??= Directory.Exists;
        // LongRunning: a check that hangs must not tie up the thread pool, which also loads the photos.
        Task<bool>[] checks = folders.Select(folder => Task.Factory.StartNew(
            () => exists(folder), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();

        await Task.WhenAny(Task.WhenAll(checks), Task.Delay(timeout)).ConfigureAwait(false);
        return folders.Select((folder, i) =>
            new SourceFolder(folder, checks[i].IsCompletedSuccessfully && checks[i].Result)).ToArray();
    }
}
