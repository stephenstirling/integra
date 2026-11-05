using Integra.Models;
using Integra.Services;
using Xunit;

namespace Integra.Tests;

public class WingetTests : IDisposable
{
    private readonly Func<string, CancellationToken, Task<Winget.Result>> _original = Winget.Runner;
    public List<string> Calls { get; } = new();

    public void Dispose() => Winget.Runner = _original;

    private void Fake(Func<string, Winget.Result> reply) =>
        Winget.Runner = (args, _) => { Calls.Add(args); return Task.FromResult(reply(args)); };

    private static CatalogEntry Vlc() =>
        new() { Id = "vlc", Name = "VLC", Owner = "videolan", Repo = "vlc", Source = "thirdParty", Provider = "videolan", WingetId = "VideoLAN.VLC" };

    private const string Show = "Found VLC media player [VideoLAN.VLC]\nVersion: 3.0.21\nPublisher: VideoLAN\n";

    [Fact]
    public void The_version_is_read_from_show_output() => Assert.Equal("3.0.21", Winget.ParseVersion(Show));

    [Fact]
    public void Output_without_a_version_line_gives_null() => Assert.Null(Winget.ParseVersion("No package found matching input criteria."));

    [Theory]
    [InlineData("VideoLAN.VLC", true)]
    [InlineData("Valve.Steam", true)]
    [InlineData("--source=evil", false)]
    [InlineData("a b", false)]
    [InlineData("", false)]
    [InlineData("x;y", false)]
    public void Only_plain_package_ids_are_accepted(string id, bool ok) => Assert.Equal(ok, Winget.IsValidId(id));

    [Fact]
    public async Task Winget_is_preferred_when_it_knows_the_package()
    {
        Fake(a => new Winget.Result(0, Show));

        var release = await ReleaseSource.GetLatestAsync(Vlc());

        Assert.Equal("winget", release!.Provider);
        Assert.Equal("3.0.21", release.Version);
        Assert.Contains("show --id VideoLAN.VLC --exact", Calls[0]);
    }

    [Fact]
    public async Task A_winget_only_app_has_no_release_when_winget_fails()
    {
        Fake(a => new Winget.Result(1, ""));
        var steam = new CatalogEntry { Id = "steam", Name = "Steam", Source = "thirdParty", Provider = "winget", WingetId = "Valve.Steam" };

        Assert.Null(await ReleaseSource.GetLatestAsync(steam));
    }

    [Fact]
    public async Task A_failed_upgrade_falls_back_to_a_plain_install()
    {
        Fake(a => a.StartsWith("upgrade") ? new Winget.Result(unchecked((int)0x8A150014), "") : new Winget.Result(0, ""));

        await Winget.InstallOrUpgradeAsync("VideoLAN.VLC", "VLC", CancellationToken.None);

        Assert.StartsWith("upgrade", Calls[0]);
        Assert.StartsWith("install", Calls[1]);
        Assert.All(Calls, c => Assert.Contains("--exact", c));
    }

    [Fact]
    public async Task Nothing_to_upgrade_counts_as_success()
    {
        Fake(a => new Winget.Result(Winget.UpdateNotApplicable, ""));

        await Winget.InstallOrUpgradeAsync("VideoLAN.VLC", "VLC", CancellationToken.None);

        Assert.Single(Calls);
    }

    [Fact]
    public async Task An_install_failure_is_reported_in_plain_words()
    {
        Fake(a => new Winget.Result(unchecked((int)0x8A150014), "Installer hash does not match"));

        var ex = await Assert.ThrowsAsync<UserFacingException>(() => Winget.InstallOrUpgradeAsync("VideoLAN.VLC", "VLC", CancellationToken.None));
        Assert.Contains("hash does not match", ex.Message);
    }

    [Fact]
    public void A_self_updating_app_never_offers_an_update()
    {
        var entry = new CatalogEntry { Id = "steam", Name = "Steam", SelfUpdates = true, Provider = "winget" };

        Assert.True(entry.SelfUpdates);
        Assert.True(entry.IsWingetOnly);
        Assert.Equal("Valve", InstalledAppDetector.RuleFor(new CatalogEntry { Id = "s", Name = "Steam", Detect = new DetectRule { Publisher = "Valve" } }).Publisher);
    }

    [Theory]
    [InlineData("steam", "Valve.Steam")]
    [InlineData("chrome", "Google.Chrome")]
    public void The_catalog_lists_self_updating_winget_apps(string id, string wingetId)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Integra", "Assets", "catalog.json");
        var entries = System.Text.Json.JsonSerializer.Deserialize<List<CatalogEntry>>(File.ReadAllText(path),
            new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        var e = entries.Single(x => x.Id == id);

        Assert.True(e.IsThirdParty);
        Assert.True(e.IsWingetOnly);
        Assert.True(e.SelfUpdates);
        Assert.Equal(wingetId, e.WingetId);
        Assert.True(Winget.IsValidId(e.WingetId));
    }
}
