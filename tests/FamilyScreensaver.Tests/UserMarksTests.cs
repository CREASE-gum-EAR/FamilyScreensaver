using FamilyScreensaver.Core.Settings;

namespace FamilyScreensaver.Tests;

[Collection("Log")]
public sealed class UserMarksTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "FamilyScreensaverTests", Guid.NewGuid().ToString("N"));
    private string MarksPath => Path.Combine(_dir, "marks.json");

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (DirectoryNotFoundException) { }
    }

    [Fact]
    public void SetAndQuery_IsCaseInsensitive_AndBumpsVersion()
    {
        var marks = new UserMarks();
        int v0 = marks.Version;

        marks.SetHidden(@"C:\A.jpg", true);
        marks.SetFavorite(@"C:\B.jpg", true);

        Assert.True(marks.IsHidden(@"c:\a.JPG"));
        Assert.True(marks.IsFavorite(@"C:\b.jpg"));
        Assert.False(marks.IsHidden(@"C:\B.jpg"));
        Assert.Equal(v0 + 2, marks.Version);

        marks.SetHidden(@"C:\A.jpg", true); // no change
        Assert.Equal(v0 + 2, marks.Version);

        marks.SetHidden(@"C:\A.jpg", false);
        Assert.False(marks.IsHidden(@"C:\A.jpg"));
        Assert.Equal(v0 + 3, marks.Version);
    }

    [Fact]
    public void Store_RoundTrips()
    {
        var store = new UserMarksStore(MarksPath);
        var marks = new UserMarks();
        marks.SetHidden(@"C:\x.jpg", true);
        marks.SetFavorite(@"C:\y.jpg", true);
        marks.SetFavorite(@"C:\z.mp4", true);
        store.Save(marks);

        UserMarks loaded = store.Load();
        Assert.Equal(new[] { @"C:\x.jpg" }, loaded.HiddenPaths());
        Assert.Equal(new[] { @"C:\y.jpg", @"C:\z.mp4" }, loaded.FavoritePaths());
    }

    [Fact]
    public void Store_MissingFile_IsEmpty()
    {
        UserMarks marks = new UserMarksStore(MarksPath).Load();
        Assert.Empty(marks.HiddenPaths());
    }

    [Fact]
    public void Store_CorruptFile_IsEmptyAndBackedUp()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(MarksPath, "[[[");

        UserMarks marks = new UserMarksStore(MarksPath).Load();
        Assert.Empty(marks.HiddenPaths());
        Assert.Equal("[[[", File.ReadAllText(MarksPath + ".bad"));
    }
}
