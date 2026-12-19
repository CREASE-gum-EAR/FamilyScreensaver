using FamilyScreensaver.Core.Media;

namespace FamilyScreensaver.Tests;

public class FolderBrowserTests
{
    private static MediaItem Item(string path, int day) => new()
    {
        Path = path,
        Taken = new DateTime(2017, 6, 1).AddDays(day),
        TakenFromMetadata = true,
    };

    private static readonly MediaItem A = Item(@"\\server\Pictures\Camera Roll\IMG_3.jpg", 3);
    private static readonly MediaItem B = Item(@"\\server\Pictures\Camera Roll\VID_1.mp4", 1) with { Kind = MediaKind.Video };
    private static readonly MediaItem C = Item(@"\\server\Pictures\Camera Roll\IMG_2.jpg", 2);
    private static readonly MediaItem Other = Item(@"\\server\Pictures\2017\IMG_0.jpg", 0);
    private static readonly MediaItem Sub = Item(@"\\server\Pictures\Camera Roll\Old\IMG_9.jpg", 9);
    private static readonly MediaItem[] Library = { A, B, C, Other, Sub };

    [Fact]
    public void StepsThroughTheFolder_InDateOrder_IgnoringOtherFoldersAndSubfolders()
    {
        FolderBrowser folder = FolderBrowser.For(C, Library, _ => false);

        Assert.Equal(3, folder.Count);
        Assert.Equal(2, folder.PositionOf(C));
        Assert.Equal(B, folder.Step(C, -1));
        Assert.Equal(A, folder.Step(C, +1));
        Assert.Null(folder.Step(B, -1)); // earliest
        Assert.Null(folder.Step(A, +1)); // latest
        Assert.False(folder.Contains(Other));
        Assert.False(folder.Contains(Sub));
    }

    [Fact]
    public void SameDate_FallsBackToFileName()
    {
        MediaItem x = Item(@"C:\p\IMG_20170618_135004.jpg", 5), y = Item(@"C:\p\IMG_20170618_135001.jpg", 5);
        FolderBrowser folder = FolderBrowser.For(x, new[] { x, y }, _ => false);
        Assert.Equal(x, folder.Step(y, +1));
    }

    [Fact]
    public void HiddenItems_AreSkipped_ButNotTheOneBeingShown()
    {
        FolderBrowser folder = FolderBrowser.For(A, Library, path => path == C.Path || path == A.Path);
        Assert.Equal(2, folder.Count);       // B and A; C is hidden
        Assert.Equal(B, folder.Step(A, -1));
    }

    [Fact]
    public void FolderPathCase_DoesNotMatter()
    {
        MediaItem upper = A with { Path = @"\\SERVER\Pictures\CAMERA ROLL\IMG_3.jpg" };
        FolderBrowser folder = FolderBrowser.For(upper, Library, _ => false);
        Assert.Equal(3, folder.Count);
        Assert.True(folder.Contains(B));
    }

    [Fact]
    public void ItemNotInTheIndex_IsStillIncluded()
    {
        MediaItem fresh = Item(@"\\server\Pictures\Camera Roll\IMG_new.jpg", 10);
        FolderBrowser folder = FolderBrowser.For(fresh, Library, _ => false);
        Assert.Equal(4, folder.Count);
        Assert.Equal(A, folder.Step(fresh, -1));
    }
}
