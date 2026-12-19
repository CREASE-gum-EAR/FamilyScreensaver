using System.IO;
using System.Windows.Media.Imaging;
using FamilyScreensaver.Core.Diagnostics;
using FamilyScreensaver.Core.Media;
using FamilyScreensaver.Interop;

namespace FamilyScreensaver.Media;

/// <summary>
/// Decodes photos on background threads at the size they'll be shown (never full resolution on the UI
/// thread), applies EXIF rotation, and freezes the result so any thread can use it. For videos it loads
/// a poster frame instead. Shared by all monitors; limits how many decodes run at once.
/// </summary>
internal sealed class ImageLoader : IDisposable
{
    private readonly SemaphoreSlim _gate;
    private int _failedCount;

    public ImageLoader(int maxConcurrentDecodes = 4)
    {
        _gate = new SemaphoreSlim(maxConcurrentDecodes, maxConcurrentDecodes);
    }

    /// <summary>Files that couldn't be opened or decoded this session.</summary>
    public int FailedCount => Volatile.Read(ref _failedCount);

    /// <summary>
    /// Decodes <paramref name="item"/> so it covers a <paramref name="pixelWidth"/>×<paramref name="pixelHeight"/>
    /// tile (physical pixels). Returns null, and logs, if the file can't be read or decoded.
    /// </summary>
    public Task<BitmapSource?> LoadAsync(MediaItem item, int pixelWidth, int pixelHeight, CancellationToken cancellationToken) =>
        LoadCoreAsync(item, pixelWidth, pixelHeight, fit: false, cancellationToken);

    /// <summary>
    /// Decodes <paramref name="item"/> so all of it fits a <paramref name="pixelWidth"/>×<paramref name="pixelHeight"/>
    /// area at full sharpness (full-screen view). Returns null, and logs, on failure.
    /// </summary>
    public Task<BitmapSource?> LoadFitAsync(MediaItem item, int pixelWidth, int pixelHeight, CancellationToken cancellationToken) =>
        LoadCoreAsync(item, pixelWidth, pixelHeight, fit: true, cancellationToken);

    private async Task<BitmapSource?> LoadCoreAsync(MediaItem item, int pixelWidth, int pixelHeight, bool fit, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await Task.Run(() => Decode(item, pixelWidth, pixelHeight, fit), cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Interlocked.Increment(ref _failedCount);
            Log.Warn($"Could not show '{item.Path}': {ex.GetType().Name}: {ex.Message}");
            return null;
        }
        finally
        {
            _gate.Release();
        }
    }

    private static BitmapSource Decode(MediaItem item, int pixelWidth, int pixelHeight, bool fit)
    {
        if (item.Kind == MediaKind.Video)
        {
            int box = fit
                ? Math.Min(Math.Max(pixelWidth, pixelHeight), DecodeSizing.MaxPosterBox)
                : DecodeSizing.PosterBox(item, pixelWidth, pixelHeight);
            return ShellThumbnail.Get(item.Path, box);
        }

        // Stream the file with a large buffer rather than reading it into one big array: photos are
        // several MB, and large temporary arrays linger until a full garbage collection.
        using var stream = new FileStream(item.Path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete, bufferSize: 256 * 1024, FileOptions.SequentialScan);

        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        // Images from a stream aren't added to WPF's URI image cache, so no cache option is needed
        // (IgnoreImageCache with a StreamSource throws ArgumentNullException).
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.StreamSource = stream;

        int decodeWidth = fit
            ? DecodeSizing.FitDecodeWidth(item, pixelWidth, pixelHeight)
            : DecodeSizing.DecodeWidth(item, pixelWidth, pixelHeight);
        if (decodeWidth > 0)
            bitmap.DecodePixelWidth = decodeWidth; // height follows the aspect ratio

        bitmap.Rotation = item.Orientation switch
        {
            3 or 4 => Rotation.Rotate180,
            5 or 6 => Rotation.Rotate90,
            7 or 8 => Rotation.Rotate270,
            _ => Rotation.Rotate0, // mirrored orientations (2, 4, 5, 7) are shown unmirrored
        };

        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }

    public void Dispose() => _gate.Dispose();
}
