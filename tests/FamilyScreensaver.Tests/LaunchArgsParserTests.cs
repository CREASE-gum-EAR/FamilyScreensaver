using FamilyScreensaver.Core;

namespace FamilyScreensaver.Tests;

public class LaunchArgsParserTests
{
    [Fact]
    public void NoArguments_IsConfig()
    {
        Assert.Equal(new LaunchArgs(LaunchMode.Config, 0), LaunchArgsParser.Parse([]));
    }

    [Theory]
    [InlineData("/s")]
    [InlineData("/S")]
    [InlineData("-s")]
    [InlineData(" /s ")]
    public void ScreensaverFlag(string arg)
    {
        Assert.Equal(new LaunchArgs(LaunchMode.Screensaver, 0), LaunchArgsParser.Parse([arg]));
    }

    [Fact]
    public void Screensaver_IgnoresTrailingHandle()
    {
        Assert.Equal(new LaunchArgs(LaunchMode.Screensaver, 0), LaunchArgsParser.Parse(["/s", "1234"]));
    }

    [Theory]
    [InlineData(new[] { "/c" }, 0)]
    [InlineData(new[] { "/C" }, 0)]
    [InlineData(new[] { "/c:1234" }, 1234)]
    [InlineData(new[] { "/C:1234" }, 1234)]
    [InlineData(new[] { "/c", "1234" }, 1234)]
    [InlineData(new[] { "/c 1234" }, 1234)]
    [InlineData(new[] { "-c:99" }, 99)]
    public void ConfigFlag(string[] args, long hwnd)
    {
        Assert.Equal(new LaunchArgs(LaunchMode.Config, (nint)hwnd), LaunchArgsParser.Parse(args));
    }

    [Theory]
    [InlineData(new[] { "/p", "5678" }, 5678)]
    [InlineData(new[] { "/P", "5678" }, 5678)]
    [InlineData(new[] { "/p:5678" }, 5678)]
    [InlineData(new[] { "/p 5678" }, 5678)]
    [InlineData(new[] { "/p" }, 0)]
    [InlineData(new[] { "/p", "notanumber" }, 0)]
    public void PreviewFlag(string[] args, long hwnd)
    {
        Assert.Equal(new LaunchArgs(LaunchMode.Preview, (nint)hwnd), LaunchArgsParser.Parse(args));
    }

    [Theory]
    [InlineData("hello")]
    [InlineData("/")]
    [InlineData("/x")]
    [InlineData("")]
    public void UnknownArguments_FallBackToConfig(string arg)
    {
        Assert.Equal(LaunchMode.Config, LaunchArgsParser.Parse([arg]).Mode);
    }

    [Fact]
    public void HasWindowHandle()
    {
        Assert.True(LaunchArgsParser.Parse(["/c:5"]).HasWindowHandle);
        Assert.False(LaunchArgsParser.Parse(["/c"]).HasWindowHandle);
    }
}
