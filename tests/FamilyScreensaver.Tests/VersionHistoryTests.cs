using System.Net;
using System.Text.RegularExpressions;
using FamilyScreensaver.Core;
using Xunit;

namespace FamilyScreensaver.Tests;

public class VersionHistoryTests
{
    private static string RepositoryRoot()
    {
        string dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, "FamilyScreensaver.sln")))
            dir = Path.GetDirectoryName(dir) ?? throw new InvalidOperationException("solution folder not found");
        return dir;
    }

    [Fact]
    public void Changelog_HasTheSameVersionsInTheSameOrder()
    {
        var headings = File.ReadLines(Path.Combine(RepositoryRoot(), "CHANGELOG.md"))
            .Where(line => line.StartsWith("## ", StringComparison.Ordinal))
            .Select(line => line[3..].Trim())
            .Where(heading => heading != "Unreleased");
        Assert.Equal(VersionHistory.Versions, headings);
    }

    [Fact]
    public void ProjectFileVersion_MatchesTheTopOfTheList()
    {
        string project = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "FamilyScreensaver", "FamilyScreensaver.csproj"));

        string informational = WebUtility.HtmlDecode(
            Regex.Match(project, "<InformationalVersion>(.*?)</InformationalVersion>").Groups[1].Value);
        Assert.Equal(VersionHistory.Current, informational);

        // The numeric file version carries the same date.
        string version = Regex.Match(project, "<Version>(.*?)</Version>").Groups[1].Value;
        var date = Regex.Match(VersionHistory.Current, @"^(\d{4})[-.](\d{2})[-.](\d{2})");
        Assert.Equal($"{int.Parse(date.Groups[1].Value)}.{int.Parse(date.Groups[2].Value)}.{int.Parse(date.Groups[3].Value)}", version);
    }

    [Fact]
    public void List_IsNewestFirst_WithoutDuplicates()
    {
        Assert.Equal(VersionHistory.Versions.Distinct().Count(), VersionHistory.Versions.Count);
        var dates = VersionHistory.Versions.Select(v => v[..10].Replace('.', '-')).ToList();
        Assert.Equal(dates.OrderByDescending(d => d, StringComparer.Ordinal), dates);
    }
}
