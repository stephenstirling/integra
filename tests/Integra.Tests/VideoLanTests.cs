using Integra.Models;
using Integra.Services;
using Xunit;

namespace Integra.Tests;

public class VideoLanTests
{
    private const string Listing = """
        <a href="vlc-3.0.20-win64.exe">vlc-3.0.20-win64.exe</a>
        <a href="vlc-3.0.21-win64.exe">vlc-3.0.21-win64.exe</a>
        <a href="vlc-3.0.21-win64.exe.sha256">vlc-3.0.21-win64.exe.sha256</a>
        <a href="vlc-3.0.21-win64.msi">vlc-3.0.21-win64.msi</a>
        <a href="vlc-3.0.21-win32.exe">vlc-3.0.21-win32.exe</a>
        """;

    private const string Sum = "ABCDEF0123456789abcdef0123456789ABCDEF0123456789abcdef0123456789  vlc-3.0.21-win64.exe";

    [Fact]
    public void Newest_64_bit_installer_is_chosen_with_its_checksum()
    {
        var release = VideoLanReleaseClient.Parse(Listing, Sum);

        Assert.NotNull(release);
        Assert.Equal("3.0.21", release!.Version);
        var asset = Assert.Single(release.Assets);
        Assert.Equal("vlc-3.0.21-win64.exe", asset.Name);
        Assert.Equal("https://get.videolan.org/vlc/last/win64/vlc-3.0.21-win64.exe", asset.Url);
        Assert.Equal("abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123456789", asset.Sha256);
        Assert.True(asset.MirrorsAllowed);
    }

    [Fact]
    public void A_missing_checksum_leaves_the_asset_unverifiable()
    {
        Assert.Null(VideoLanReleaseClient.Parse(Listing, "not a checksum")!.Assets[0].Sha256);
    }

    [Fact]
    public void A_listing_without_an_installer_gives_no_release() =>
        Assert.Null(VideoLanReleaseClient.Parse("<a href=\"readme.txt\">x</a>", null));

    [Fact]
    public async Task A_download_without_a_checksum_is_refused()
    {
        var asset = new ReleaseAsset { Name = "vlc.exe", Url = "https://get.videolan.org/vlc/last/win64/vlc.exe", MirrorsAllowed = true };

        var ex = await Assert.ThrowsAsync<UserFacingException>(() =>
            GitHubReleaseClient.DownloadAsync(asset, Path.Combine(Path.GetTempPath(), "integra-test-vlc.exe"), null, CancellationToken.None));
        Assert.Contains("checksum", ex.Message);
    }

    [Theory]
    [InlineData("https://get.videolan.org/x", true)]
    [InlineData("https://download.videolan.org/x", true)]
    [InlineData("http://get.videolan.org/x", false)]
    [InlineData("https://get.videolan.org.evil.example/x", false)]
    [InlineData("https://example.com/x", false)]
    public void Only_videolan_hosts_may_start_a_download(string url, bool ok) =>
        Assert.Equal(ok, VideoLanReleaseClient.IsOfficialHost(new Uri(url)));

    [Fact]
    public void The_catalog_marks_vlc_as_a_videolan_third_party_app()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Integra", "Assets", "catalog.json");
        var entries = System.Text.Json.JsonSerializer.Deserialize<List<CatalogEntry>>(File.ReadAllText(path),
            new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        var vlc = entries.Single(e => e.Id == "vlc");

        Assert.True(vlc.IsThirdParty);
        Assert.True(vlc.IsVideoLan);
        Assert.Equal("VideoLAN", InstalledAppDetector.RuleFor(vlc).Publisher);
        Assert.Equal("https://www.videolan.org/vlc/", vlc.RepoUrl);
    }
}
