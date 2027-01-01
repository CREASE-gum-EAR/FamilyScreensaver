using System.Text.Json.Serialization;

namespace FamilyScreensaver.Core.Media;

public enum MediaKind
{
    Photo,
    Video,
}

/// <summary>Supported file extensions.</summary>
public static class MediaTypes
{
    private static readonly HashSet<string> PhotoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".heic", ".webp", ".bmp", ".gif", ".tif", ".tiff",
    };

    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mov", ".m4v", ".wmv", ".avi", ".3gp",
    };

    /// <summary>The kind of media for a path, or null if the extension isn't supported.</summary>
    public static MediaKind? GetKind(string path)
    {
        string ext = Path.GetExtension(path);
        if (PhotoExtensions.Contains(ext))
            return MediaKind.Photo;
        if (VideoExtensions.Contains(ext))
            return MediaKind.Video;
        return null;
    }
}

/// <summary>
/// One photo or video in the index. Immutable; cached in index.json and matched to the file on disk by
/// path + size + last-write time.
/// </summary>
public sealed record MediaItem
{
    public string Path { get; init; } = "";

    public MediaKind Kind { get; init; }

    public long Size { get; init; }

    public DateTime LastWriteUtc { get; init; }

    /// <summary>
    /// When the photo/video was taken, as local wall-clock time where it was taken. Falls back to the
    /// file's own dates when the file has no usable metadata (see <see cref="TakenFromMetadata"/>).
    /// </summary>
    public DateTime Taken { get; init; }

    /// <summary>True when <see cref="Taken"/> came from EXIF or the video container, not file times.</summary>
    public bool TakenFromMetadata { get; init; }

    public double? Latitude { get; init; }

    public double? Longitude { get; init; }

    /// <summary>EXIF orientation 1–8 (1 = upright).</summary>
    public int Orientation { get; init; } = 1;

    /// <summary>Stored pixel width before applying <see cref="Orientation"/>; 0 if unknown.</summary>
    public int Width { get; init; }

    /// <summary>Stored pixel height before applying <see cref="Orientation"/>; 0 if unknown.</summary>
    public int Height { get; init; }

    /// <summary>Video length in seconds, when known.</summary>
    public double? DurationSeconds { get; init; }

    /// <summary>The file opened but its metadata couldn't be parsed.</summary>
    public bool MetadataError { get; init; }

    [JsonIgnore]
    public bool HasLocation => Latitude is not null && Longitude is not null;

    /// <summary>Orientations 5–8 are rotated 90°, so width and height swap on screen.</summary>
    [JsonIgnore]
    public bool IsRotated90 => Orientation is >= 5 and <= 8;

    [JsonIgnore]
    public int DisplayWidth => IsRotated90 ? Height : Width;

    [JsonIgnore]
    public int DisplayHeight => IsRotated90 ? Width : Height;

    /// <summary>Width / height as displayed, or null if the size is unknown.</summary>
    [JsonIgnore]
    public double? AspectRatio => Width > 0 && Height > 0 ? (double)DisplayWidth / DisplayHeight : null;

    /// <summary>True when both items refer to the same file path (case-insensitive).</summary>
    public static bool SamePath(MediaItem? a, MediaItem? b) =>
        a is not null && b is not null && string.Equals(a.Path, b.Path, StringComparison.OrdinalIgnoreCase);

    /// <summary>True when this item refers to <paramref name="path"/> (case-insensitive).</summary>
    public bool HasPath(string path) => string.Equals(Path, path, StringComparison.OrdinalIgnoreCase);
}
