namespace FamilyScreensaver.Core.Media;

/// <summary>
/// Golden-ratio additive recurrence: x(n+1) = frac(x(n) + 1/φ). Successive values land far apart and fill
/// [0, 1) evenly, unlike random numbers, which clump. Mapped onto a date-sorted library this spreads
/// consecutive picks across the years instead of showing several shots from the same afternoon in a row.
/// </summary>
public sealed class LowDiscrepancySequence
{
    private const double InverseGoldenRatio = 0.6180339887498949;

    private double _value;

    /// <param name="start">Starting point in [0, 1); pick it at random so each run differs.</param>
    public LowDiscrepancySequence(double start)
    {
        _value = start - Math.Floor(start);
    }

    /// <summary>Next value in [0, 1).</summary>
    public double Next()
    {
        _value += InverseGoldenRatio;
        if (_value >= 1)
            _value -= 1;
        return _value;
    }
}
