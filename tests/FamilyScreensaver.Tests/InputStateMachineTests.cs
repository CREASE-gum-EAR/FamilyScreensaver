using FamilyScreensaver.Core.Input;

namespace FamilyScreensaver.Tests;

public class InputStateMachineTests
{
    private static readonly DateTime T0 = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    private static InputStateMachine Create() => new(
        Timeout,
        escapeWindow: TimeSpan.FromSeconds(3),
        exitHintDuration: TimeSpan.FromSeconds(4),
        moveThreshold: 10);

    private static DateTime At(double seconds) => T0.AddSeconds(seconds);

    [Fact]
    public void StartsNormal_NoHints()
    {
        var sm = Create();
        Assert.Equal(SaverMode.Normal, sm.Mode);
        Assert.False(sm.ExitRequested);
        Assert.False(sm.IsExitHintVisible);
        Assert.False(sm.IsEscapeArmed);
    }

    [Fact]
    public void FirstMouseMove_IsIgnoredEvenIfFar()
    {
        var sm = Create();
        sm.OnMouseMove(5000, 5000, At(0));
        Assert.Equal(SaverMode.Normal, sm.Mode);
    }

    [Fact]
    public void SmallMovement_StaysNormal()
    {
        var sm = Create();
        sm.OnMouseMove(100, 100, At(0));
        sm.OnMouseMove(106, 107, At(1)); // distance ≈ 9.2
        Assert.Equal(SaverMode.Normal, sm.Mode);
    }

    [Fact]
    public void MovementBeyondThreshold_EntersInteractiveAndShowsExitHint()
    {
        var sm = Create();
        sm.OnMouseMove(100, 100, At(0));
        sm.OnMouseMove(108, 108, At(1)); // distance ≈ 11.3
        Assert.Equal(SaverMode.Interactive, sm.Mode);
        Assert.True(sm.IsExitHintVisible);
        Assert.False(sm.ExitRequested);
    }

    [Fact]
    public void ThresholdIsMeasuredFromInitialPosition_NotLastPosition()
    {
        var sm = Create();
        sm.OnMouseMove(0, 0, At(0));
        for (int x = 1; x <= 10; x++)
            sm.OnMouseMove(x, 0, At(x * 0.1));
        Assert.Equal(SaverMode.Normal, sm.Mode);

        sm.OnMouseMove(11, 0, At(2));
        Assert.Equal(SaverMode.Interactive, sm.Mode);
    }

    [Theory]
    [InlineData(SaverKey.Other)]
    [InlineData(SaverKey.Space)]
    public void Key_EntersInteractiveWithExitHint(SaverKey key)
    {
        var sm = Create();
        sm.OnKey(key, At(0));
        Assert.Equal(SaverMode.Interactive, sm.Mode);
        Assert.True(sm.IsExitHintVisible);
        Assert.False(sm.ExitRequested);
    }

    [Fact]
    public void MouseButton_EntersInteractive()
    {
        var sm = Create();
        sm.OnMouseButton(At(0));
        Assert.Equal(SaverMode.Interactive, sm.Mode);
        Assert.False(sm.ExitRequested);
    }

    [Fact]
    public void Space_InInteractive_ReturnsToNormal()
    {
        var sm = Create();
        sm.OnKey(SaverKey.Space, At(0));
        sm.OnKey(SaverKey.Space, At(1));
        Assert.Equal(SaverMode.Normal, sm.Mode);
    }

    [Fact]
    public void SingleEscape_ArmsButDoesNotExit()
    {
        var sm = Create();
        sm.OnKey(SaverKey.Escape, At(0));
        Assert.False(sm.ExitRequested);
        Assert.True(sm.IsEscapeArmed);
        Assert.True(sm.IsExitHintVisible);
    }

    [Fact]
    public void DoubleEscape_Exits()
    {
        var sm = Create();
        sm.OnKey(SaverKey.Escape, At(0));
        sm.OnKey(SaverKey.Escape, At(0.5));
        Assert.True(sm.ExitRequested);
    }

    [Fact]
    public void DoubleEscape_ExitsFromInteractiveToo()
    {
        var sm = Create();
        sm.OnKey(SaverKey.Space, At(0));
        sm.OnKey(SaverKey.Escape, At(1));
        sm.OnKey(SaverKey.Escape, At(1.2));
        Assert.True(sm.ExitRequested);
    }

    [Fact]
    public void SlowSecondEscape_DoesNotExit_ButReArms()
    {
        var sm = Create();
        sm.OnKey(SaverKey.Escape, At(0));
        sm.OnKey(SaverKey.Escape, At(3.5));
        Assert.False(sm.ExitRequested);
        Assert.True(sm.IsEscapeArmed);

        sm.OnKey(SaverKey.Escape, At(4));
        Assert.True(sm.ExitRequested);
    }

