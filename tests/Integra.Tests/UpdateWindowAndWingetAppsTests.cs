using Integra.Models;
using Integra.Services;
using Xunit;

namespace Integra.Tests;

public class UpdateWindowTests
{
    private static DateTime At(int hour) => new(2026, 12, 3, hour, 30, 0);

    [Theory]
    [InlineData(1, 6, 3, true)]
    [InlineData(1, 6, 6, false)]
    [InlineData(1, 6, 0, false)]
    [InlineData(22, 6, 23, true)]
    [InlineData(22, 6, 2, true)]
    [InlineData(22, 6, 12, false)]
    [InlineData(9, 9, 15, true)]
    public void Hours_inside_the_window(int start, int end, int hour, bool inside)
    {
        Assert.Equal(inside, UpdateWindow.IsInside(hour, start, end));
    }

    [Fact]
    public void No_window_and_unmetered_means_go()
    {
        Assert.Null(UpdateWindow.WhyWait(At(14), null, null, metered: false, avoidMetered: true));
    }

    [Fact]
    public void Outside_the_hours_says_when()
    {
        var why = UpdateWindow.WhyWait(At(14), 1, 6, metered: false, avoidMetered: true);
        Assert.NotNull(why);
        Assert.Contains(UpdateWindow.HourText(1), why);
    }

    [Fact]
    public void Updates_that_missed_the_hours_for_a_day_go_ahead()
    {
        // A PC that is off every night would otherwise never update.
        Assert.NotNull(UpdateWindow.WhyWait(At(14), 1, 6, false, true, waitingSince: At(14).AddHours(-23)));
        Assert.Null(UpdateWindow.WhyWait(At(14), 1, 6, false, true, waitingSince: At(14).AddHours(-24)));
        Assert.NotNull(UpdateWindow.WhyWait(At(14), 1, 6, false, true, waitingSince: null));
    }

    [Fact]
    public void Catching_up_never_overrides_a_metered_connection()
    {
        Assert.Contains("metered", UpdateWindow.WhyWait(At(14), 1, 6, true, true, waitingSince: At(14).AddDays(-3)));
    }

    [Fact]
    public void A_metered_connection_waits_only_when_asked()
    {
        Assert.Contains("metered", UpdateWindow.WhyWait(At(3), 1, 6, metered: true, avoidMetered: true));
        Assert.Null(UpdateWindow.WhyWait(At(3), 1, 6, metered: true, avoidMetered: false));
    }
}

public class WingetSearchTests
{
    private const string SearchOutput =
        "   - \r   \\ \r" +
        "Name                     Id                       Version    Match            Source\n" +
        "-------------------------------------------------------------------------------------\n" +
        "7-Zip                    7zip.7zip                24.09      Moniker: 7zip    winget\n" +
        "7-Zip ZS                 mcmilk.7zip-zstd         24.09      Tag: 7zip        winget\n" +
        "NanaZip Preview          M2Team.NanaZip.Preview   5.0.1263.0 Tag: 7zip        winget\n";

    [Fact]
    public void Search_rows_are_read_by_their_columns()
    {
        var hits = Winget.ParseSearch(SearchOutput);

        Assert.Equal(3, hits.Count);
        Assert.Equal(new Winget.SearchHit("7-Zip", "7zip.7zip", "24.09"), hits[0]);
        Assert.Equal("M2Team.NanaZip.Preview", hits[2].Id);
        Assert.Equal("5.0.1263.0", hits[2].Version);
    }

    [Fact]
    public void A_table_without_a_match_column_still_reads()
    {
        var output =
            "Name        Id                   Version Source\n" +
            "-----------------------------------------------\n" +
            "OBS Studio  OBSProject.OBSStudio 31.0.1  winget\n";

        Assert.Equal(new Winget.SearchHit("OBS Studio", "OBSProject.OBSStudio", "31.0.1"), Assert.Single(Winget.ParseSearch(output)));
    }

    [Fact]
    public void A_row_that_doesnt_line_up_is_left_out()
    {
        var output =
            "Name   Id          Version Source\n" +
            "---------------------------------\n" +
            "OBS    OBSProject.OBSStudio 31.0.1 winget\n";

        Assert.Empty(Winget.ParseSearch(output));
    }

    [Fact]
    public void Nothing_found_reads_as_empty()
    {
        Assert.Empty(Winget.ParseSearch("No package found matching input criteria.\n"));
    }

    [Theory]
    [InlineData("7-Zip", true)]
    [InlineData("obs studio", true)]
    [InlineData("C++ redist", true)]
    [InlineData("--source msstore", false)]
    [InlineData("a\" --exec x", false)]
    [InlineData("", false)]
    public void Only_plain_search_text_is_passed_to_winget(string query, bool ok)
    {
        Assert.Equal(ok, Winget.IsValidQuery(query));
    }

    [Fact]
    public void Show_gives_the_full_name_publisher_homepage_and_licence()
    {
        var output =
            "Found 7-Zip [7zip.7zip]\n" +
            "Version: 24.09\n" +
            "Publisher: Example Publisher\n" +
            "Publisher Url: https://www.7-zip.org/\n" +
            "Homepage: https://www.7-zip.org/\n" +
            "License: LGPL-2.1-or-later\n";

        var info = Winget.ParseShow(output, "7zip.7zip")!;

        Assert.Equal("7-Zip", info.Name);
        Assert.Equal("Example Publisher", info.Publisher);
        Assert.Equal("https://www.7-zip.org/", info.Homepage);
        Assert.Equal("LGPL-2.1-or-later", info.License);
    }

