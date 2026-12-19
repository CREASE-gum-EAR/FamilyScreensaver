using FamilyScreensaver.Core.Media;

namespace FamilyScreensaver.Tests;

public class DecodeSizingTests
{
    private static MediaItem Photo(int w, int h, int orientation = 1) =>
        new() { Path = @"C:\p.jpg", Width = w, Height = h, Orientation = orientation };

    [Fact]
    public void Landscape_IntoLandscapeTile_CoversTile()
    {
        // 4032×3024 into 720×540: width-limited → 720 wide (height 540).
        Assert.Equal(720, DecodeSizing.DecodeWidth(Photo(4032, 3024), 720, 540));
    }

    [Fact]
    public void Panorama_IsHeightLimited()
    {
        // 8000×2000 into 720×540: needs height 540 → width 2160.
        Assert.Equal(2160, DecodeSizing.DecodeWidth(Photo(8000, 2000), 720, 540));
    }

    [Fact]
    public void SidewaysPhone_PhotoUsesSwappedTile()
    {
        // Stored 4032×3024 but displayed portrait (orientation 6). Displayed 3024×4032 into 720×540 must be
        // 720 wide displayed → 720 of the stored *height* → scale 720/3024 → stored width 960.
        Assert.Equal(960, DecodeSizing.DecodeWidth(Photo(4032, 3024, orientation: 6), 720, 540));
    }

    [Fact]
    public void SmallImage_DecodesFullSize()
    {
        Assert.Equal(0, DecodeSizing.DecodeWidth(Photo(640, 480), 720, 540));
    }

    [Fact]
    public void UnknownSize_UsesLargerTileSide()
    {
        Assert.Equal(720, DecodeSizing.DecodeWidth(Photo(0, 0), 720, 540));
    }

    [Fact]
    public void ZeroTile_DecodesFullSize()
    {
        Assert.Equal(0, DecodeSizing.DecodeWidth(Photo(4032, 3024), 0, 0));
    }
}
