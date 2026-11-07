using Integra.Models;
using Xunit;

namespace Integra.Tests;

public class AppCatalogFilterTests
{
    [Theory]
    [InlineData("porta", true)]
    [InlineData("PORTA", true)]
    [InlineData("portable", false)]
    [InlineData("system search", true)]
    [InlineData("search system", true)]
    [InlineData("Stephen Stirling", true)]
    [InlineData("missing", false)]
    [InlineData("", true)]
    [InlineData("   ", true)]
    public void Search_matches_name_description_and_publisher_case_insensitively(string query, bool expected)
    {
        var result = AppCatalogFilter.Matches(
            query, AppFilter.All, "Porta", "System search and launcher", "Stephen Stirling",
            isThirdParty: false, isInstalled: true, hasUpdate: false);

        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData(AppFilter.All, false, false, false, true)]
    [InlineData(AppFilter.Installed, false, true, false, true)]
    [InlineData(AppFilter.Installed, false, false, false, false)]
    [InlineData(AppFilter.Updates, false, true, true, true)]
    [InlineData(AppFilter.Updates, false, true, false, false)]
    [InlineData(AppFilter.NotInstalled, false, false, false, true)]
    [InlineData(AppFilter.NotInstalled, false, true, false, false)]
    [InlineData(AppFilter.ThirdParty, true, true, false, true)]
    [InlineData(AppFilter.ThirdParty, false, true, false, false)]
    public void Category_filters_match_expected_app_states(
        AppFilter filter, bool thirdParty, bool installed, bool update, bool expected)
    {
        var result = AppCatalogFilter.Matches(
            "", filter, "Example", "Description", "Publisher", thirdParty, installed, update);

        Assert.Equal(expected, result);
    }

    [Fact]
    public void Every_search_term_must_match_some_searchable_field()
    {
        Assert.True(AppCatalogFilter.Matches(
            "vlc video", AppFilter.All, "VLC media player", "Video player", "VideoLAN",
            isThirdParty: true, isInstalled: false, hasUpdate: false));
        Assert.False(AppCatalogFilter.Matches(
            "vlc audio", AppFilter.All, "VLC media player", "Video player", "VideoLAN",
            isThirdParty: true, isInstalled: false, hasUpdate: false));
    }

    [Fact]
    public void Category_and_text_filters_are_combined()
    {
        Assert.True(AppCatalogFilter.Matches(
            "chrome", AppFilter.ThirdParty, "Google Chrome", "Web browser", "Google",
            isThirdParty: true, isInstalled: true, hasUpdate: false));
        Assert.False(AppCatalogFilter.Matches(
            "chrome", AppFilter.Installed, "Google Chrome", "Web browser", "Google",
            isThirdParty: true, isInstalled: false, hasUpdate: false));
    }
}
