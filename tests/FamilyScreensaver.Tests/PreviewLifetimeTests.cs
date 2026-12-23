using FamilyScreensaver.Core;

namespace FamilyScreensaver.Tests;

public class PreviewLifetimeTests
{
    [Theory]
    [InlineData(100)] // we are the newest
    [InlineData(0)]   // the parent couldn't be marked
    public void Keeps_running_while_it_is_the_current_preview(int newest) =>
        Assert.Null(PreviewLifetime.ExitReason(parentExists: true, ownWindowExists: true, newest, ownId: 100));

    [Theory]
    [InlineData(false, true, 100)]  // dialog closed
    [InlineData(false, false, 0)]   // dialog closed, taking our window and the mark with it
    [InlineData(true, false, 100)]  // our window closed: another screensaver, or "(None)", was chosen
    [InlineData(true, false, 200)]  // our window closed for a newer preview
    [InlineData(true, true, 200)]   // newer preview, but our window was never closed
    [InlineData(true, true, 50)]    // process ids aren't in order: a lower one can be newer
    public void Exits_once_it_is_not(bool parentExists, bool ownWindowExists, int newest) =>
        Assert.NotNull(PreviewLifetime.ExitReason(parentExists, ownWindowExists, newest, ownId: 100));
}
