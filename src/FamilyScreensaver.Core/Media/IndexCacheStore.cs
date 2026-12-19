using System.Text.Json;
using System.Text.Json.Serialization;
using FamilyScreensaver.Core.Diagnostics;

namespace FamilyScreensaver.Core.Media;

/// <summary>Contents of index.json.</summary>
public sealed class IndexCacheFile
{
    public const int CurrentFormat = 1;

    public int Format { get; set; } = CurrentFormat;

    /// <summary><see cref="IMediaMetadataReader.Version"/> that produced the items.</summary>
    public int ReaderVersion { get; set; }

    public List<MediaItem> Items { get; set; } = new();
}

/// <summary>Loads and saves the media index cache. Loading never throws.</summary>
public sealed class IndexCacheStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly object _saveGate = new();

    public IndexCacheStore(string filePath)
    {
        if (!Path.IsPathFullyQualified(filePath))
            throw new ArgumentException("Index path must be absolute.", nameof(filePath));
        FilePath = filePath;
    }

    public string FilePath { get; }

    /// <summary>The cached index, or an empty one if it's missing, unreadable or an old format.</summary>
    public IndexCacheFile Load()
    {
        if (!File.Exists(FilePath))
            return new IndexCacheFile();

        try
        {
            using FileStream stream = File.OpenRead(FilePath);
            IndexCacheFile? file = JsonSerializer.Deserialize<IndexCacheFile>(stream, JsonOptions);
            if (file is null || file.Format != IndexCacheFile.CurrentFormat)
                return new IndexCacheFile();

            file.Items = (file.Items ?? new List<MediaItem>())
                .Where(i => !string.IsNullOrEmpty(i.Path) && Path.IsPathFullyQualified(i.Path))
                .ToList();
            return file;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Log.Warn($"Media index cache '{FilePath}' could not be read; it will be rebuilt.", ex);
            return new IndexCacheFile();
        }
    }

    /// <summary>Saves atomically (temp file + rename). Thread-safe. Throws on I/O failure.</summary>
    public void Save(IReadOnlyCollection<MediaItem> items, int readerVersion)
    {
        var file = new IndexCacheFile { ReaderVersion = readerVersion, Items = items.ToList() };

        lock (_saveGate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            string tempPath = FilePath + ".tmp";
            using (FileStream stream = File.Create(tempPath))
                JsonSerializer.Serialize(stream, file, JsonOptions);
            File.Move(tempPath, FilePath, overwrite: true);
        }
    }
}
