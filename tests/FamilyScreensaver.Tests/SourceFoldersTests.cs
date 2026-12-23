using FamilyScreensaver.Core.Media;

namespace FamilyScreensaver.Tests;

public class SourceFoldersTests
{
    private static readonly TimeSpan Long = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task ReportsEachFolder_InTheOrderGiven()
    {
        IReadOnlyList<SourceFolder> result = await SourceFolders.CheckAsync(
            new[] { @"C:\Photos", @"\\server\Pictures", @"D:\More" }, Long, f => !f.StartsWith(@"\\", StringComparison.Ordinal));

        Assert.Equal(new[]
        {
            new SourceFolder(@"C:\Photos", true),
            new SourceFolder(@"\\server\Pictures", false),
            new SourceFolder(@"D:\More", true),
        }, result);
    }

    [Fact]
    public async Task AFolderThatDoesNotAnswerInTime_CountsAsNotFound()
    {
        using var release = new ManualResetEventSlim();
        IReadOnlyList<SourceFolder> result = await SourceFolders.CheckAsync(
            new[] { "slow", "fast" }, TimeSpan.FromSeconds(1), f =>
            {
                if (f == "slow")
                    release.Wait(Long);
                return true;
            });
        release.Set();

        Assert.False(result[0].Found);
        Assert.True(result[1].Found);
    }

    [Fact]
    public async Task ACheckThatFails_CountsAsNotFound()
    {
        IReadOnlyList<SourceFolder> result = await SourceFolders.CheckAsync(
            new[] { "bad" }, Long, _ => throw new UnauthorizedAccessException());
        Assert.False(Assert.Single(result).Found);
    }

    [Fact]
    public async Task NoFolders_IsAnEmptyList() =>
        Assert.Empty(await SourceFolders.CheckAsync(Array.Empty<string>(), Long));
}
