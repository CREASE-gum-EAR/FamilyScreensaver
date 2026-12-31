using FamilyScreensaver.Core.Media;

namespace FamilyScreensaver.Tests;

public class FolderWatchTests
{
    private const string Server = @"\\server\Pictures";
    private const string Local = @"C:\Photos";

    private static SourceFolder[] Check(bool server, bool local = true) => new[] { new SourceFolder(Server, server), new SourceFolder(Local, local) };

    [Fact]
    public void AFolderIsLost_AfterTwoMissedChecks_AndBackAtTheFirstGoodOne()
    {
        var watch = new FolderWatch(Check(server: true));

        FolderChanges first = watch.Update(Check(server: false));
        Assert.False(first.Any);
        Assert.True(first.CheckAgainSoon);
        Assert.True(watch.Sources[0].Found);

        FolderChanges second = watch.Update(Check(server: false));
        Assert.Equal(new[] { Server }, second.Lost);
        Assert.False(second.CheckAgainSoon);
        Assert.Equal(Check(server: false), watch.Sources);

        FolderChanges still = watch.Update(Check(server: false));
        Assert.False(still.Any || still.CheckAgainSoon);

        FolderChanges back = watch.Update(Check(server: true));
        Assert.Equal(new[] { Server }, back.Back);
        Assert.Empty(back.Recovered);
        Assert.Equal(Check(server: true), watch.Sources);
    }

    [Fact]
    public void OneMissedCheck_IsNotALoss_ButIsReported()
    {
        var watch = new FolderWatch(Check(server: true));
        watch.Update(Check(server: false));

        FolderChanges next = watch.Update(Check(server: true));
        Assert.False(next.Any || next.CheckAgainSoon);
        Assert.Equal(new[] { Server }, next.Recovered);

        // The count starts over.
        Assert.False(watch.Update(Check(server: false)).Any);
    }

    [Fact]
    public void MissingAtStartup_IsBackAtOnce()
    {
        var watch = new FolderWatch(Check(server: false));
        Assert.False(watch.Update(Check(server: false)).Any);
        Assert.Equal(new[] { Server }, watch.Update(Check(server: true)).Back);
    }

    [Fact]
    public void FoldersAreFollowedSeparately()
    {
        var watch = new FolderWatch(Check(server: false));
        watch.Update(Check(server: false, local: false));
        FolderChanges changes = watch.Update(Check(server: true, local: false));
        Assert.Equal(new[] { Server }, changes.Back);
        Assert.Equal(new[] { Local }, changes.Lost);
    }
}
