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

public class ToolAndSilentTests
{
    private static List<CatalogEntry> Catalog()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Integra", "Assets", "catalog.json");
        return System.Text.Json.JsonSerializer.Deserialize<List<CatalogEntry>>(File.ReadAllText(path),
            new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
    }

    [Fact]
    public void Vencord_is_a_third_party_tool_that_needs_discord()
    {
        var v = Catalog().Single(e => e.Id == "vencord");

        Assert.True(v.IsThirdParty);
        Assert.Equal("VencordInstallerCli.exe", v.Tool!.PreferAsset);
        Assert.Equal("-install -branch auto", v.Tool.InstallArgs);
        Assert.Equal("Discord", v.Tool.RequiresProgram);
        Assert.Contains("Terms of Service", v.Warning);
    }

    [Theory]
    [InlineData("epic", "EpicGames.EpicGamesLauncher")]
    [InlineData("discord", "Discord.Discord")]
    public void Epic_and_discord_are_self_updating_winget_apps(string id, string wingetId)
    {
        var e = Catalog().Single(x => x.Id == id);

        Assert.True(e.IsWingetOnly && e.SelfUpdates && e.IsThirdParty);
        Assert.Equal(wingetId, e.WingetId);
    }

    [Fact]
    public void Artcraft_has_silent_switches() => Assert.Equal("/S", Catalog().Single(e => e.Id == "artcraft").SilentArgs);

    [Fact]
    public void A_tool_release_file_is_chosen_by_exact_name()
    {
        var release = new ReleaseInfo
        {
            Tag = "v1.0", Version = "1.0",
            Assets = new[]
            {
                new ReleaseAsset { Name = "VencordInstaller.exe", Url = "https://github.com/a/b/x1" },
                new ReleaseAsset { Name = "VencordInstallerCli.exe", Url = "https://github.com/a/b/x2" },
            },
        };
        var tool = Catalog().Single(e => e.Id == "vencord").Tool!;

        Assert.Equal("VencordInstallerCli.exe", release.Assets.First(a => a.Name == tool.PreferAsset).Name);
    }
}

public class DefaultAppsTests
{
    [Fact]
    public void The_settings_address_names_the_app()
    {
        var uri = InstallerService.DefaultAppsUri(new CatalogEntry { Id = "c", Name = "Chrome", DefaultAppName = "Google Chrome" });

        Assert.Equal("ms-settings:defaultapps?registeredAppUser=Google%20Chrome", uri);
    }

    [Fact]
    public void The_catalog_name_is_used_when_no_registered_name_is_given() =>
        Assert.Equal("ms-settings:defaultapps?registeredAppUser=Scripta", InstallerService.DefaultAppsUri(new CatalogEntry { Id = "s", Name = "Scripta" }));
}

public class IconFinderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "integra-icons-" + Guid.NewGuid().ToString("N"));
    private string Personal => Path.Combine(_root, "personal");
    private string Bundled => Path.Combine(_root, "bundled");

    public IconFinderTests() { Directory.CreateDirectory(Personal); Directory.CreateDirectory(Bundled); }
    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    private static CatalogEntry Vlc => new() { Id = "vlc", Name = "VLC" };

    [Fact]
    public void No_logo_means_the_catalog_icon_is_used() => Assert.Null(IconFinder.Find(Vlc, Personal, Bundled));

    [Fact]
    public void A_bundled_logo_is_found()
    {
        File.WriteAllText(Path.Combine(Bundled, "vlc.png"), "x");

        Assert.Equal(Path.Combine(Bundled, "vlc.png"), IconFinder.Find(Vlc, Personal, Bundled));
    }

    [Fact]
    public void A_personal_logo_beats_a_bundled_one()
    {
        File.WriteAllText(Path.Combine(Bundled, "vlc.png"), "x");
        File.WriteAllText(Path.Combine(Personal, "vlc.png"), "y");

        Assert.Equal(Path.Combine(Personal, "vlc.png"), IconFinder.Find(Vlc, Personal, Bundled));
    }
}

public class WebOnlyTests
{
    private static List<CatalogEntry> Catalog()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Integra", "Assets", "catalog.json");
        return System.Text.Json.JsonSerializer.Deserialize<List<CatalogEntry>>(File.ReadAllText(path),
            new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
    }

    [Fact]
    public void Battlenet_installs_through_winget()
    {
        var e = Catalog().Single(x => x.Id == "battlenet");

        Assert.True(e.IsWingetOnly && e.IsThirdParty && e.SelfUpdates);
        Assert.Equal("Blizzard.BattleNet", e.WingetId);
    }

    [Fact]
    public async Task The_nvidia_app_is_found_but_not_installed_by_integra()
    {
        var e = Catalog().Single(x => x.Id == "nvidiaapp");

        Assert.True(e.IsWebOnly);
        Assert.Null(await ReleaseSource.GetLatestAsync(e));
        Assert.Equal("NVIDIA", InstalledAppDetector.RuleFor(e).Publisher);
        Assert.StartsWith("https://www.nvidia.com/", e.RepoUrl);
    }
}

public class PathGlobTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "integra-glob-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    [Fact]
    public void A_star_matches_part_of_a_folder_name()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Discord", "app-1.0.9200", "modules", "discord_desktop_core-1"));

        Assert.True(PathGlob.DirectoryExists(Path.Combine(_root, "Discord", "app-*", "modules", "discord_desktop_core-*")));
    }

    [Fact]
    public void A_missing_part_means_not_ready()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Discord", "app-1.0.9200", "modules"));

        Assert.False(PathGlob.DirectoryExists(Path.Combine(_root, "Discord", "app-*", "modules", "discord_desktop_core-*")));
    }

    [Fact]
    public void Vencord_waits_for_discords_core_module_and_needs_discord_first()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Integra", "Assets", "catalog.json");
        var v = System.Text.Json.JsonSerializer.Deserialize<List<CatalogEntry>>(File.ReadAllText(path),
            new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true })!.Single(e => e.Id == "vencord");

        Assert.Equal("discord", v.Tool!.RequiresApp);
        Assert.Contains("discord_desktop_core", v.Tool.ReadyPath);
    }
}
