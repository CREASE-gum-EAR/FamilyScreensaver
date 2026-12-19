using FamilyScreensaver.Core.Input;
using FamilyScreensaver.Core.Layouts;
using FamilyScreensaver.Core.Media;
using Xunit;

namespace FamilyScreensaver.Tests;

public class InteractiveCommandTests
{
    private static readonly DateTime T0 = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    private static InputStateMachine Interactive()
    {
        var machine = new InputStateMachine(TimeSpan.FromSeconds(60));
        machine.OnKey(SaverKey.Space, T0);
        Assert.Equal(SaverMode.Interactive, machine.Mode);
        return machine;
    }

    [Theory]
    [InlineData(SaverKey.Mute, SaverCommand.ToggleMute)]
    [InlineData(SaverKey.FullScreen, SaverCommand.ToggleFullScreen)]
    [InlineData(SaverKey.Enter, SaverCommand.ToggleFullScreen)]
    [InlineData(SaverKey.Favorite, SaverCommand.ToggleFavorite)]
    [InlineData(SaverKey.OnThisDay, SaverCommand.ToggleOnThisDay)]
    [InlineData(SaverKey.Hide, SaverCommand.Hide)]
    [InlineData(SaverKey.KeepAwake, SaverCommand.KeepAwake)]
    [InlineData(SaverKey.Help, SaverCommand.ToggleHelp)]
    [InlineData(SaverKey.Rewind, SaverCommand.Rewind)]
    [InlineData(SaverKey.Forward, SaverCommand.Forward)]
    [InlineData(SaverKey.Location, SaverCommand.CycleLocation)]
    [InlineData(SaverKey.AroundHere, SaverCommand.AroundHere)]
    [InlineData(SaverKey.FlipLocation, SaverCommand.FlipLocation)]
    [InlineData(SaverKey.Settings, SaverCommand.OpenSettings)]
    [InlineData(SaverKey.DisplayStyle, SaverCommand.NextStyle)]
    [InlineData(SaverKey.PlayPause, SaverCommand.PlayPause)]
    [InlineData(SaverKey.Left, SaverCommand.SelectLeft)]
    [InlineData(SaverKey.Right, SaverCommand.SelectRight)]
    [InlineData(SaverKey.Up, SaverCommand.SelectUp)]
    [InlineData(SaverKey.Down, SaverCommand.SelectDown)]
    [InlineData(SaverKey.Other, SaverCommand.None)]
    public void InteractiveKeys_MapToCommands(SaverKey key, SaverCommand expected)
    {
        InputStateMachine machine = Interactive();
        Assert.Equal(expected, machine.OnKey(key, T0.AddSeconds(1)));
        Assert.Equal(SaverMode.Interactive, machine.Mode);
    }

    [Theory]
    [InlineData(SaverKey.Hide)]
    [InlineData(SaverKey.Favorite)]
    [InlineData(SaverKey.Mute)]
    [InlineData(SaverKey.Other)]
    public void InNormalMode_ActionKeysOnlyEnterInteractive(SaverKey key)
    {
        var machine = new InputStateMachine(TimeSpan.FromSeconds(60));
        Assert.Equal(SaverCommand.None, machine.OnKey(key, T0));
        Assert.Equal(SaverMode.Interactive, machine.Mode);
    }

    [Fact]
    public void InNormalMode_ArrowEntersAndSelects()
    {
        var machine = new InputStateMachine(TimeSpan.FromSeconds(60));
        Assert.Equal(SaverCommand.SelectRight, machine.OnKey(SaverKey.Right, T0));
        Assert.Equal(SaverMode.Interactive, machine.Mode);
    }

    [Fact]
    public void Space_LeavesWithoutACommand()
    {
        InputStateMachine machine = Interactive();
        Assert.Equal(SaverCommand.None, machine.OnKey(SaverKey.Space, T0.AddSeconds(1)));
        Assert.Equal(SaverMode.Normal, machine.Mode);
    }

    [Fact]
    public void EscapeTwice_StillExits_AndCommandsStop()
    {
        InputStateMachine machine = Interactive();
        machine.OnKey(SaverKey.Escape, T0.AddSeconds(1));
        machine.OnKey(SaverKey.Escape, T0.AddSeconds(2));
        Assert.True(machine.ExitRequested);
        Assert.Equal(SaverCommand.None, machine.OnKey(SaverKey.Hide, T0.AddSeconds(3)));
    }

