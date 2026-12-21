using System.Runtime.CompilerServices;
using Integra.Services;
using Xunit;

namespace Integra.Tests;

/// <summary>
/// An app that updated itself after the last check (as Chrome does) must not be offered the version it already has: winget's
/// reading from that check is stale once Windows lists a newer installed version. All versions here are made up.
/// </summary>
public class StaleInstalledVersionTests
{
    [Fact]
    public void A_winget_reading_from_before_the_app_updated_itself_is_dropped()
    {
        // At the check: Windows and winget both said .10. Since then the app updated itself and Windows lists .12.
        var installed = VersionMatch.Installed("150.0.7000.12", "150.0.7000.10", wingetReadFor: "150.0.7000.10");
        Assert.Equal("150.0.7000.12", installed);
        Assert.Equal(VersionVerdict.UpToDate, VersionMatch.Compare(installed, "150.0.7000.12"));
        Assert.Equal(SelfUpdateState.UpToDate, SelfUpdatingApps.Decide(installed, "150.0.7000.12", null, hasWinget: true));
    }

    [Fact]
    public void A_current_winget_reading_is_still_used_to_compare_like_with_like()
    {
        var installed = VersionMatch.Installed("0.88.0", "1.4.290.0", wingetReadFor: "0.88.0");
        Assert.Equal("1.4.290.0", installed);
        Assert.Equal(VersionVerdict.Newer, VersionMatch.Compare(installed, "1.4.300.0"));
        Assert.Equal(VersionVerdict.UpToDate, VersionMatch.Compare(VersionMatch.Installed("0.88.0", "1.4.300.0", "0.88.0"), "1.4.300.0"));
    }

    [Theory]
    [InlineData("150.0.7000.12", "150.0.7000.12", "150.0.7000.12", VersionVerdict.UpToDate)]   // the same: never offered
    [InlineData("150.0.7000.10", "150.0.7000.10", "150.0.7000.12", VersionVerdict.Newer)]      // really behind: offered
    [InlineData("150.0.7000.12", "150.0.7000.10", "150.0.7000.12", VersionVerdict.UpToDate)]   // stale reading: not offered
    [InlineData("3.0.21", null, "3.0.21", VersionVerdict.UpToDate)]                             // winget doesn't know it
    public void An_update_is_offered_only_when_the_latest_is_newer_than_what_is_installed_now(
        string windowsLists, string? wingetSaid, string latest, VersionVerdict expected)
    {
        // winget was asked when Windows still listed the version it reported (or the app's own, when winget had none).
        var installed = VersionMatch.Installed(windowsLists, wingetSaid, wingetReadFor: wingetSaid ?? windowsLists);
        Assert.Equal(expected, VersionMatch.Compare(installed, latest));
    }

    private static string RepoFile(string relative, [CallerFilePath] string here = "") =>
        File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", relative))).Replace("\r\n", "\n");

    [Fact]
    public void The_row_shows_the_number_it_is_judged_by_and_drops_a_stale_reading()
    {
        var item = RepoFile("src/Integra/ViewModels/AppItem.cs");
        Assert.Contains("set { _wingetInstalledVersion = value; _wingetReadFor = _record?.Version; Changed(); }", item);
        Assert.Contains("VersionMatch.Installed(_record?.Version, _wingetInstalledVersion, _wingetReadFor)", item);
        Assert.Contains("? VersionUtil.Clean(ComparedInstalledVersion ?? _record.Version)", item);
        Assert.Contains("$\"v{ShownVersion} (updates itself)\"", item);
        // The Updates page row and the all-users button both go by UpdateAvailable, which compares ComparedInstalledVersion.
        Assert.Contains("a.IsThirdParty && a.Entry.HasWinget && a.UpdateAvailable", RepoFile("src/Integra/ViewModels/SuiteManager.cs"));
        Assert.Contains("SelfUpdatingApps.Decide(ComparedInstalledVersion,", item);
    }
}
