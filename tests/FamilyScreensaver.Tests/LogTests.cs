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

    public LogTests()
    {
        Log.FilePath = Path.Combine(_dir, "log.txt");
    }

    public void Dispose()
    {
        Log.FilePath = _previousPath;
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
    public void NoPath_IsNoOp()
    {
        Log.FilePath = null;
        Log.Info("ignored");
        Assert.Equal(string.Empty, Log.ReadTail());
        Assert.True(Log.Clear());
    }
}
