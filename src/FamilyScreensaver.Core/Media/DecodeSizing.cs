namespace FamilyScreensaver.Core.Media;

public static class DecodeSizing
{
    /// <summary>
    /// Width (in the file's stored orientation, before EXIF rotation) to decode at so the displayed image
    /// still covers a <paramref name="tileWidth"/>×<paramref name="tileHeight"/> tile. Returns 0 to decode
    /// at full size because the image is no bigger than needed.
    /// </summary>
    public static int DecodeWidth(MediaItem item, int tileWidth, int tileHeight)
    {
        if (tileWidth <= 0 || tileHeight <= 0)
            return 0;

        // The decoder works on the stored image, so a sideways photo needs the tile's sides swapped.
        (int needWidth, int needHeight) = item.IsRotated90 ? (tileHeight, tileWidth) : (tileWidth, tileHeight);

        if (item.Width <= 0 || item.Height <= 0)
            return Math.Max(needWidth, needHeight); // aspect unknown: a safe upper bound

        double scale = Math.Max((double)needWidth / item.Width, (double)needHeight / item.Height);
        return scale >= 1 ? 0 : (int)Math.Ceiling(item.Width * scale);
    }

    /// <summary>
    /// Width (stored orientation) to decode at so the whole displayed image fits inside a
    /// <paramref name="boxWidth"/>×<paramref name="boxHeight"/> area at full sharpness (full screen).
    /// Returns 0 to decode at full size.
    /// </summary>
    public static int FitDecodeWidth(MediaItem item, int boxWidth, int boxHeight)
    {
        if (boxWidth <= 0 || boxHeight <= 0)
            return 0;
        (int fitWidth, int fitHeight) = item.IsRotated90 ? (boxHeight, boxWidth) : (boxWidth, boxHeight);
        if (item.Width <= 0 || item.Height <= 0)
            return Math.Max(fitWidth, fitHeight); // aspect unknown: never smaller than needed

        double scale = Math.Min((double)fitWidth / item.Width, (double)fitHeight / item.Height);
        return scale >= 1 ? 0 : (int)Math.Ceiling(item.Width * scale);
    }

    /// <summary>Largest poster frame worth asking Windows for; posters only show briefly.</summary>
    public const int MaxPosterBox = 1600;

    /// <summary>
    /// Size of the square box to request a video poster frame in. The thumbnail comes back fitted inside
    /// the box, so the box must be big enough that the fitted frame still covers the tile.
    /// </summary>
    public static int PosterBox(MediaItem item, int tileWidth, int tileHeight)
    {
        int tile = Math.Max(Math.Max(tileWidth, tileHeight), 1);
        if (item.DisplayWidth <= 0 || item.DisplayHeight <= 0)
            return Math.Min(tile * 16 / 9, MaxPosterBox); // aspect unknown: assume a common video shape

        double aspect = (double)item.DisplayWidth / item.DisplayHeight;
        // A frame fitted into a box has its long side equal to the box; its short side must reach the tile.
        double needed = Math.Max(
            Math.Max(tileWidth, tileHeight * aspect),
            Math.Max(tileHeight, tileWidth / aspect));
        return Math.Clamp((int)Math.Ceiling(needed), 1, MaxPosterBox);
    }
}
