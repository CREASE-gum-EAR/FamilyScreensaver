namespace FamilyScreensaver.Core.Media;

/// <summary>What could be read from a file's embedded metadata. Every field is optional.</summary>
public sealed record MediaMetadata
{
    public static readonly MediaMetadata Empty = new();

    public DateTime? Taken { get; init; }
    public double? Latitude { get; init; }
    public double? Longitude { get; init; }
    public int Orientation { get; init; } = 1;
    public int Width { get; init; }
    public int Height { get; init; }
    public double? DurationSeconds { get; init; }

    /// <summary>The file was opened, but its metadata couldn't be parsed.</summary>
    public bool Error { get; init; }
}

public interface IMediaMetadataReader
{
    /// <summary>
    /// Bump when extraction improves, so cached items are re-read on the next scan.
    /// </summary>
    int Version { get; }

    /// <summary>
    /// Reads metadata. Throws <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/>
    /// when the file can't be opened; returns a result with <see cref="MediaMetadata.Error"/> set when it
    /// opened but couldn't be parsed.
    /// </summary>
    MediaMetadata Read(string path, MediaKind kind);

    /// <summary>
    /// Brings an item cached by reader version <paramref name="fromVersion"/> up to date without reading
    /// the file, or returns null if the file has to be read again.
    /// </summary>
    MediaItem? Upgrade(MediaItem item, int fromVersion) => null;
}
