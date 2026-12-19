namespace FamilyScreensaver.Core.Setup;

/// <summary>Puts a program file in place, or takes it away, even while an older copy of it is running.</summary>
public static class FileInstaller
{
    /// <summary>
    /// Copies <paramref name="source"/> to <paramref name="target"/>. The old file stays until the new one is
    /// completely written, so a failure part-way leaves the old version working.
    /// </summary>
    /// <returns>An old file that is still in use and should be deleted at the next restart, or null.</returns>
    public static string? Install(string source, string target)
    {
        string fresh = $"{target}.{Guid.NewGuid():N}.new";
        try
        {
            // Copies only the contents: File.Copy would also copy the "downloaded from the internet" mark,
            // and Windows could then stop to ask about it each time the screensaver starts.
            using (FileStream from = File.OpenRead(source))
            using (FileStream to = new(fresh, FileMode.CreateNew))
                from.CopyTo(to);

            string? old = MoveAside(target);
            try
            {
                File.Move(fresh, target);
            }
            catch when (old is not null)
            {
                File.Move(old, target);
                throw;
            }
            return old is null || TryDelete(old) ? null : old;
        }
        finally
        {
            TryDelete(fresh);
        }
    }

    /// <summary>Removes <paramref name="target"/>; same return value as <see cref="Install"/>.</summary>
    public static string? Remove(string target)
    {
        string? old = MoveAside(target);
        return old is null || TryDelete(old) ? null : old;
    }

    /// <summary>
    /// Windows won't overwrite or delete a running program, but does let it be renamed. The new name is
    /// unique, so deleting it at the next restart can't hit a file installed in the meantime.
    /// </summary>
    private static string? MoveAside(string target)
    {
        if (!File.Exists(target))
            return null;
        string old = $"{target}.{Guid.NewGuid():N}.old";
        File.Move(target, old);
        return old;
    }

    private static bool TryDelete(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
