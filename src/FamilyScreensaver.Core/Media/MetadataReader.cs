using System.Globalization;
using MetadataExtractor;
using MetadataExtractor.Formats.Exif;
using MetadataExtractor.Formats.Jpeg;
using MdDirectory = MetadataExtractor.Directory;

namespace FamilyScreensaver.Core.Media;

/// <summary>
/// Reads date taken, GPS, orientation, pixel size and video duration with MetadataExtractor. Only the
/// headers are read (for JPEG it stops at the image data), which matters on network folders.
/// </summary>
public sealed class MetadataReader : IMediaMetadataReader
{
    private const int BufferSize = 16 * 1024;

    // Bump when extraction changes so existing cache entries are re-read (or fixed by Upgrade).
    // 2: sideways videos turned the wrong way (90° and 270° were swapped).
    public int Version => 2;

    public MediaItem? Upgrade(MediaItem item, int fromVersion)
    {
        if (fromVersion != 1)
            return null;
        // Version 1 swapped 90° and 270° for videos; nothing else changed.
        return item.Kind == MediaKind.Video && item.Orientation is 6 or 8
            ? item with { Orientation = item.Orientation == 6 ? 8 : 6 }
            : item;
    }

    public MediaMetadata Read(string path, MediaKind kind)
    {
        // WMV (ASF) isn't supported by MetadataExtractor; fall back to file dates without an error.
        if (string.Equals(System.IO.Path.GetExtension(path), ".wmv", StringComparison.OrdinalIgnoreCase))
            return MediaMetadata.Empty;

        IReadOnlyList<MdDirectory> directories;
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                   FileShare.ReadWrite | FileShare.Delete, BufferSize, FileOptions.RandomAccess))
        {
            try
            {
                directories = ImageMetadataReader.ReadMetadata(stream);
            }
            catch (IOException)
            {
                throw;
            }
            catch (Exception)
            {
                // ImageProcessingException, or a parser bug on a malformed file.
                return new MediaMetadata { Error = true };
            }
        }

        return Extract(directories);
    }

    /// <summary>Pulls the fields we need out of parsed metadata. Public for tests.</summary>
    public static MediaMetadata Extract(IReadOnlyList<MdDirectory> directories)
    {
        var exifIfd0 = directories.OfType<ExifIfd0Directory>().FirstOrDefault();
        var exifSub = directories.OfType<ExifSubIfdDirectory>().FirstOrDefault();

        DateTime? taken = ExifDate(exifSub, ExifDirectoryBase.TagDateTimeOriginal)
                          ?? ExifDate(exifSub, ExifDirectoryBase.TagDateTimeDigitized)
                          ?? ExifDate(exifIfd0, ExifDirectoryBase.TagDateTime)
                          ?? QuickTimeDate(directories);

        (double lat, double lon)? location = ExifLocation(directories) ?? QuickTimeLocation(directories);

        int orientation = 1;
        if (exifIfd0 is not null && exifIfd0.TryGetInt32(ExifDirectoryBase.TagOrientation, out int o) && o is >= 1 and <= 8)
            orientation = o;
        else
            orientation = VideoRotationAsOrientation(directories);

        (int width, int height) = PixelSize(directories, exifSub);

        return new MediaMetadata
        {
            Taken = taken,
            Latitude = location?.lat,
            Longitude = location?.lon,
            Orientation = orientation,
            Width = width,
            Height = height,
            DurationSeconds = Duration(directories),
        };
    }

    /// <summary>Rejects the empty/epoch dates cameras write when the clock wasn't set.</summary>
    public static bool IsPlausibleDate(DateTime value) =>
        value.Year >= 1971 && value <= DateTime.Now.AddDays(2);

    private static DateTime? ExifDate(MdDirectory? directory, int tag)
    {
        if (directory is null)
            return null;
        try
        {
            if (directory.TryGetDateTime(tag, out DateTime value) && IsPlausibleDate(value))
                return DateTime.SpecifyKind(value, DateTimeKind.Unspecified);
        }
        catch (Exception)
        {
            // Malformed date string.
        }
        return null;
    }

    private static (double, double)? ExifLocation(IReadOnlyList<MdDirectory> directories)
    {
        foreach (GpsDirectory gps in directories.OfType<GpsDirectory>())
        {
            try
            {
                if (gps.TryGetGeoLocation(out GeoLocation location) &&
                    GeoValidation.IsUsable(location.Latitude, location.Longitude))
                    return (location.Latitude, location.Longitude);
            }
            catch (Exception)
            {
                // Malformed GPS data.
            }
        }
        return null;
    }

    private static bool IsQuickTime(MdDirectory d) => d.Name.StartsWith("QuickTime", StringComparison.Ordinal);

    /// <summary>
    /// Videos: prefer the Apple "creation date" text (local time with offset), then the movie header's
    /// "Created" time (UTC; converted to this computer's local time).
    /// </summary>
    private static DateTime? QuickTimeDate(IReadOnlyList<MdDirectory> directories)
    {
        var quickTime = directories.Where(IsQuickTime).ToList();

        foreach (MdDirectory d in quickTime)
        {
            foreach (Tag tag in d.Tags)
            {
                if (!tag.Name.Equals("Creation Date", StringComparison.OrdinalIgnoreCase))
                    continue;
                string? text = d.GetString(tag.Type);
                if (DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTimeOffset dto) &&
                    IsPlausibleDate(dto.DateTime))
                    return DateTime.SpecifyKind(dto.DateTime, DateTimeKind.Unspecified);
            }
        }

        foreach (MdDirectory d in quickTime)
        {
            foreach (Tag tag in d.Tags)
            {
                if (!tag.Name.Equals("Created", StringComparison.OrdinalIgnoreCase))
                    continue;
                try
                {
                    if (d.TryGetDateTime(tag.Type, out DateTime utc))
                    {
                        DateTime local = DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime();
                        if (IsPlausibleDate(local))
                            return DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
                    }
                }
                catch (Exception)
                {
                    // Unexpected value type.
                }
            }
        }

        return null;
    }

    private static (double, double)? QuickTimeLocation(IReadOnlyList<MdDirectory> directories)
    {
        foreach (MdDirectory d in directories.Where(IsQuickTime))
        {
            foreach (Tag tag in d.Tags)
            {
                if (tag.Name.Contains("GPS", StringComparison.OrdinalIgnoreCase) ||
                    tag.Name.Contains("Location", StringComparison.OrdinalIgnoreCase))
                {
                    if (Iso6709.TryParse(d.GetString(tag.Type), out double lat, out double lon))
                        return (lat, lon);
                }
            }
        }
        return null;
    }

    private static (int, int) PixelSize(IReadOnlyList<MdDirectory> directories, ExifSubIfdDirectory? exifSub)
    {
        // The JPEG frame header is authoritative; EXIF sizes are sometimes stale after editing.
        foreach (JpegDirectory jpeg in directories.OfType<JpegDirectory>())
        {
            if (jpeg.TryGetInt32(JpegDirectory.TagImageWidth, out int w) &&
                jpeg.TryGetInt32(JpegDirectory.TagImageHeight, out int h) && w > 0 && h > 0)
                return (w, h);
        }

        // PNG, GIF, BMP, WebP, HEIF and video track headers, matched by tag name.
        foreach (MdDirectory d in directories)
        {
            if (d is ExifDirectoryBase)
                continue;
            int w = FindInt(d, "Image Width", "Width");
            int h = FindInt(d, "Image Height", "Height");
            if (w > 0 && h > 0)
                return (w, h);
        }

        if (exifSub is not null &&
            exifSub.TryGetInt32(ExifDirectoryBase.TagExifImageWidth, out int ew) &&
            exifSub.TryGetInt32(ExifDirectoryBase.TagExifImageHeight, out int eh) && ew > 0 && eh > 0)
            return (ew, eh);

        // TIFF files keep their size in the first image directory.
        ExifIfd0Directory? ifd0 = directories.OfType<ExifIfd0Directory>().FirstOrDefault();
        if (ifd0 is not null &&
            ifd0.TryGetInt32(ExifDirectoryBase.TagImageWidth, out int tw) &&
            ifd0.TryGetInt32(ExifDirectoryBase.TagImageHeight, out int th) && tw > 0 && th > 0)
            return (tw, th);

        return (0, 0);
    }

    /// <summary>
    /// Phones record portrait video as landscape frames plus a rotation in the video track header.
    /// Maps it to the equivalent EXIF orientation (6 = turn 90° clockwise, 3 = 180°, 8 = 90° counter-
    /// clockwise) so both are handled the same way. MetadataExtractor reports the matrix's angle
    /// counter-clockwise: a phone's usual portrait matrix (0 1 −1 0), which players turn 90° clockwise,
    /// comes out as 270.
    /// </summary>
    private static int VideoRotationAsOrientation(IReadOnlyList<MdDirectory> directories)
    {
        foreach (MdDirectory d in directories.Where(IsQuickTime))
        {
            if (FindInt(d, "Width") <= 0)
                continue; // audio track
            foreach (Tag tag in d.Tags)
            {
                if (!tag.Name.Equals("Rotation", StringComparison.OrdinalIgnoreCase))
                    continue;
                try
                {
                    if (!d.TryGetDouble(tag.Type, out double degrees))
                        continue;
                    int normalized = ((int)Math.Round(degrees / 90) * 90 % 360 + 360) % 360;
                    return normalized switch { 270 => 6, 180 => 3, 90 => 8, _ => 1 };
                }
                catch (Exception)
                {
                    // Unexpected value type.
                }
            }
        }
        return 1;
    }

    private static int FindInt(MdDirectory directory, params string[] names)
    {
        foreach (Tag tag in directory.Tags)
        {
            if (!names.Any(n => tag.Name.Equals(n, StringComparison.OrdinalIgnoreCase)))
                continue;
            try
            {
                if (directory.TryGetInt32(tag.Type, out int value) && value > 0)
                    return value;
            }
            catch (Exception)
            {
                // Unexpected value type.
            }
        }
        return 0;
    }

    private static double? Duration(IReadOnlyList<MdDirectory> directories)
    {
        foreach (MdDirectory d in directories)
        {
            if (d is ExifDirectoryBase)
                continue;
            foreach (Tag tag in d.Tags)
            {
                if (!tag.Name.StartsWith("Duration", StringComparison.OrdinalIgnoreCase))
                    continue;

                object? value = d.GetObject(tag.Type);
                double? seconds = value switch
                {
                    TimeSpan ts => ts.TotalSeconds,
                    string s when TimeSpan.TryParse(s, CultureInfo.InvariantCulture, out TimeSpan ts) => ts.TotalSeconds,
                    _ => null,
                };
                if (seconds is > 0 and < 7 * 24 * 3600)
                    return seconds;
            }
        }
        return null;
    }
}
