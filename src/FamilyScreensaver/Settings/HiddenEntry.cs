using System.ComponentModel;
using System.IO;
using System.Windows.Media.Imaging;
using FamilyScreensaver.Core.Diagnostics;
using FamilyScreensaver.Core.Media;
using FamilyScreensaver.Media;

namespace FamilyScreensaver.Settings;

/// <summary>A hidden item in the settings dialog, with a thumbnail that loads in the background.</summary>
public sealed class HiddenEntry : INotifyPropertyChanged
{
    private const int ThumbnailPixels = 144;

    private BitmapSource? _thumbnail;
    private string _status = string.Empty;

    public HiddenEntry(string path)
    {
        Path = path;
    }

    public string Path { get; }

    public string Name => System.IO.Path.GetFileName(Path);

    public string Folder => System.IO.Path.GetDirectoryName(Path) ?? string.Empty;

    public BitmapSource? Thumbnail
    {
        get => _thumbnail;
        private set
        {
            _thumbnail = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Thumbnail)));
        }
    }

    /// <summary>Shown in red, e.g. when the file can't be found.</summary>
    public string Status
    {
        get => _status;
        private set
        {
            _status = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Status)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Loads the thumbnail (and checks the file is there) off the UI thread.</summary>
    internal async Task LoadAsync(ImageLoader loader, CancellationToken cancellationToken)
    {
        MediaKind? kind = MediaTypes.GetKind(Path);
        MediaItem? item = await Task.Run(() =>
        {
            if (kind is null || !File.Exists(Path))
                return null;
            // Orientation, so sideways phone photos show upright.
            MediaMetadata metadata;
            try
            {
                metadata = new MetadataReader().Read(Path, kind.Value);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
            return new MediaItem
            {
                Path = Path,
                Kind = kind.Value,
                Orientation = metadata.Orientation,
                Width = metadata.Width,
                Height = metadata.Height,
            };
        }, cancellationToken);

        if (item is null)
        {
            Status = "Not found (the folder may be offline)";
            return;
        }

        try
        {
            Thumbnail = await loader.LoadFitAsync(item, ThumbnailPixels, ThumbnailPixels, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // Dialog closed.
        }
        catch (Exception ex)
        {
            Log.Warn($"Could not make a thumbnail for '{Path}': {ex.Message}");
        }
    }
}
