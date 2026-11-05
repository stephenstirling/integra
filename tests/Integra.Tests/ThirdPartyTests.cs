using System.Text.Json;
using Integra.Models;
using Integra.Services;
using Xunit;

namespace Integra.Tests;

public class ThirdPartyTests
{
    private static JsonElement Releases(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static string Release(string tag, bool draft = false, bool pre = false, params string[] assets) =>
        $$"""{"tag_name":"{{tag}}","draft":{{draft.ToString().ToLowerInvariant()}},"prerelease":{{pre.ToString().ToLowerInvariant()}},"html_url":"https://github.com/o/r/releases/tag/{{tag}}","body":"",
          "assets":[{{string.Join(",", assets.Select(a => $$"""{"name":"{{a}}","size":10,"browser_download_url":"https://github.com/o/r/releases/download/{{tag}}/{{a}}"}"""))}}]}""";

    [Fact]
    public void The_tag_prefix_is_removed_from_the_version()
    {
        var list = Releases($"[{Release("artcraft-v0.32.0")}]");

        var newest = GitHubReleaseClient.NewestWithPrefix(list, "artcraft-v");

        Assert.NotNull(newest);
        Assert.Equal("artcraft-v0.32.0", newest!.Tag);
        Assert.Equal("0.32.0", newest.Version);
    }

    [Fact]
    public void Releases_with_other_tags_drafts_and_prereleases_are_skipped()
    {
        var list = Releases($"[{Release("artcraft-windows-v0.5.0")},{Release("artcraft-v0.33.0", draft: true)},{Release("artcraft-v0.33.0-beta", pre: true)},{Release("artcraft-v0.32.0")},{Release("artcraft-v0.31.0")}]");

        Assert.Equal("0.32.0", GitHubReleaseClient.NewestWithPrefix(list, "artcraft-v")!.Version);
    }

    [Fact]
    public void No_matching_release_means_no_release()
    {
        var list = Releases($"[{Release("something-else-v1.0.0")}]");

        Assert.Null(GitHubReleaseClient.NewestWithPrefix(list, "artcraft-v"));
    }

    [Fact]
    public void A_tag_whose_remainder_is_not_a_version_is_skipped()
    {
        var list = Releases($"[{Release("artcraft-vnext")},{Release("artcraft-v0.4.0")}]");

        Assert.Equal("0.4.0", GitHubReleaseClient.NewestWithPrefix(list, "artcraft-v")!.Version);
    }

    [Fact]
    public void The_prefixed_version_compares_as_a_normal_version()
    {
        Assert.True(VersionUtil.IsNewer("0.32.0", "0.31.0"));
        Assert.False(VersionUtil.IsNewer("0.32.0", "0.32.0"));
    }

    private static ReleaseInfo ArtCraftRelease() => GitHubReleaseClient.Parse(
        Releases(Release("artcraft-v0.32.0", assets: new[]
        {
            "ArtCraft_0.32.0_universal.dmg", "ArtCraft_0.32.0_x64-setup.exe", "ArtCraft_0.32.0_x64_en-US.msi", "ArtCraft_universal.app.tar.gz",
        })), "artcraft-v");

    [Fact]
    public void Without_a_preference_the_msi_wins_over_the_exe()
    {
        Assert.Equal("ArtCraft_0.32.0_x64_en-US.msi", InstallerService.PickAsset(ArtCraftRelease())!.Name);
    }

    [Fact]
    public void A_preferred_extension_chooses_between_installable_files()
    {
        Assert.Equal("ArtCraft_0.32.0_x64-setup.exe", InstallerService.PickAsset(ArtCraftRelease(), ".exe")!.Name);
    }

    [Fact]
    public void A_preferred_extension_never_makes_an_unusable_file_usable()
    {
        var onlyMac = GitHubReleaseClient.Parse(Releases(Release("v1.0.0", assets: new[] { "App_universal.dmg" })));

        Assert.Null(InstallerService.PickAsset(onlyMac, ".dmg"));
    }

    [Fact]
    public void Catalog_entries_are_suite_apps_unless_marked_third_party()
    {
        Assert.False(new CatalogEntry { Id = "ocula" }.IsThirdParty);
        Assert.True(new CatalogEntry { Id = "artcraft", Source = "thirdParty" }.IsThirdParty);
        Assert.True(new CatalogEntry { Id = "artcraft", Source = "THIRDPARTY" }.IsThirdParty);
    }
}
