using FamilyScreensaver.Core.Media;

namespace FamilyScreensaver.Tests;

public class MediaTypesTests
{
    [Theory]
    [InlineData("a.jpg", MediaKind.Photo)]
    [InlineData("a.JPEG", MediaKind.Photo)]
    [InlineData("a.png", MediaKind.Photo)]
    [InlineData("a.heic", MediaKind.Photo)]
    [InlineData("a.webp", MediaKind.Photo)]
    [InlineData("a.bmp", MediaKind.Photo)]
    [InlineData("a.gif", MediaKind.Photo)]
    [InlineData("scan.tif", MediaKind.Photo)]
    [InlineData("scan.TIFF", MediaKind.Photo)]
    [InlineData("a.mp4", MediaKind.Video)]
    [InlineData("a.mov", MediaKind.Video)]
    [InlineData("a.m4v", MediaKind.Video)]
    [InlineData("a.wmv", MediaKind.Video)]
    [InlineData("a.avi", MediaKind.Video)]
    [InlineData("2012-02-03 18.06.38.3gp", MediaKind.Video)]
    public void Supported(string name, MediaKind kind)
    {
        Assert.Equal(kind, MediaTypes.GetKind(name));
    }

    [Theory]
    [InlineData("raw.dng")]
    [InlineData("VTS_01_1.VOB")]
    [InlineData("Thumbs.db")]
    [InlineData("photo.jpg.tmp")]
    [InlineData("noextension")]
    public void Unsupported(string name)
    {
        Assert.Null(MediaTypes.GetKind(name));
    }
}
