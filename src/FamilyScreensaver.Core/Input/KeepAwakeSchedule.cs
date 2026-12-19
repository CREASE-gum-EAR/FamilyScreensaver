namespace FamilyScreensaver.Core.Input;

/// <summary>
/// The Q key: keep the screen on (overriding Windows' display-off and sleep timers) for a chosen time.
/// Each press moves to the next choice: 2 hours, 4 hours, 8 hours, off, 30 minutes, 1 hour, 2 hours…
/// </summary>
public sealed class KeepAwakeSchedule
{
    /// <summary>The choices in order; <see cref="TimeSpan.Zero"/> means off.</summary>
    public static readonly IReadOnlyList<TimeSpan> Choices = new[]
    {
        TimeSpan.FromHours(2),
        TimeSpan.FromHours(4),
        TimeSpan.FromHours(8),
        TimeSpan.Zero,
        TimeSpan.FromMinutes(30),
        TimeSpan.FromHours(1),
    };

    private int _choice = -1;

    /// <summary>When keeping awake ends, or null when off.</summary>
    public DateTime? Until { get; private set; }

    /// <summary>The duration last chosen (zero when off).</summary>
    public TimeSpan Duration => _choice < 0 ? TimeSpan.Zero : Choices[_choice];

    public bool IsActive(DateTime now) => Until is { } until && now < until;

    /// <summary>
    /// Moves to the next choice, counting from <paramref name="now"/>. A press after the previous
    /// choice ran out starts again from the first choice.
    /// </summary>
    public void Next(DateTime now)
    {
        if (_choice >= 0 && Until is null && Duration != TimeSpan.Zero)
            _choice = -1; // ran out earlier
        _choice = (_choice + 1) % Choices.Count;
        Until = Duration == TimeSpan.Zero ? null : now + Duration;
    }

    /// <summary>Clears the choice once its time is up. Returns true if it just ran out.</summary>
    public bool Expire(DateTime now)
    {
        if (Until is { } until && now >= until)
        {
            Until = null;
            return true;
        }
        return false;
    }
}
