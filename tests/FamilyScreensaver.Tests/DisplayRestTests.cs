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
}
