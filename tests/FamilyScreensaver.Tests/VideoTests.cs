using FamilyScreensaver.Core.Settings;
using FamilyScreensaver.Core.Media;
using Xunit;

namespace FamilyScreensaver.Tests;

public class VideoSlotsTests
{
    private sealed class Tile(string name)
    {
        public override string ToString() => name;
    }

    [Fact]
    public void GrantsUpToTheLimit_ThenQueues()
    {
        var slots = new VideoSlots<Tile>(2);
        Tile a = new("a"), b = new("b"), c = new("c");

        Assert.True(slots.Request(a));
        Assert.True(slots.Request(b));
        Assert.False(slots.Request(c));
        Assert.Equal(2, slots.PlayingCount);
        Assert.Equal(1, slots.WaitingCount);
    }

    [Fact]
    public void FinishingAPlayer_StartsTheLongestWaiting()
    {
        var slots = new VideoSlots<Tile>(1);
        Tile a = new("a"), b = new("b"), c = new("c");
        slots.Request(a);
        slots.Request(b);
        slots.Request(c);

        Assert.Same(b, slots.Finish(a));
        Assert.True(slots.IsPlaying(b));
        Assert.Same(c, slots.Finish(b));
        Assert.Null(slots.Finish(c));
        Assert.Equal(0, slots.PlayingCount);
    }

    [Fact]
    public void WaitingTileThatLeaves_IsForgottenAndFreesNothing()
    {
        var slots = new VideoSlots<Tile>(1);
        Tile a = new("a"), b = new("b"), c = new("c");
        slots.Request(a);
        slots.Request(b);
        slots.Request(c);

        Assert.Null(slots.Finish(b)); // b scrolled away while waiting
        Assert.True(slots.IsPlaying(a));
        Assert.Same(c, slots.Finish(a));
    }

    [Fact]
    public void FinishingTwice_OrUnknownTile_IsHarmless()
    {
        var slots = new VideoSlots<Tile>(1);
        Tile a = new("a"), b = new("b");
        slots.Request(a);

        Assert.Null(slots.Finish(a));
        Assert.Null(slots.Finish(a));
        Assert.Null(slots.Finish(b));
        Assert.True(slots.Request(b));
    }

    [Fact]
    public void RequestingAgain_DoesNotDuplicate()
    {
        var slots = new VideoSlots<Tile>(1);
        Tile a = new("a"), b = new("b");
        Assert.True(slots.Request(a));
        Assert.True(slots.Request(a));
        Assert.False(slots.Request(b));
        Assert.False(slots.Request(b));
        Assert.Equal(1, slots.PlayingCount);
        Assert.Equal(1, slots.WaitingCount);
    }

    [Fact]
    public void ZeroLimit_NeverPlays()
    {
        var slots = new VideoSlots<Tile>(0);
        Assert.False(slots.Request(new Tile("a")));
        Assert.Equal(0, slots.PlayingCount);
    }

    [Fact]
    public void NoLimit_PlaysEveryTile()
    {
        var slots = new VideoSlots<Tile>(SettingLimits.NoVideoLimit);
        for (int i = 0; i < 50; i++)
            Assert.True(slots.Request(new Tile($"v{i}")));
        Assert.Equal(50, slots.PlayingCount);
        Assert.Equal(0, slots.WaitingCount);
    }

    [Fact]
    public void Clear_ForgetsEverything()
    {
        var slots = new VideoSlots<Tile>(1);
        Tile a = new("a"), b = new("b");
        slots.Request(a);
        slots.Request(b);
        slots.Clear();
        Assert.Equal(0, slots.PlayingCount);
        Assert.Equal(0, slots.WaitingCount);
        Assert.True(slots.Request(b));
    }
}

public class PosterBoxTests
{
    private static MediaItem Video(int width, int height, int orientation = 1) => new()
    {
        Path = @"C:\v.mp4",
        Kind = MediaKind.Video,
        Width = width,
        Height = height,
        Orientation = orientation,
    };

    [Fact]
    public void LandscapeVideo_InWideTile_BoxIsTileWidth()
    {
        // 16:9 into a 640x300 tile: width-limited fit is 640x360, which covers 300.
        Assert.Equal(640, DecodeSizing.PosterBox(Video(1920, 1080), 640, 300));
    }

    [Fact]
    public void LandscapeVideo_SizedByHeight_BoxCoversHeight()
    {
        // The wall asks by height (width 1): a 400-high tile needs a 711x400 frame.
        Assert.Equal(712, DecodeSizing.PosterBox(Video(1920, 1080), 1, 400));
    }

    [Fact]
    public void SidewaysPhoneVideo_UsesDisplayShape()
    {
        // Stored 1920x1080 rotated 90°: shown portrait 1080x1920. A 400x400 tile needs 400x711.
        Assert.Equal(712, DecodeSizing.PosterBox(Video(1920, 1080, orientation: 6), 400, 400));
    }

    [Fact]
    public void UnknownSize_AssumesWideVideo()
    {
        Assert.Equal(400 * 16 / 9, DecodeSizing.PosterBox(Video(0, 0), 400, 300));
    }

    [Fact]
    public void HugeTiles_AreCapped()
    {
        Assert.Equal(DecodeSizing.MaxPosterBox, DecodeSizing.PosterBox(Video(1920, 1080), 3000, 3000));
    }
}
