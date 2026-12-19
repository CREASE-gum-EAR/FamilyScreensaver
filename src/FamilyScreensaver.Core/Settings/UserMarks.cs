using System.Text.Json;
using FamilyScreensaver.Core.Diagnostics;

namespace FamilyScreensaver.Core.Settings;

/// <summary>
/// Hidden and favorite items, by file path. Stored only in marks.json; the media files themselves are
/// never touched. Thread-safe.
/// </summary>
public sealed class UserMarks
{
    private readonly object _gate = new();
    private readonly HashSet<string> _hidden = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _favorites = new(StringComparer.OrdinalIgnoreCase);
    private int _version;

    public UserMarks()
    {
    }

    public UserMarks(IEnumerable<string>? hidden, IEnumerable<string>? favorites)
    {
        foreach (string path in hidden ?? Enumerable.Empty<string>())
            _hidden.Add(path);
        foreach (string path in favorites ?? Enumerable.Empty<string>())
            _favorites.Add(path);
    }

    /// <summary>Increments on every change, so consumers can cheaply tell when to recompute.</summary>
    public int Version => Volatile.Read(ref _version);

    public bool IsHidden(string path)
    {
        lock (_gate)
            return _hidden.Contains(path);
    }

    public bool IsFavorite(string path)
    {
        lock (_gate)
            return _favorites.Contains(path);
    }

    public void SetHidden(string path, bool hidden) => Set(_hidden, path, hidden);

    public void SetFavorite(string path, bool favorite) => Set(_favorites, path, favorite);

    public IReadOnlyList<string> HiddenPaths()
    {
        lock (_gate)
            return _hidden.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public IReadOnlyList<string> FavoritePaths()
    {
        lock (_gate)
            return _favorites.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private void Set(HashSet<string> set, string path, bool value)
    {
        lock (_gate)
        {
            bool changed = value ? set.Add(path) : set.Remove(path);
            if (changed)
                Interlocked.Increment(ref _version);
        }
    }
}

/// <summary>Loads and saves <see cref="UserMarks"/> as marks.json. Loading never throws.</summary>
public sealed class UserMarksStore
{
    private sealed class MarksFile
    {
        public List<string> Hidden { get; set; } = new();
        public List<string> Favorites { get; set; } = new();
    }

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public UserMarksStore(string filePath)
    {
        if (!Path.IsPathFullyQualified(filePath))
            throw new ArgumentException("Marks path must be absolute.", nameof(filePath));
        FilePath = filePath;
    }

    public string FilePath { get; }

    public UserMarks Load()
    {
        if (!File.Exists(FilePath))
            return new UserMarks();

        try
        {
            MarksFile? file = JsonSerializer.Deserialize<MarksFile>(File.ReadAllText(FilePath), JsonOptions);
            return new UserMarks(
                file?.Hidden?.Where(p => !string.IsNullOrWhiteSpace(p)),
                file?.Favorites?.Where(p => !string.IsNullOrWhiteSpace(p)));
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // Unlike settings, losing marks would silently un-hide items, so keep the file for recovery.
            Log.Error($"Marks file '{FilePath}' could not be read; hidden/favorite marks are not applied.", ex);
            try
            {
                File.Copy(FilePath, FilePath + ".bad", overwrite: true);
            }
            catch (Exception copyEx) when (copyEx is IOException or UnauthorizedAccessException)
            {
                // Best effort.
            }
            return new UserMarks();
        }
    }

    /// <summary>Saves atomically (temp file + rename). Throws on I/O failure.</summary>
    public void Save(UserMarks marks)
    {
        var file = new MarksFile { Hidden = marks.HiddenPaths().ToList(), Favorites = marks.FavoritePaths().ToList() };
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        string tempPath = FilePath + ".tmp";
        File.WriteAllText(tempPath, JsonSerializer.Serialize(file, JsonOptions));
        File.Move(tempPath, FilePath, overwrite: true);
    }
}
