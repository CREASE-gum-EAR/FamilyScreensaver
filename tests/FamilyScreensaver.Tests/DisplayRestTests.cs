using FamilyScreensaver.Core.Input;
using Xunit;

namespace FamilyScreensaver.Tests;

public class DisplayRestTests
{
    private static readonly TimeSpan Min = TimeSpan.FromMinutes(1);

    [Fact]
    public void Timeout_IsTheShorterOfTheSetOnes()
    {
        Assert.Equal(10 * Min, DisplayRest.Timeout(10 * Min, 30 * Min));
        Assert.Equal(5 * Min, DisplayRest.Timeout(10 * Min, 5 * Min));   // sleeps before the display goes off
        Assert.Equal(10 * Min, DisplayRest.Timeout(10 * Min, null));     // sleep: never
        Assert.Equal(30 * Min, DisplayRest.Timeout(TimeSpan.Zero, 30 * Min));
        Assert.Null(DisplayRest.Timeout(null, null));                    // both never: never rest
    }

    [Fact]
    public void Rests_OnlyWhenIdlePastTheTimeout_AndNobodyIsUsingIt()
    {
        TimeSpan? timeout = 10 * Min;
        Assert.False(DisplayRest.ShouldRest(9 * Min, timeout, interactive: false, keepAwake: false));
        Assert.True(DisplayRest.ShouldRest(10 * Min, timeout, interactive: false, keepAwake: false));
        Assert.False(DisplayRest.ShouldRest(60 * Min, timeout, interactive: true, keepAwake: false));
        Assert.False(DisplayRest.ShouldRest(60 * Min, timeout, interactive: false, keepAwake: true)); // Q
        Assert.False(DisplayRest.ShouldRest(60 * Min, null, interactive: false, keepAwake: false));   // "never"
    }

    [Fact]
    public void TurnsTheDisplayOff_OnlyAtItsOwnTimeout_WhenNothingNeedsIt()
    {
        TimeSpan? displayOff = 10 * Min;
        Assert.True(DisplayRest.ShouldTurnDisplayOff(10 * Min, displayOff, interactive: false, keepAwake: false, displayRequested: false));
        Assert.False(DisplayRest.ShouldTurnDisplayOff(9 * Min, displayOff, interactive: false, keepAwake: false, displayRequested: false));
        Assert.False(DisplayRest.ShouldTurnDisplayOff(60 * Min, displayOff, interactive: false, keepAwake: false, displayRequested: true)); // a video call
        Assert.False(DisplayRest.ShouldTurnDisplayOff(60 * Min, displayOff, interactive: true, keepAwake: false, displayRequested: false));
        Assert.False(DisplayRest.ShouldTurnDisplayOff(60 * Min, displayOff, interactive: false, keepAwake: true, displayRequested: false)); // Q
        Assert.False(DisplayRest.ShouldTurnDisplayOff(60 * Min, null, interactive: false, keepAwake: false, displayRequested: false)); // "never"
    }
}
