using FamilyScreensaver.Core;
using FamilyScreensaver.Core.Setup;

namespace FamilyScreensaver.Tests;

public sealed class SetupTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("setup-tests-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Make(string name, string contents)
    {
        string path = Path.Combine(_folder, name);
        File.WriteAllText(path, contents);
        return path;
    }

    [Fact]
    public void Plan_ComparesVersions()
    {
        var offered = new Version(2026, 12, 19);
        Assert.Equal(InstallAction.Install, InstallPlan.For(null, offered));
        Assert.Equal(InstallAction.Upgrade, InstallPlan.For(new Version(2026, 12, 8), offered)); // by number, not as text
        Assert.Equal(InstallAction.Reinstall, InstallPlan.For(new Version(2026, 12, 19), offered));
        Assert.Equal(InstallAction.Downgrade, InstallPlan.For(new Version(2027, 1, 2), offered));
    }

    [Fact]
    public void UpgradeQuestion_NamesBothVersions()
    {
        string question = InstallPlan.Question(InstallAction.Upgrade, "old name", "new name");
        Assert.Contains("old name", question);
        Assert.Contains("new name", question);
    }

    [Theory]
    [InlineData(true, true, true, "")]
    [InlineData(true, false, true, "")] // another HEIC decoder does the job
    [InlineData(false, false, false, "HEIF HEVC")]
    [InlineData(false, false, true, "HEIF")]
    [InlineData(false, true, false, "HEVC")] // HEIC photos fail only for want of HEVC
    [InlineData(false, true, true, "HEIF")] // installed but not working
    [InlineData(true, false, false, "HEVC")]
    public void MissingCodecs_AreTheOnesToInstall(bool heicWorks, bool heifInstalled, bool hevcWorks, string expected) =>
        Assert.Equal(expected, string.Join(" ", CodecPlan.Missing(heicWorks, heifInstalled, hevcWorks).Select(c => c.Name[..4])));

    [Fact]
    public void Install_NewFile()
    {
        string source = Make("setup.exe", "new"), target = Path.Combine(_folder, "saver.scr");
        Assert.Null(FileInstaller.Install(source, target));
        Assert.Equal("new", File.ReadAllText(target));
        Assert.Equal(2, Directory.GetFiles(_folder).Length); // nothing left behind
    }

    [Fact]
    public void Install_ReplacesTheOldFile()
    {
        string source = Make("setup.exe", "new"), target = Make("saver.scr", "old");
        Assert.Null(FileInstaller.Install(source, target));
        Assert.Equal("new", File.ReadAllText(target));
        Assert.Equal(2, Directory.GetFiles(_folder).Length);
    }

    [Fact]
    public void Install_LeavesOutTheDownloadMark()
    {
        string source = Make("setup.exe", "new"), target = Path.Combine(_folder, "saver.scr");
        File.WriteAllText(source + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3");
        FileInstaller.Install(source, target);
        Assert.False(File.Exists(target + ":Zone.Identifier"));
    }

    [Fact]
    public void InstallAndRemove_WorkWhileTheOldProgramIsRunning()
    {
        // A real running program: Windows refuses to overwrite or delete it, but allows renaming.
        string target = Path.Combine(_folder, "saver.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), target);
        string source = Make("setup.exe", "new");
        using var running = System.Diagnostics.Process.Start(
            new System.Diagnostics.ProcessStartInfo(target, "-n 60 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false })!;
        try
        {
            string? leftover = FileInstaller.Install(source, target);
            Assert.Equal("new", File.ReadAllText(target));
            Assert.NotNull(leftover);
            Assert.True(File.Exists(leftover));
            Assert.Null(FileInstaller.Remove(target));
            Assert.False(File.Exists(target));
        }
        finally
        {
            running.Kill();
            running.WaitForExit();
        }
    }

    [Fact]
    public void Install_KeepsTheOldFile_WhenTheNewOneCantBeRead()
    {
        string target = Make("saver.scr", "old");
        Assert.Throws<FileNotFoundException>(() => FileInstaller.Install(Path.Combine(_folder, "missing.exe"), target));
        Assert.Equal("old", File.ReadAllText(target));
    }

    [Theory]
    [InlineData(@"C:\Downloads\FamilyScreensaverSetup.exe", LaunchMode.Setup)]
    [InlineData(@"C:\Downloads\FamilyScreensaverSetup (1).exe", LaunchMode.Setup)]
    [InlineData(@"C:\Setup\FamilyScreensaver.exe", LaunchMode.Config)]
    [InlineData(@"C:\Windows\System32\FamilyScreensaver.scr", LaunchMode.Config)]
    [InlineData(null, LaunchMode.Config)]
    public void SetupProgram_IsRecognizedByItsName(string? program, LaunchMode expected)
    {
        Assert.Equal(expected, LaunchArgsParser.Parse([], program).Mode);
    }

    [Fact]
    public void SetupArguments()
    {
        Assert.Equal(LaunchMode.InstallFiles, LaunchArgsParser.Parse(["/install-files"]).Mode);
        Assert.Equal(LaunchMode.Uninstall, LaunchArgsParser.Parse(["/uninstall"]).Mode);
        Assert.Equal(LaunchMode.UninstallFiles, LaunchArgsParser.Parse(["/uninstall-files"]).Mode);
        // Windows' own arguments win, whatever the file is called.
        Assert.Equal(LaunchMode.Screensaver, LaunchArgsParser.Parse(["/s"], @"C:\FamilyScreensaverSetup.exe").Mode);
    }
}