    [Fact]
    public void A_homepage_that_isnt_https_is_dropped()
    {
        var info = Winget.ParseShow("Found X [a.b]\nHomepage: javascript:alert(1)\n", "a.b")!;
        Assert.Equal("", info.Homepage);
    }
}

public class CustomAppsTests
{
    private static readonly CustomApp SevenZip = new() { WingetId = "7zip.7zip", Name = "7-Zip", Publisher = "Example Publisher" };

    [Fact]
    public void An_added_app_is_a_third_party_winget_app_found_by_its_name()
    {
        var e = CustomApps.ToEntry(SevenZip, 1000);

        Assert.Equal("winget-7zip.7zip", e.Id);
        Assert.True(e.IsThirdParty);
        Assert.True(e.AddedByUser);
        Assert.Equal("winget", e.Provider);
        Assert.Equal("7zip.7zip", e.WingetId);
        Assert.Equal("7-Zip", e.Detect!.DisplayName);
        Assert.Equal("", e.Detect.Publisher);
        Assert.Equal("https://github.com/microsoft/winget-pkgs/tree/master/manifests/7/7zip/7zip", e.Homepage);
    }

    [Fact]
    public void Merging_skips_apps_the_catalog_already_has_and_invalid_ids()
    {
        var catalog = new List<CatalogEntry> { new() { Id = "steam", WingetId = "Valve.Steam", Order = 103 } };
        var merged = CustomApps.Merge(catalog, new[]
        {
            SevenZip,
            new CustomApp { WingetId = "Valve.Steam", Name = "Steam" },
            new CustomApp { WingetId = "--bad", Name = "Bad" },
        });

        Assert.Equal(new[] { "steam", "winget-7zip.7zip" }, merged.Select(e => e.Id));
        Assert.True(merged[1].Order > 103);
    }
}

public class ReleaseNowTests
{
    [Theory]
    [InlineData(204, GitHubReleaseClient.ReleaseStart.Started)]
    [InlineData(403, GitHubReleaseClient.ReleaseStart.NoPermission)]
    [InlineData(404, GitHubReleaseClient.ReleaseStart.NoPermission)]
    [InlineData(422, GitHubReleaseClient.ReleaseStart.NoWorkflow)]
    [InlineData(500, GitHubReleaseClient.ReleaseStart.Failed)]
    public void Starting_a_release_reads_githubs_answer(int status, GitHubReleaseClient.ReleaseStart expected)
    {
        Assert.Equal(expected, GitHubReleaseClient.ClassifyDispatch(status));
    }

    [Fact]
    public void The_unreleased_count_comes_from_ahead_by()
    {
        using var doc = System.Text.Json.JsonDocument.Parse("""{"status":"ahead","ahead_by":270,"behind_by":0}""");
        Assert.Equal(270, GitHubReleaseClient.ParseAheadBy(doc.RootElement));
    }

    [Fact]
    public void A_compare_without_ahead_by_is_unknown()
    {
        using var doc = System.Text.Json.JsonDocument.Parse("""{"message":"Not Found"}""");
        Assert.Null(GitHubReleaseClient.ParseAheadBy(doc.RootElement));
    }

    [Theory]
    [InlineData("""{"permissions":{"admin":true,"push":true,"pull":true}}""", true)]
    [InlineData("""{"permissions":{"admin":false,"push":true,"pull":true}}""", true)]
    [InlineData("""{"permissions":{"admin":false,"push":false,"pull":true}}""", false)]
    [InlineData("""{"name":"arca"}""", false)]
    [InlineData("""{"message":"Bad credentials"}""", false)]
    public void Only_someone_who_may_push_to_the_repository_can_release(string json, bool expected)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        Assert.Equal(expected, GitHubReleaseClient.ParseMayPush(doc.RootElement));
    }

    [Fact]
    public void Third_party_apps_never_get_a_release_offered()
    {
        var steam = new CatalogEntry { Id = "steam", Source = "thirdParty", Owner = "valve", Repo = "steam" };
        Assert.False(GitHubReleaseClient.CanReleaseAsync(steam).GetAwaiter().GetResult());
    }

    [Fact]
    public void The_merged_section_is_looked_up_only_after_the_push_check()
    {
        var suite = File.ReadAllText(RepoFile("src/Integra/ViewModels/SuiteManager.cs"));
        Assert.Matches(@"OwnsRepository\(item\.Entry\) && await GitHubReleaseClient\.CanReleaseAsync\(item\.Entry\)\s*\? await GitHubReleaseClient\.GetUnreleasedCountAsync", suite);
        Assert.Equal(1, suite.Split("GetUnreleasedCountAsync").Length - 1);
    }

    private static string RepoFile(string relative, [System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", relative));

    [Fact]
    public void Third_party_apps_never_get_a_release_started()
    {
        var steam = new CatalogEntry { Id = "steam", Source = "thirdParty", Owner = "valve", Repo = "steam" };
        Assert.Equal(GitHubReleaseClient.ReleaseStart.NeedsToken, GitHubReleaseClient.StartReleaseAsync(steam).GetAwaiter().GetResult());
    }

    [Fact]
    public void The_release_page_is_the_nightly_workflow()
    {
        var arca = new CatalogEntry { Id = "arca", Owner = "stephenstirling", Repo = "arca" };
        Assert.Equal("https://github.com/stephenstirling/arca/actions/workflows/nightly-release.yml", GitHubReleaseClient.ReleaseWorkflowPage(arca));
    }
}
