namespace FamilyScreensaver.Core.Media;

/// <summary>
/// Decides which video tiles may play: at most <see cref="MaxPlaying"/> at once, shared by every
/// monitor. Tiles that ask while all slots are taken wait in line (first come, first served) and start
/// when a slot frees up, unless they leave the screen first. Not thread-safe; use from the UI thread.
/// </summary>
public sealed class VideoSlots<T> where T : class
{
    private readonly HashSet<T> _playing = new(ReferenceEqualityComparer.Instance);
    private readonly LinkedList<T> _waiting = new();

    /// <param name="maxPlaying">How many may play at once; negative for no limit.</param>
    public VideoSlots(int maxPlaying)
    {
        MaxPlaying = maxPlaying < 0 ? int.MaxValue : maxPlaying; // negative = no limit
    }

    public int MaxPlaying { get; }

    public int PlayingCount => _playing.Count;

    public int WaitingCount => _waiting.Count;

    public bool IsPlaying(T tile) => _playing.Contains(tile);

    /// <summary>
    /// Asks to play <paramref name="tile"/>. Returns true if it may start now; otherwise it waits and
    /// will be returned by a later <see cref="Finish"/>.
    /// </summary>
    public bool Request(T tile)
    {
        if (_playing.Contains(tile))
            return true;
        if (_waiting.Contains(tile))
            return false;

        if (_playing.Count < MaxPlaying)
        {
            _playing.Add(tile);
            return true;
        }

        _waiting.AddLast(tile);
        return false;
    }

    /// <summary>
    /// Starts <paramref name="tile"/> now even if every slot is taken (the user asked for it). It counts
    /// as playing, so no waiting tile starts until enough others finish.
    /// </summary>
    public void ForceStart(T tile)
    {
        _waiting.Remove(tile);
        _playing.Add(tile);
    }

    /// <summary>
    /// <paramref name="tile"/> stopped playing, or left the screen (whether playing or waiting).
    /// Returns the waiting tile that should start now, if any.
    /// </summary>
    public T? Finish(T tile)
    {
        if (_waiting.Remove(tile))
            return null;
        if (!_playing.Remove(tile))
            return null;
        return PromoteNext();
    }

    /// <summary>Forgets every tile.</summary>
    public void Clear()
    {
        _playing.Clear();
        _waiting.Clear();
    }

    private T? PromoteNext()
    {
        if (_waiting.First is not { } first || _playing.Count >= MaxPlaying)
            return null;
        _waiting.RemoveFirst();
        _playing.Add(first.Value);
        return first.Value;
    }
}
