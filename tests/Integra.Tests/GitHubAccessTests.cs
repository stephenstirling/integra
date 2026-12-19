using System.Text.Json;
using Integra.Models;
using Integra.Services;
using Xunit;

namespace Integra.Tests;

public class GitHubAccessTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "integra-token-" + Guid.NewGuid().ToString("N"));
    private readonly string _oldRoot = AppPaths.Root;

    public GitHubAccessTests()
    {
        AppPaths.Root = _root;
        GitHubAccess.Protect = b => b.Select(x => (byte)(x ^ 0x5A)).ToArray();
        GitHubAccess.Unprotect = GitHubAccess.Protect;
        GitHubAccess.ForgetCacheForTests();
    }

    public void Dispose()
    {
        AppPaths.Root = _oldRoot;
        GitHubAccess.ForgetCacheForTests();
        try { Directory.Delete(_root, true); } catch { }
    }

    private static CatalogEntry Entry(string source = "suite", string provider = "github") =>
        new() { Id = "x", Name = "X", Owner = "o", Repo = "r", Source = source, Provider = provider };

    [Fact]
    public void A_saved_token_is_stored_unreadably_and_comes_back()
    {
        GitHubAccess.Save("  github_pat_abc123  ");

        Assert.DoesNotContain("abc123", File.ReadAllText(AppPaths.TokenFile));
        GitHubAccess.ForgetCacheForTests();
        Assert.Equal("github_pat_abc123", GitHubAccess.TokenFor(Entry()));
    }

    [Fact]
    public void Third_party_and_videolan_apps_never_get_the_token()
    {
        GitHubAccess.Save("github_pat_abc123");

        Assert.NotNull(GitHubAccess.TokenFor(Entry()));
        Assert.Null(GitHubAccess.TokenFor(Entry(source: "thirdParty")));
        Assert.Null(GitHubAccess.TokenFor(Entry(provider: "videolan")));
    }

    [Fact]
    public void Removing_the_token_deletes_it()
    {
        GitHubAccess.Save("github_pat_abc123");
        GitHubAccess.Remove();

        Assert.False(GitHubAccess.HasToken);
        Assert.False(File.Exists(AppPaths.TokenFile));
    }

    [Fact]
    public void Without_a_token_release_now_is_never_offered()
    {
        // No token: CanReleaseAsync answers before any network request, so the section stays hidden for everyone else.
        Assert.False(GitHubAccess.HasToken);
        Assert.False(GitHubReleaseClient.CanReleaseAsync(Entry()).GetAwaiter().GetResult());
    }

    [Theory]
    [InlineData("")]
    [InlineData("two words")]
    public void A_token_with_spaces_or_nothing_is_refused(string token) =>
        Assert.Throws<UserFacingException>(() => GitHubAccess.Save(token));

    [Theory]
    [InlineData("https://api.github.com/repos/o/r/releases/assets/1", true)]
    [InlineData("https://github.com/o/r/releases/download/v1/a.exe", false)]
    [InlineData("https://api.github.com.evil.example/x", false)]
    [InlineData("http://api.github.com/x", false)]
    public void The_token_goes_only_to_the_github_api(string url, bool ok) =>
        Assert.Equal(ok, GitHubAccess.MayAttachTo(new Uri(url)));

    [Fact]
    public void Assets_keep_their_api_address_and_note_when_read_with_a_token()
    {
        var json = JsonSerializer.Serialize(new
        {
            tag_name = "v1.0.0", draft = false, prerelease = false, html_url = "h", body = "",
            assets = new[] { new { name = "a.msix", size = 1, url = "https://api.github.com/repos/o/r/releases/assets/9", browser_download_url = "https://github.com/o/r/releases/download/v1.0.0/a.msix" } },
        });
        var root = JsonDocument.Parse(json).RootElement;

        var asset = GitHubReleaseClient.Parse(root, "", viaApi: true).Assets[0];

        Assert.Equal("https://api.github.com/repos/o/r/releases/assets/9", asset.ApiUrl);
        Assert.True(asset.ViaApi);
        Assert.False(GitHubReleaseClient.Parse(root).Assets[0].ViaApi);
    }
}
