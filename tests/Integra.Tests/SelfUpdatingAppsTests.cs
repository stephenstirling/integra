using System.Runtime.CompilerServices;
using System.Text.Json;
using Integra.Models;
using Integra.Services;
using Xunit;

namespace Integra.Tests;

/// <summary>
/// Apps that update themselves (Discord, Chrome…): never "Up to date" while behind; "Update ready" once they have downloaded
/// their own update; otherwise winget's update, or "will update itself". All versions here are made up.
/// </summary>
public class SelfUpdatingAppsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "integra-selfupd-" + Guid.NewGuid().ToString("N"));

    public SelfUpdatingAppsTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { }
    }

    // ----- what the row says -----

    [Theory]
    [InlineData("2.0.100", "2.0.101", null, true, SelfUpdateState.UpdateAvailable)]   // behind, nothing downloaded, winget can do it
    [InlineData("2.0.100", "2.0.101", null, false, SelfUpdateState.WillUpdateItself)] // behind, only the app can update
    [InlineData("2.0.100", "2.0.101", "2.0.101", true, SelfUpdateState.UpdateReady)]  // the app downloaded it: restart finishes it
    [InlineData("2.0.101", "2.0.102", "2.0.101", true, SelfUpdateState.UpdateReady)]  // downloaded one, a newer one is out too
    [InlineData("2.0.101", "2.0.101", null, true, SelfUpdateState.UpToDate)]
    [InlineData("2.0.102", "2.0.101", null, true, SelfUpdateState.UpToDate)]          // ahead of winget's catalog
    [InlineData("", "2.0.101", null, true, SelfUpdateState.Unknown)]                  // installed version not known
    [InlineData("2.0.100", null, null, true, SelfUpdateState.Unknown)]                // newest version not known yet
    public void The_state_follows_the_versions_and_what_was_downloaded(string installed, string? latest, string? staged, bool hasWinget, SelfUpdateState expected) =>
        Assert.Equal(expected, SelfUpdatingApps.Decide(installed, latest, staged, hasWinget));

    [Theory]
    [InlineData("7.1.9", "7.1.10")]
    [InlineData("7.1.9", "7.2.0")]
    [InlineData("7.1.9", "8.0.0")]
    public void Behind_is_never_up_to_date(string installed, string latest)
    {
        Assert.NotEqual(SelfUpdateState.UpToDate, SelfUpdatingApps.Decide(installed, latest, null, hasWinget: true));
        Assert.NotEqual(SelfUpdateState.UpToDate, SelfUpdatingApps.Decide(installed, latest, null, hasWinget: false));
    }

    // ----- Discord: app-x.y.z folders beside Update.exe -----

    private CatalogEntry Discordish() => new()
    {
        Id = "chatapp", Name = "Chat App", Source = "thirdParty", Provider = "winget", WingetId = "Example.ChatApp",
        SelfUpdates = true, PendingUpdate = SelfUpdatingApps.AppFolders,
        LaunchPath = Path.Combine(_root, "Update.exe"),
        Detect = new DetectRule { ExePaths = new[] { Path.Combine(_root, "app-*", "ChatApp.exe") } },
    };

    private string AppFolder(string version)
    {
        var dir = Path.Combine(_root, "app-" + version);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "ChatApp.exe"), "");
        return Path.Combine(dir, "ChatApp.exe");
    }

    [Fact]
    public void A_newer_folder_than_the_running_one_is_an_update_ready()
    {
        var running = AppFolder("3.0.9");
        AppFolder("3.0.10");   // 10 is newer than 9, not older as text would sort it
        Assert.Equal("3.0.10", SelfUpdatingApps.FindStaged(Discordish(), _ => new[] { running }));
    }

    [Fact]
    public void Running_the_newest_folder_means_nothing_is_waiting()
    {
        AppFolder("3.0.9");
        var running = AppFolder("3.0.10");
        Assert.Null(SelfUpdatingApps.FindStaged(Discordish(), _ => new[] { running }));
    }

    [Fact]
    public void When_the_app_isnt_running_its_launcher_starts_the_newest_so_nothing_is_waiting()
    {
        AppFolder("3.0.9");
        AppFolder("3.0.10");
        Assert.Null(SelfUpdatingApps.FindStaged(Discordish(), _ => Array.Empty<string>()));
    }

    [Fact]
    public void A_copy_running_from_somewhere_else_doesnt_count()
    {
        AppFolder("3.0.9");
        AppFolder("3.0.10");
        var elsewhere = Path.Combine(Path.GetTempPath(), "other", "app-3.0.1", "ChatApp.exe");
        Assert.Null(SelfUpdatingApps.FindStaged(Discordish(), _ => new[] { elsewhere }));
    }

    [Fact]
    public void A_folder_without_the_program_is_a_half_finished_download_and_ignored()
    {
        var running = AppFolder("3.0.9");
        Directory.CreateDirectory(Path.Combine(_root, "app-3.0.10"));
        Assert.Null(SelfUpdatingApps.FindStaged(Discordish(), _ => new[] { running }));
    }

    // ----- Chrome: new_chrome.exe beside chrome.exe -----

    private CatalogEntry Chromeish() => new()
    {
        Id = "browser", Name = "Browser", Source = "thirdParty", Provider = "winget", WingetId = "Example.Browser",
        SelfUpdates = true, PendingUpdate = SelfUpdatingApps.NewExe,
        Detect = new DetectRule { ExePaths = new[] { Path.Combine(_root, "browser.exe") } },
    };

    private Func<string, string?> Versions(string current, string? waiting) =>
        path => Path.GetFileName(path).StartsWith("new_", StringComparison.OrdinalIgnoreCase) ? waiting : current;

    [Fact]
    public void A_newer_waiting_exe_is_an_update_ready()
    {
        File.WriteAllText(Path.Combine(_root, "browser.exe"), "");
        File.WriteAllText(Path.Combine(_root, "new_browser.exe"), "");
        Assert.Equal("140.0.2.5", SelfUpdatingApps.FindStaged(Chromeish(), fileVersion: Versions("139.0.9.1", "140.0.2.5")));
    }

    [Fact]
    public void A_waiting_exe_that_isnt_newer_is_ignored()
    {
        File.WriteAllText(Path.Combine(_root, "browser.exe"), "");
        File.WriteAllText(Path.Combine(_root, "new_browser.exe"), "");
        Assert.Null(SelfUpdatingApps.FindStaged(Chromeish(), fileVersion: Versions("140.0.2.5", "140.0.2.5")));
    }

    [Fact]
    public void No_waiting_exe_means_nothing_is_waiting()
    {
        File.WriteAllText(Path.Combine(_root, "browser.exe"), "");
        Assert.Null(SelfUpdatingApps.FindStaged(Chromeish(), fileVersion: Versions("139.0.9.1", "140.0.2.5")));
    }

    [Fact]
    public void Apps_without_a_reliable_sign_are_judged_by_versions_alone()
    {
        var launcher = new CatalogEntry { Id = "games", Name = "Games", SelfUpdates = true, Detect = new DetectRule { ExePaths = new[] { Path.Combine(_root, "games.exe") } } };
        File.WriteAllText(Path.Combine(_root, "games.exe"), "");
        File.WriteAllText(Path.Combine(_root, "new_games.exe"), "");
        Assert.Null(SelfUpdatingApps.FindStaged(launcher, _ => throw new InvalidOperationException("not asked"), _ => throw new InvalidOperationException("not asked")));
    }

    // ----- the catalog and the app's rules -----

    private static string RepoFile(string relative, [CallerFilePath] string here = "") =>
        File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", relative))).Replace("\r\n", "\n");

    [Fact]
    public void Only_discord_and_chrome_name_a_sign_of_a_downloaded_update()
    {
        var catalog = JsonSerializer.Deserialize<List<CatalogEntry>>(RepoFile("src/Integra/Assets/catalog.json"), JsonFile.Options)!;
        var signs = catalog.Where(e => e.PendingUpdate.Length > 0).ToDictionary(e => e.Id, e => e.PendingUpdate);
        Assert.Equal(new Dictionary<string, string> { ["chrome"] = SelfUpdatingApps.NewExe, ["discord"] = SelfUpdatingApps.AppFolders }, signs);
        Assert.All(catalog.Where(e => e.PendingUpdate.Length > 0), e => Assert.True(e.SelfUpdates));
    }

    [Fact]
    public void Apps_that_update_themselves_are_never_updated_automatically_or_by_update_all()
    {
        var suite = RepoFile("src/Integra/ViewModels/SuiteManager.cs");
        Assert.Contains("public List<AppItem> UpdatableByIntegra => Updatable.Where(a => a.UpdateAvailable && !a.Entry.SelfUpdates).ToList();", suite);
        Assert.Contains("var eligible = UpdatableByIntegra", suite);
        Assert.DoesNotContain("var eligible = Updatable.ToList()", suite);
    }

    [Fact]
    public void Nothing_is_force_closed_and_the_person_is_asked_first()
    {
        var code = RepoFile("src/Integra/Services/SelfUpdatingApps.cs") + RepoFile("src/Integra/ViewModels/SuiteManager.cs");
        Assert.DoesNotContain(".Kill(", code);
        Assert.DoesNotContain("taskkill", code, StringComparison.OrdinalIgnoreCase);
        foreach (var page in new[] { "src/Integra/Pages/AppsPage.xaml.cs", "src/Integra/Pages/UpdatesPage.xaml.cs" })
        {
            var text = RepoFile(page);
            Assert.Contains("if (item.CanRestartToFinish) await RestartPrompt.RestartIfConfirmedAsync(XamlRoot, Suite, item);", text);
            Assert.DoesNotContain("RestartToFinishUpdateAsync", text);   // only the prompt starts it, after the person agrees
        }
        Assert.Contains("if (await dialog.ShowAsync() == ContentDialogResult.Primary) await suite.RestartToFinishUpdateAsync(item);",
            RepoFile("src/Integra/Pages/RestartPrompt.cs"));
    }

    [Fact]
    public void Up_to_date_is_only_said_when_the_versions_say_so()
    {
        var item = RepoFile("src/Integra/ViewModels/AppItem.cs");
        Assert.Contains("SelfState == SelfUpdateState.Unknown ? \"Updates itself\" : \"Up to date\"", item);
        Assert.Contains("Entry.SelfUpdates ? SelfState == SelfUpdateState.UpdateAvailable", item);
        Assert.Contains("HasWaitingUpdate && !_isKept ? AppStatus.UpdateAvailable", item);
    }
}
