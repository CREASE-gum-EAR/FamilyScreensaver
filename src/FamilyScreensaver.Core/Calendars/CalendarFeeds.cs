using System.Security.Cryptography;
using System.Text;
using FamilyScreensaver.Core.Diagnostics;
using FamilyScreensaver.Core.Settings;

namespace FamilyScreensaver.Core.Calendars;

/// <summary>How up to date one calendar is. <see cref="Problem"/>: why the last refresh failed, if it did.</summary>
public sealed record CalendarStatus(string Name, DateTime? Updated, string? Problem);

/// <summary>Every calendar's events by start time, and how each calendar is doing. Never changed once made.</summary>
public sealed record CalendarSnapshot(IReadOnlyList<CalendarItem> Items, IReadOnlyList<CalendarStatus> Calendars)
{
    public static readonly CalendarSnapshot Empty = new(Array.Empty<CalendarItem>(), Array.Empty<CalendarStatus>());
}

/// <summary>
/// The user's calendars. Each one's last good copy is kept on disk, so the calendar still shows (saying how old
/// it is) when the internet is down.
/// </summary>
public sealed class CalendarFeeds
{
    /// <summary>How far back and ahead of today events are worked out, and so how far the calendar scrolls.</summary>
    public const int MonthsBack = 12, MonthsAhead = 24;

    private readonly IReadOnlyList<CalendarSource> _sources;
    private readonly string _folder;
    private readonly Func<string, CancellationToken, Task<string>> _download;
    private readonly Func<DateTime> _clock;
    private readonly string?[] _problems;
    private readonly List<CalendarItem>[] _items;
    private readonly DateTime?[] _updated;

    public CalendarFeeds(IReadOnlyList<CalendarSource> sources, string folder,
        Func<string, CancellationToken, Task<string>>? download = null, Func<DateTime>? clock = null)
    {
        _sources = sources;
        _folder = folder;
        _download = download ?? CalendarDownload.GetAsync;
        _clock = clock ?? (() => DateTime.Now);
        _problems = new string?[sources.Count];
        _items = sources.Select(_ => new List<CalendarItem>()).ToArray();
        _updated = new DateTime?[sources.Count];
    }

    private CalendarSnapshot _snapshot = CalendarSnapshot.Empty;

    public CalendarSnapshot Snapshot => Volatile.Read(ref _snapshot);

    /// <summary>Raised (on a background thread) when <see cref="Snapshot"/> is replaced.</summary>
    public event EventHandler? Changed;

    /// <summary>Loads the saved copies, and deletes those of calendars that were removed.</summary>
    public void LoadSaved()
    {
        try
        {
            if (Directory.Exists(_folder))
            {
                var wanted = _sources.Select(s => SavedCopy(s.Link)).ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (string file in Directory.GetFiles(_folder, "*.ics").Where(f => !wanted.Contains(f)))
                    File.Delete(file);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Couldn't tidy the saved calendars ({ex.GetType().Name}).");
        }

        for (int i = 0; i < _sources.Count; i++)
        {
            string file = SavedCopy(_sources[i].Link);
            try
            {
                if (!File.Exists(file))
                    continue;
                _items[i] = Read(File.ReadAllText(file), _sources[i]);
                _updated[i] = File.GetLastWriteTime(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
            {
                Log.Warn($"Couldn't read the saved copy of calendar '{_sources[i].Name}' ({ex.GetType().Name}).");
            }
        }
        Publish();
    }

    /// <summary>Fetches every calendar. One that fails keeps the events it had.</summary>
    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        await Task.WhenAll(_sources.Select((source, i) => RefreshAsync(i, source, cancellationToken))).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        Publish();
    }

    private async Task RefreshAsync(int i, CalendarSource source, CancellationToken cancellationToken)
    {
        string? problem = null;
        try
        {
            string text = await _download(source.Link, cancellationToken).ConfigureAwait(false);
            _items[i] = Read(text, source);
            _updated[i] = _clock();
            Save(source, text);
        }
        catch (Exception ex) when (ex is CalendarException or FormatException)
        {
            problem = ex.Message;
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            problem = "It couldn't be read.";
            Log.Warn($"Calendar '{source.Name}' failed: {ex.GetType().Name}."); // the message could contain the link
        }

        if (problem != _problems[i])
        {
            if (problem is not null)
                Log.Warn($"Calendar '{source.Name}': {problem}");
            else
                Log.Info($"Calendar '{source.Name}' is updating again.");
        }
        _problems[i] = problem;
    }

    private List<CalendarItem> Read(string text, CalendarSource source)
    {
        DateTime today = _clock().Date;
        return CalendarReader.Read(text, source, today.AddMonths(-MonthsBack), today.AddMonths(MonthsAhead));
    }

    private void Save(CalendarSource source, string text)
    {
        try
        {
            Directory.CreateDirectory(_folder);
            string file = SavedCopy(source.Link), temp = file + ".tmp";
            File.WriteAllText(temp, text);
            File.Move(temp, file, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Couldn't save a copy of calendar '{source.Name}' ({ex.GetType().Name}).");
        }
    }

    /// <summary>Named after a hash, so the file name doesn't give the link away.</summary>
    private string SavedCopy(string link) =>
        Path.Combine(_folder, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(link)))[..24] + ".ics");

    private void Publish()
    {
        Volatile.Write(ref _snapshot, new CalendarSnapshot(
            _items.SelectMany((list, order) => list.Select(i => i with { Order = order })).OrderBy(i => i.Start).ThenBy(i => i.Order).ThenByDescending(i => i.End).ToArray(),
            _sources.Select((s, i) => new CalendarStatus(s.Name, _updated[i], _problems[i])).ToArray()));
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