    [Fact]
    public void ACommandBetweenEscapes_DisarmsExit()
    {
        InputStateMachine machine = Interactive();
        machine.OnKey(SaverKey.Escape, T0.AddSeconds(1));
        machine.OnKey(SaverKey.Favorite, T0.AddSeconds(1.5));
        machine.OnKey(SaverKey.Escape, T0.AddSeconds(2));
        Assert.False(machine.ExitRequested);
    }

    [Fact]
    public void Hold_PreventsTimeout_ThenTimeoutCountsFromRelease()
    {
        InputStateMachine machine = Interactive();
        machine.HoldInteractive = true;
        machine.Tick(T0.AddMinutes(10));
        Assert.Equal(SaverMode.Interactive, machine.Mode);

        machine.HoldInteractive = false;
        machine.Tick(T0.AddMinutes(10).AddSeconds(59));
        Assert.Equal(SaverMode.Interactive, machine.Mode);
        machine.Tick(T0.AddMinutes(10).AddSeconds(61));
        Assert.Equal(SaverMode.Normal, machine.Mode);
    }

    [Fact]
    public void Commands_ResetTheTimeout()
    {
        InputStateMachine machine = Interactive();
        machine.OnKey(SaverKey.Favorite, T0.AddSeconds(50));
        machine.Tick(T0.AddSeconds(100));
        Assert.Equal(SaverMode.Interactive, machine.Mode);
        machine.Tick(T0.AddSeconds(111));
        Assert.Equal(SaverMode.Normal, machine.Mode);
    }
}

public class SpatialNavigatorTests
{
    // A 3x3 grid of 100x100 cells with 10 px gaps.
    private static List<CellRect> Grid()
    {
        var cells = new List<CellRect>();
        for (int row = 0; row < 3; row++)
            for (int col = 0; col < 3; col++)
                cells.Add(new CellRect(col * 110, row * 110, 100, 100));
        return cells;
    }

    [Theory]
    [InlineData(4, NavDirection.Left, 3)]
    [InlineData(4, NavDirection.Right, 5)]
    [InlineData(4, NavDirection.Up, 1)]
    [InlineData(4, NavDirection.Down, 7)]
    [InlineData(0, NavDirection.Left, -1)]
    [InlineData(0, NavDirection.Up, -1)]
    [InlineData(8, NavDirection.Right, -1)]
    [InlineData(8, NavDirection.Down, -1)]
    public void Grid_MovesToTheNeighbor(int from, NavDirection direction, int expected)
    {
        Assert.Equal(expected, SpatialNavigator.Next(Grid(), from, direction));
    }

    [Fact]
    public void StaggeredRows_PreferTheTileMostInLine()
    {
        // Wall-style rows with different tile widths: from the wide tile in the top row, Down should go
        // to the bottom tile under its center, not the one that starts at the same x.
        var tiles = new List<CellRect>
        {
            new(0, 0, 400, 100),     // 0: top, wide
            new(0, 110, 120, 100),   // 1: bottom left, narrow
            new(130, 110, 140, 100), // 2: bottom middle, under top's center (200)
            new(280, 110, 200, 100), // 3: bottom right
        };
        Assert.Equal(2, SpatialNavigator.Next(tiles, 0, NavDirection.Down));
    }

    [Fact]
    public void BadIndex_ReturnsNone()
    {
        Assert.Equal(-1, SpatialNavigator.Next(Grid(), 42, NavDirection.Left));
        Assert.Equal(-1, SpatialNavigator.Next(new List<CellRect>(), 0, NavDirection.Left));
    }

    [Fact]
    public void Nearest_FindsCenterTile()
    {
        Assert.Equal(4, SpatialNavigator.Nearest(Grid(), 160, 160));
        Assert.Equal(-1, SpatialNavigator.Nearest(new List<CellRect>(), 0, 0));
    }

    [Fact]
    public void EnterFrom_LeftEdgeAtTheSameHeight()
    {
        // Moving right onto this screen: enter at the left column, level with y=250 (bottom row).
        Assert.Equal(6, SpatialNavigator.EnterFrom(Grid(), NavDirection.Right, 320, 320, along: 250));
        // Moving up onto this screen: enter at the bottom row, under x=270 (right column).
        Assert.Equal(8, SpatialNavigator.EnterFrom(Grid(), NavDirection.Up, 320, 320, along: 270));
    }
}