    [Fact]
    public void EscapeArm_ExpiresOnTick()
    {
        var sm = Create();
        sm.OnKey(SaverKey.Escape, At(0));
        sm.Tick(At(3.1));
        Assert.False(sm.IsEscapeArmed);
    }

    [Fact]
    public void OtherKeyBetweenEscapes_Disarms()
    {
        var sm = Create();
        sm.OnKey(SaverKey.Escape, At(0));
        sm.OnKey(SaverKey.Other, At(0.2));
        sm.OnKey(SaverKey.Escape, At(0.4));
        Assert.False(sm.ExitRequested);
        Assert.True(sm.IsEscapeArmed);
    }

    [Fact]
    public void InputAfterExit_IsIgnored()
    {
        var sm = Create();
        sm.OnKey(SaverKey.Escape, At(0));
        sm.OnKey(SaverKey.Escape, At(0.1));
        sm.OnKey(SaverKey.Space, At(0.2));
        sm.OnMouseButton(At(0.3));
        sm.Tick(At(100));
        Assert.True(sm.ExitRequested);
        Assert.Equal(SaverMode.Normal, sm.Mode);
    }

    [Fact]
    public void ExitHint_HidesAfterDuration()
    {
        var sm = Create();
        sm.OnKey(SaverKey.Other, At(0));
        sm.Tick(At(3.9));
        Assert.True(sm.IsExitHintVisible);
        sm.Tick(At(4.1));
        Assert.False(sm.IsExitHintVisible);
    }

    [Fact]
    public void Interactive_TimesOutToNormal()
    {
        var sm = Create();
        sm.OnKey(SaverKey.Other, At(0));
        sm.Tick(At(59));
        Assert.Equal(SaverMode.Interactive, sm.Mode);
        sm.Tick(At(60));
        Assert.Equal(SaverMode.Normal, sm.Mode);
    }

    [Fact]
    public void InputInInteractive_ResetsTimeout()
    {
        var sm = Create();
        sm.OnMouseMove(0, 0, At(0));
        sm.OnKey(SaverKey.Other, At(0));
        sm.OnMouseMove(1, 1, At(50));
        sm.Tick(At(100));
        Assert.Equal(SaverMode.Interactive, sm.Mode);
        sm.Tick(At(110));
        Assert.Equal(SaverMode.Normal, sm.Mode);
    }

    [Fact]
    public void AfterLeavingInteractive_NextMoveIsIgnoredAgain()
    {
        var sm = Create();
        sm.OnMouseMove(0, 0, At(0));
        sm.OnMouseMove(50, 50, At(1));
        Assert.Equal(SaverMode.Interactive, sm.Mode);

        sm.OnKey(SaverKey.Space, At(2));
        Assert.Equal(SaverMode.Normal, sm.Mode);

        sm.OnMouseMove(500, 500, At(3)); // new origin
        Assert.Equal(SaverMode.Normal, sm.Mode);
        sm.OnMouseMove(505, 505, At(4));
        Assert.Equal(SaverMode.Normal, sm.Mode);
        sm.OnMouseMove(520, 520, At(5));
        Assert.Equal(SaverMode.Interactive, sm.Mode);
    }

    [Fact]
    public void SettlingPeriod_IgnoresMovementAndUsesLastPositionAsOrigin()
    {
        var sm = Create();
        sm.IgnoreMouseMovementUntil(At(1));
        sm.OnMouseMove(0, 0, At(0));
        sm.OnMouseMove(800, 600, At(0.5)); // window moved under the cursor
        Assert.Equal(SaverMode.Normal, sm.Mode);

        sm.OnMouseMove(805, 605, At(2)); // small real movement from the settled position
        Assert.Equal(SaverMode.Normal, sm.Mode);
        sm.OnMouseMove(830, 600, At(3));
        Assert.Equal(SaverMode.Interactive, sm.Mode);
    }

    [Fact]
    public void SettlingPeriod_StillHonoursKeys()
    {
        var sm = Create();
        sm.IgnoreMouseMovementUntil(At(1));
        sm.OnKey(SaverKey.Other, At(0.2));
        Assert.Equal(SaverMode.Interactive, sm.Mode);
    }

    [Fact]
    public void InvalidArguments_Throw()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new InputStateMachine(TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => new InputStateMachine(Timeout, moveThreshold: -1));
    }

    [Fact]
    public void K_ShowsTheCalendar_OnTheFirstPress()
    {
        var input = new InputStateMachine(TimeSpan.FromSeconds(5));
        var now = new DateTime(2027, 1, 6, 12, 0, 0);
        Assert.Equal(SaverCommand.ToggleCalendar, input.OnKey(SaverKey.Calendar, now));
        Assert.Equal(SaverMode.Interactive, input.Mode);
        Assert.Equal(SaverCommand.ToggleCalendar, input.OnKey(SaverKey.Calendar, now.AddSeconds(1)));
    }
}
