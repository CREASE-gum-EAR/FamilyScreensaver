using FamilyScreensaver.Core.Media;

namespace FamilyScreensaver.Tests;

public sealed class MetadataReaderTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "FamilyScreensaverTests", Guid.NewGuid().ToString("N"));
    private readonly MetadataReader _reader = new();

    public MetadataReaderTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (DirectoryNotFoundException) { }
    }

    private string Write(string name, byte[] bytes)
    {
        string path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    [Fact]
    public void Jpeg_WithExif_ReadsDateGpsOrientationAndSize()
    {
        string path = Write("a.jpg", TestJpeg.Create(4032, 3024, "2014:06:21 14:05:09", orientation: 6,
            gps: (35.5951, -82.5515)));

        MediaMetadata m = _reader.Read(path, MediaKind.Photo);

        Assert.False(m.Error);
        Assert.Equal(new DateTime(2014, 6, 21, 14, 5, 9), m.Taken);
        Assert.Equal(6, m.Orientation);
        Assert.Equal(4032, m.Width);
        Assert.Equal(3024, m.Height);
        Assert.NotNull(m.Latitude);
        Assert.Equal(35.5951, m.Latitude!.Value, 4);
        Assert.Equal(-82.5515, m.Longitude!.Value, 4);
    }

    [Fact]
    public void Jpeg_WithoutExif_ReadsSizeOnly()
    {
        string path = Write("plain.jpg", TestJpeg.Create(800, 600));

        MediaMetadata m = _reader.Read(path, MediaKind.Photo);

        Assert.False(m.Error);
        Assert.Null(m.Taken);
        Assert.Null(m.Latitude);
        Assert.Equal(1, m.Orientation);
        Assert.Equal(800, m.Width);
        Assert.Equal(600, m.Height);
    }

    [Fact]
    public void ZeroGps_IsIgnored()
    {
        string path = Write("nogps.jpg", TestJpeg.Create(10, 10, "2014:06:21 14:05:09", gps: (0, 0)));
        Assert.Null(_reader.Read(path, MediaKind.Photo).Latitude);
    }

    [Theory]
    [InlineData("0000:00:00 00:00:00")]
    [InlineData("1904:01:01 00:00:00")]
    public void ImplausibleDates_AreIgnored(string date)
    {
        string path = Write("baddate.jpg", TestJpeg.Create(10, 10, date));
        Assert.Null(_reader.Read(path, MediaKind.Photo).Taken);
    }

    [Fact]
    public void Garbage_ReportsErrorWithoutThrowing()
    {
        string path = Write("junk.jpg", new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 });
        Assert.True(_reader.Read(path, MediaKind.Photo).Error);
    }

    [Fact]
    public void Wmv_ReturnsEmptyWithoutError()
    {
        string path = Write("clip.wmv", new byte[] { 0x30, 0x26, 0xB2, 0x75 });
        MediaMetadata m = _reader.Read(path, MediaKind.Video);
        Assert.False(m.Error);
        Assert.Null(m.Taken);
    }

    [Theory]
    [InlineData(0, 1, -1, 0, 6)]   // phone portrait (players turn it 90° clockwise), e.g. VID_20170618_135004.mp4
    [InlineData(0, -1, 1, 0, 8)]   // held the other way: 90° counter-clockwise
    [InlineData(-1, 0, 0, -1, 3)]  // upside down
    [InlineData(1, 0, 0, 1, 1)]    // landscape
    public void Mp4_TrackRotation_BecomesTheMatchingOrientation(int a, int b, int c, int d, int expected)
    {
        string path = Write("clip.mp4", TestMp4.Create(1920, 1080, a, b, c, d));
        MediaMetadata m = _reader.Read(path, MediaKind.Video);
        Assert.False(m.Error);
        Assert.Equal(expected, m.Orientation);
    }

    [Fact]
    public void Upgrade_FromVersion1_SwapsSidewaysVideosOnly()
    {
        var video = new MediaItem { Path = @"C:\v.mp4", Kind = MediaKind.Video, Orientation = 8 };
        var photo = new MediaItem { Path = @"C:\p.jpg", Kind = MediaKind.Photo, Orientation = 8 };
        Assert.Equal(6, _reader.Upgrade(video, 1)!.Orientation);
        Assert.Equal(8, _reader.Upgrade(video with { Orientation = 6 }, 1)!.Orientation);
        Assert.Equal(3, _reader.Upgrade(video with { Orientation = 3 }, 1)!.Orientation);
        Assert.Equal(8, _reader.Upgrade(photo, 1)!.Orientation);
        Assert.Null(_reader.Upgrade(video, 0));
    }

    [Fact]
    public void MissingFile_Throws()
    {
        Assert.ThrowsAny<IOException>(() => _reader.Read(Path.Combine(_dir, "nope.jpg"), MediaKind.Photo));
    }
}

public class Iso6709Tests
{
    [Theory]
    [InlineData("+35.5951-082.5515+000.000/", 35.5951, -82.5515)]
    [InlineData("+35.5951-082.5515/", 35.5951, -82.5515)]
    [InlineData("-33.8688+151.2093+012.5/", -33.8688, 151.2093)]
    [InlineData("+48.8584+002.2945", 48.8584, 2.2945)]
    public void Parses(string text, double lat, double lon)
    {
        Assert.True(Iso6709.TryParse(text, out double la, out double lo));
        Assert.Equal(lat, la, 6);
        Assert.Equal(lon, lo, 6);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("hello")]
    [InlineData("+00.0000+000.0000/")]
    [InlineData("+95.0000+000.0000/")]
    public void Rejects(string? text)
    {
        Assert.False(Iso6709.TryParse(text, out _, out _));
    }
}
