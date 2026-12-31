namespace FamilyScreensaver.Core.Media;

/// <summary>What one check of the photo folders showed, compared with the ones before.</summary>
/// <param name="Lost">Folders that have now gone missing.</param>
/// <param name="Back">Missing folders that can be reached again.</param>
/// <param name="Recovered">Folders that missed one check but answered the next: items may have failed meanwhile.</param>
/// <param name="CheckAgainSoon">A folder missed its first check; whether it's gone depends on the next one.</param>
public sealed record FolderChanges(
    IReadOnlyList<string> Lost, IReadOnlyList<string> Back, IReadOnlyList<string> Recovered, bool CheckAgainSoon)
{
    public bool Any => Lost.Count > 0 || Back.Count > 0;
}

/// <summary>
/// Follows which photo folders can be reached while the screensaver runs. A folder counts as gone only when
/// it misses two checks in a row, because a busy server or a disk that's spinning up can miss one, and a
/// folder that comes back is scanned again. Not thread-safe.
/// </summary>
public sealed class FolderWatch
{
    private readonly HashSet<string> _missedOne = new(StringComparer.OrdinalIgnoreCase);

    public FolderWatch(IReadOnlyList<SourceFolder> sources) => Sources = sources;

    /// <summary>Every folder, in the order of Settings, and whether it counts as found.</summary>
    public IReadOnlyList<SourceFolder> Sources { get; private set; }

    /// <summary>Takes in a check of the same folders, in the same order.</summary>
    public FolderChanges Update(IReadOnlyList<SourceFolder> check)
    {
        var lost = new List<string>();
        var back = new List<string>();
        var recovered = new List<string>();
        var sources = new SourceFolder[Sources.Count];
        for (int i = 0; i < sources.Length; i++)
        {
            string path = Sources[i].Path;
            bool found = Sources[i].Found;
            if (check[i].Found)
            {
                if (!found)
                    back.Add(path);
                else if (_missedOne.Contains(path))
                    recovered.Add(path);
                _missedOne.Remove(path);
                found = true;
            }
            else if (found && !_missedOne.Add(path))
            {
                _missedOne.Remove(path);
                lost.Add(path);
                found = false;
            }
            sources[i] = new SourceFolder(path, found);
        }
        Sources = sources;
        return new FolderChanges(lost, back, recovered, _missedOne.Count > 0);
    }
}
