using FamilyScreensaver.Core.Diagnostics;

namespace FamilyScreensaver.Tests;

[CollectionDefinition("Log", DisableParallelization = true)]
public sealed class LogCollection
{
}

/// <summary>Log is static, so these tests share a collection with others that may write to it.</summary>
[Collection("Log")]
public sealed class LogTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "FamilyScreensaverTests", Guid.NewGuid().ToString("N"));
    private readonly string? _previousPath = Log.FilePath;
    private readonly long _previousMaxBytes = Log.MaxFileBytes;

    public LogTests()
    {
        Log.FilePath = Path.Combine(_dir, "log.txt");
    }

    public void Dispose()
    {
        Log.FilePath = _previousPath;
        Log.MaxFileBytes = _previousMaxBytes;
        try { Directory.Delete(_dir, recursive: true); } catch (DirectoryNotFoundException) { }
    }

    [Fact]
    public void WriteReadClear()
    {
        Assert.Equal(string.Empty, Log.ReadTail());

        Log.Info("hello");
        Log.Error("broken", new InvalidOperationException("boom"));
        string text = Log.ReadTail();
        Assert.Contains("[INFO] hello", text);
        Assert.Contains("[ERROR] broken", text);
        Assert.Contains("boom", text);

        Assert.True(Log.Clear());
        Assert.Equal(string.Empty, Log.ReadTail());
    }

    [Fact]
    public void ReadTail_ReturnsOnlyTheEnd()
    {
        Log.Info(new string('a', 500));
        Log.Info("last line");
        string tail = Log.ReadTail(maxChars: 50);
        Assert.Equal(50, tail.Length);
        Assert.Contains("last line", tail);
    }

    [Fact]
    public void Rotate_MovesLargeFileToOld_AndClearRemovesIt()
    {
        Log.MaxFileBytes = 120;
        Log.Info(new string('x', 200));
        Log.Info("after rotate");

        string backup = Log.FilePath + ".old";
        Assert.True(File.Exists(backup));
        Assert.Contains("after rotate", Log.ReadTail());
        Assert.DoesNotContain(new string('x', 50), Log.ReadTail());

        Assert.True(Log.Clear());
        Assert.False(File.Exists(backup));
    }

    [Fact]
    public void NoPath_IsNoOp()
    {
        Log.FilePath = null;
        Log.Info("ignored");
        Assert.Equal(string.Empty, Log.ReadTail());
        Assert.True(Log.Clear());
    }
}