public class KeepAwakeScheduleTests
{
    private static readonly DateTime Now = new(2026, 1, 1, 13, 0, 0);

    [Fact]
    public void FirstPress_IsTwoHours()
    {
        var schedule = new KeepAwakeSchedule();
        Assert.False(schedule.IsActive(Now));
        schedule.Next(Now);
        Assert.Equal(TimeSpan.FromHours(2), schedule.Duration);
        Assert.Equal(Now.AddHours(2), schedule.Until);
        Assert.True(schedule.IsActive(Now.AddHours(1)));
    }

    [Fact]
    public void Presses_CycleThroughChoices_IncludingOff()
    {
        var schedule = new KeepAwakeSchedule();
        var seen = new List<TimeSpan>();
        for (int i = 0; i < KeepAwakeSchedule.Choices.Count + 1; i++)
        {
            schedule.Next(Now);
            seen.Add(schedule.Duration);
        }
        Assert.Equal(KeepAwakeSchedule.Choices.Concat(new[] { KeepAwakeSchedule.Choices[0] }), seen);
        Assert.Contains(TimeSpan.Zero, seen);
    }

    [Fact]
    public void Off_HasNoEndTime()
    {
        var schedule = new KeepAwakeSchedule();
        int offIndex = KeepAwakeSchedule.Choices.ToList().IndexOf(TimeSpan.Zero);
        for (int i = 0; i <= offIndex; i++)
            schedule.Next(Now);
        Assert.Equal(TimeSpan.Zero, schedule.Duration);
        Assert.Null(schedule.Until);
        Assert.False(schedule.IsActive(Now));
    }

    [Fact]
    public void Expire_ClearsOnce_AndNextPressStartsOver()
    {
        var schedule = new KeepAwakeSchedule();
        schedule.Next(Now);
        schedule.Next(Now); // 4 hours
        Assert.False(schedule.Expire(Now.AddHours(3)));
        Assert.True(schedule.Expire(Now.AddHours(4)));
        Assert.False(schedule.Expire(Now.AddHours(5)));
        Assert.False(schedule.IsActive(Now.AddHours(5)));

        schedule.Next(Now.AddHours(5));
        Assert.Equal(TimeSpan.FromHours(2), schedule.Duration);
        Assert.Equal(Now.AddHours(7), schedule.Until);
    }
}

public class VideoSlotsForceStartTests
{
    private sealed class Tile;

    [Fact]
    public void ForceStart_GoesOverTheLimit_AndDelaysTheQueue()
    {
        var slots = new VideoSlots<Tile>(1);
        Tile a = new(), b = new(), c = new();
        slots.Request(a);
        slots.Request(b); // waiting
        slots.ForceStart(c);
        Assert.Equal(2, slots.PlayingCount);

        // One finishing still leaves the limit reached, so b keeps waiting.
        Assert.Null(slots.Finish(a));
        Assert.Same(b, slots.Finish(c));
    }

    [Fact]
    public void ForceStart_OfAWaitingTile_MovesItToPlaying()
    {
        var slots = new VideoSlots<Tile>(1);
        Tile a = new(), b = new();
        slots.Request(a);
        slots.Request(b);
        slots.ForceStart(b);
        Assert.True(slots.IsPlaying(b));
        Assert.Equal(0, slots.WaitingCount);
    }
}

public class FitDecodeWidthTests
{
    private static MediaItem Photo(int width, int height, int orientation = 1) => new()
    {
        Path = @"C:\p.jpg",
        Kind = MediaKind.Photo,
        Width = width,
        Height = height,
        Orientation = orientation,
    };

    [Fact]
    public void LandscapeOnLandscapeScreen_LimitedByWidth()
    {
        // 4000x3000 into 3840x2160: height-limited (2160/3000 = 0.72) → 2880 wide.
        Assert.Equal(2880, DecodeSizing.FitDecodeWidth(Photo(4000, 3000), 3840, 2160));
    }

    [Fact]
    public void SidewaysPhoto_FitsItsUprightShape()
    {
        // Stored 4000x3000, shown 3000x4000 on 1920x1080: shown height 1080 → stored width 1080.
        Assert.Equal(1080, DecodeSizing.FitDecodeWidth(Photo(4000, 3000, orientation: 6), 1920, 1080));
    }

    [Fact]
    public void SmallPhoto_DecodesFullSize()
    {
        Assert.Equal(0, DecodeSizing.FitDecodeWidth(Photo(800, 600), 3840, 2160));
    }
}
