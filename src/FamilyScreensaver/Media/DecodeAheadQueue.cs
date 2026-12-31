using System.Collections.Concurrent;
using System.Windows.Media.Imaging;
using FamilyScreensaver.Core.Media;

namespace FamilyScreensaver.Media;

/// <summary>A picked item that's decoded and ready to show.</summary>
internal sealed record LoadedMedia(MediaItem Item, BitmapSource Image);

/// <summary>
/// Keeps a few items picked and decoded ahead of time at one tile size, so a layout can swap a tile
/// instantly. Refills itself in the background. Items it gives out stay "in use" in the picker until the
/// layout calls <see cref="MediaPicker.Release"/>.
/// </summary>
internal sealed class DecodeAheadQueue : IDisposable
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan FailureDelay = TimeSpan.FromSeconds(0.25);

    private readonly MediaPicker _picker;
    private readonly ImageLoader _loader;
    private readonly int _pixelWidth;
    private readonly int _pixelHeight;
    private readonly int _capacity;
    private readonly ConcurrentQueue<LoadedMedia> _ready = new();
    private readonly CancellationTokenSource _cancellation = new();
    private readonly object _refillGate = new();
    private int _pending;
    private bool _retryScheduled;
    private bool _disposed;

    public DecodeAheadQueue(MediaPicker picker, ImageLoader loader, int pixelWidth, int pixelHeight, int capacity = 10)
    {
        _picker = picker;
        _loader = loader;
        _pixelWidth = pixelWidth;
        _pixelHeight = pixelHeight;
        _capacity = Math.Max(1, capacity);
    }

    public int ReadyCount => _ready.Count;

    /// <summary>Starts filling the queue.</summary>
    public void Start() => Refill();

    /// <summary>Takes a ready item if there is one. Never blocks.</summary>
    public bool TryTake(out LoadedMedia? media)
    {
        bool taken = _ready.TryDequeue(out media);
        Refill();
        return taken;
    }

    /// <summary>
    /// Takes the first ready item that <paramref name="wanted"/> accepts, leaving the rest queued.
    /// Never blocks. Call from one thread only (the UI thread).
    /// </summary>
    public bool TryTake(Func<LoadedMedia, bool> wanted, out LoadedMedia? media)
    {
        media = null;
        int count = _ready.Count;
        List<LoadedMedia>? skipped = null;
        for (int i = 0; i < count && _ready.TryDequeue(out LoadedMedia? next); i++)
        {
            if (media is null && wanted(next))
                media = next;
            else
                (skipped ??= new List<LoadedMedia>()).Add(next);
        }
        if (skipped is not null)
        {
            foreach (LoadedMedia item in skipped)
                _ready.Enqueue(item);
        }
        if (media is not null)
            Refill();
        return media is not null;
    }

    private void Refill()
    {
        lock (_refillGate)
        {
            if (_disposed)
                return;

            while (_ready.Count + _pending < _capacity)
            {
                MediaItem? item = _picker.PickNext();
                if (item is null)
                {
                    // Nothing available right now (library still loading, or everything on screen).
                    ScheduleRetry();
                    return;
                }

                _pending++;
                _ = LoadAsync(item);
            }
        }
    }

    private void ScheduleRetry()
    {
        if (_retryScheduled)
            return;
        _retryScheduled = true;
        _ = Task.Delay(RetryDelay, _cancellation.Token).ContinueWith(_ =>
        {
            lock (_refillGate)
                _retryScheduled = false;
            Refill();
        }, TaskContinuationOptions.OnlyOnRanToCompletion);
    }

    private async Task LoadAsync(MediaItem item)
    {
        try
        {
            BitmapSource? image = await _loader.LoadAsync(item, _pixelWidth, _pixelHeight, _cancellation.Token).ConfigureAwait(false);
            if (image is null)
            {
                _picker.MarkUnavailable(item);
                // If the whole folder has gone, don't race through the library before that's noticed.
                await Task.Delay(FailureDelay, _cancellation.Token).ConfigureAwait(false);
                return;
            }

            lock (_refillGate)
            {
                if (_disposed)
                {
                    _picker.Release(item);
                    return;
                }
                _ready.Enqueue(new LoadedMedia(item, image));
            }
        }
        catch (OperationCanceledException)
        {
            _picker.Release(item);
        }
        finally
        {
            lock (_refillGate)
                _pending--;
            Refill();
        }
    }

    public void Dispose()
    {
        lock (_refillGate)
        {
            if (_disposed)
                return;
            _disposed = true;
        }

        _cancellation.Cancel();
        while (_ready.TryDequeue(out LoadedMedia? media))
            _picker.Release(media.Item);
    }
}
