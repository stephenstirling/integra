using System.Runtime.CompilerServices;
using System.Text.Json;
using Integra.Models;
using Integra.Services;
using Xunit;

namespace Integra.Tests;

/// <summary>
/// Automatic, silent updates of third-party apps: off by default, only while the app isn't running, never over an update the
/// app downloaded itself, waiting a day after a failure and stopping after three. All apps and versions here are made up.
/// </summary>
public class ThirdPartyAutoUpdateTests : IDisposable
{
    private readonly Func<string, CancellationToken, Task<Winget.Result>> _original = Winget.Runner;
    private readonly List<string> _calls = new();
    private static readonly DateTimeOffset Now = new(2030, 5, 6, 12, 0, 0, TimeSpan.Zero);

    public void Dispose() => Winget.Runner = _original;

    private void Fake(Func<string, Winget.Result> reply) =>
        Winget.Runner = (args, _) => { _calls.Add(args); return Task.FromResult(reply(args)); };

    private static AutoUpdateCandidate App(bool on = true, bool winget = true, bool available = true, bool ready = false,
        bool running = false, bool admin = false, AutoUpdateFailure? failure = null) =>
        new(on, winget, available, ready, running, admin, failure);

    private static AutoUpdateFailure Failures(int count, TimeSpan ago) =>
        new() { Count = count, LastAttemptUtc = Now - ago, Version = "4.2.0", Error = "The installer stopped." };

    // ----- the setting and each app's switch -----

    [Fact]
    public void It_is_off_by_default() => Assert.False(new AppSettings().AutoUpdateThirdParty);

    [Theory]
    [InlineData(false, null, false)]
    [InlineData(true, null, true)]
    [InlineData(false, true, true)]    // switched on for this app only
    [InlineData(true, false, false)]   // switched off for this app only
    public void Each_app_follows_the_setting_unless_its_own_switch_was_changed(bool allApps, bool? own, bool expected)
    {
        var perApp = new Dictionary<string, bool>();
        if (own is { } o) perApp["player"] = o;
        Assert.Equal(expected, ThirdPartyAutoUpdate.IsOn("player", allApps, perApp));
    }

    [Fact]
    public void Setting_an_app_back_to_the_setting_for_all_makes_it_follow_again()
    {
        var perApp = new Dictionary<string, bool>();
        ThirdPartyAutoUpdate.SetForApp("player", true, allApps: false, perApp);
        Assert.True(perApp["player"]);
        ThirdPartyAutoUpdate.SetForApp("player", false, allApps: false, perApp);
        Assert.Empty(perApp);
        Assert.True(ThirdPartyAutoUpdate.IsOn("player", true, perApp));   // now follows a change of the setting for all
    }

    // ----- what happens at a check -----

    [Fact]
    public void An_app_that_isnt_running_is_updated() => Assert.Equal(AutoUpdateDecision.Update, ThirdPartyAutoUpdate.Decide(App(), Now));

    [Fact]
    public void Nothing_happens_while_it_is_off() => Assert.Equal(AutoUpdateDecision.None, ThirdPartyAutoUpdate.Decide(App(on: false), Now));

    [Fact]
    public void A_running_app_waits_for_the_next_check_and_is_never_closed() =>
        Assert.Equal(AutoUpdateDecision.WaitUntilClosed, ThirdPartyAutoUpdate.Decide(App(running: true), Now));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_update_the_app_downloaded_itself_is_left_for_its_next_start(bool running) =>
        // Even when winget has a newer one too: Integra starts nothing and restarts nothing.
        Assert.Equal(AutoUpdateDecision.LeaveToApp, ThirdPartyAutoUpdate.Decide(App(ready: true, running: running), Now));

    [Fact]
    public void Nothing_to_install_or_no_winget_means_nothing_happens()
    {
        Assert.Equal(AutoUpdateDecision.None, ThirdPartyAutoUpdate.Decide(App(available: false), Now));
        Assert.Equal(AutoUpdateDecision.None, ThirdPartyAutoUpdate.Decide(App(winget: false), Now));
    }

    [Fact]
    public void An_app_installed_for_all_users_is_left_to_the_person() =>
        Assert.Equal(AutoUpdateDecision.NeedsAdministrator, ThirdPartyAutoUpdate.Decide(App(admin: true), Now));

    [Fact]
    public void After_a_failure_it_tries_again_no_sooner_than_a_day_later()
    {
        Assert.Equal(AutoUpdateDecision.TryTomorrow, ThirdPartyAutoUpdate.Decide(App(failure: Failures(1, TimeSpan.FromHours(23))), Now));
        Assert.Equal(AutoUpdateDecision.TryTomorrow, ThirdPartyAutoUpdate.Decide(App(failure: Failures(2, TimeSpan.FromMinutes(5))), Now));
        Assert.Equal(AutoUpdateDecision.Update, ThirdPartyAutoUpdate.Decide(App(failure: Failures(2, TimeSpan.FromHours(25))), Now));
    }

    [Fact]
    public void After_three_failures_it_stops_and_says_so()
    {
        var three = Failures(3, TimeSpan.FromDays(5));
        Assert.Equal(AutoUpdateDecision.Stopped, ThirdPartyAutoUpdate.Decide(App(failure: three), Now));
        var note = ThirdPartyAutoUpdate.Note(AutoUpdateDecision.Stopped, "Player", three);
        Assert.Contains("stopped after 3 failed tries", note);
        Assert.Contains("The installer stopped", note);
    }

    [Fact]
    public void Each_failure_is_counted_with_its_time_and_reason()
    {
        var first = ThirdPartyAutoUpdate.Failed(null, "4.2.0", "code 1", Now);
        var second = ThirdPartyAutoUpdate.Failed(first, "4.2.0", "code 2", Now.AddDays(1));
        Assert.Equal(1, first.Count);
        Assert.Equal(2, second.Count);
        Assert.Equal(Now.AddDays(1), second.LastAttemptUtc);
        Assert.Equal("code 2", second.Error);
    }

    [Theory]
    [InlineData(@"C:\Programs\Player\player.exe", true)]
    [InlineData(@"C:\Programs (x86)\Player\player.exe", true)]
    [InlineData(@"C:\Users\someone\AppData\Local\Player\player.exe", false)]
    [InlineData(null, true)]   // not known where it is: it might need an administrator prompt
    public void Apps_in_protected_folders_need_an_administrator(string? path, bool expected) =>
        Assert.Equal(expected, ThirdPartyAutoUpdate.NeedsAdministrator(path, new[] { @"C:\Programs", @"C:\Programs (x86)" }));

    // ----- winget -----

    [Fact]
    public void The_agreements_are_accepted_only_when_the_person_allowed_it()
    {
        var allowed = Winget.UpgradeArguments("Example.Player", acceptAgreements: true);
        var notAllowed = Winget.UpgradeArguments("Example.Player", acceptAgreements: false);
        Assert.Contains("--accept-package-agreements --accept-source-agreements", allowed);
        Assert.DoesNotContain("agreements", notAllowed);
        Assert.All(new[] { allowed, notAllowed }, a => Assert.Contains("--silent --disable-interactivity", a));
        Assert.StartsWith("upgrade --id Example.Player --exact", allowed);
    }

    [Fact]
    public async Task An_automatic_update_only_upgrades_and_never_installs_a_second_copy()
    {
        Fake(_ => new Winget.Result(unchecked((int)0x8A150014), "No applicable upgrade found."));
        var ex = await Assert.ThrowsAsync<UserFacingException>(() => Winget.UpgradeSilentlyAsync("Example.Player", "Player", true, CancellationToken.None));
        Assert.Single(_calls);
        Assert.StartsWith("upgrade", _calls[0]);
        Assert.Contains("couldn't update Player", ex.Message);
    }

    [Fact]
    public async Task Nothing_left_to_upgrade_counts_as_done()
    {
        Fake(_ => new Winget.Result(Winget.UpdateNotApplicable, ""));
        await Winget.UpgradeSilentlyAsync("Example.Player", "Player", true, CancellationToken.None);
    }

    [Fact]
    public void Updated_automatically_and_failures_read_in_plain_words()
    {
        Assert.Equal("Updated automatically", new ActivityEntry { Kind = ActivityKind.Updated, Automatic = true }.Description);
        Assert.Equal("Automatic update failed: code 1", new ActivityEntry { Kind = ActivityKind.Updated, Automatic = true, Error = "code 1" }.Description);
    }

    // ----- the app's rules, in its own code -----

    private static string RepoFile(string relative, [CallerFilePath] string here = "") =>
        File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", relative))).Replace("\r\n", "\n");

    [Fact]
    public void Automatic_updates_run_after_the_regular_check_and_never_close_an_app()
    {
        var suite = RepoFile("src/Integra/ViewModels/SuiteManager.cs");
        Assert.Contains("if (updateLastChecked) await UpdateThirdPartyAutomaticallyAsync();", suite);
        Assert.Contains("acceptAgreements: CandidateFor(item).On", suite);
        Assert.Contains("Integra.Shell.BatterySaver.IsOn()", suite);
        Assert.Contains("var wait = AutomaticUpdatesWaitReason()", suite);   // metered connections and the chosen hours
        // Integra's own automatic updates leave third-party apps to their own switch.
        Assert.Contains("!item.IsThirdParty && CanUpdateUnattended(item)", suite);
        var section = suite[suite.IndexOf("// ---------- automatic updates of third-party apps ----------", StringComparison.Ordinal)..
                            suite.IndexOf("private static bool CanRestartForUpdate", StringComparison.Ordinal)];
        Assert.DoesNotContain("CloseAsync", section);
        Assert.DoesNotContain("StopAsync", section);
        Assert.DoesNotContain("Open(", section);
        Assert.Contains("Record(item, ActivityKind.Updated, from, to, automatic: true, error: error);", section);
        Assert.Contains("StartupDiagnostics.Write($\"Automatic update of {item.Name} failed: {error}\");", section);
        Assert.Contains("AutoUpdatesFinished?.Invoke", section);
    }

    [Fact]
    public void The_notification_comes_after_and_is_quiet()
    {
        var code = RepoFile("src/Integra/Shell/Notifications.cs");
        Assert.Contains("AfterAutomaticUpdates(report.Updated, report.Failed) is { } request) Show(request, quiet: true);", code);
        Assert.Contains("if (quiet) builder.MuteAudio();", code);
    }

    [Fact]
    public void Settings_and_each_details_page_have_the_switch_with_the_note_about_terms()
    {
        var settings = RepoFile("src/Integra/Pages/SettingsPage.xaml");
        Assert.Contains("Header=\"Update third-party apps automatically\"", settings);
        Assert.Contains("Off by default. Turning it on lets Integra accept each app's installer terms", settings);
        var details = RepoFile("src/Integra/Pages/AppsPage.xaml");
        Assert.Contains("<ToggleSwitch Header=\"Update automatically\" IsOn=\"{x:Bind AutoUpdateOn, Mode=OneWay}\"", details);
        Assert.Contains("Visibility=\"{x:Bind CanChooseAutoUpdate, Mode=OneWay}\"", details);
    }

    [Fact]
    public void Stopped_updates_show_on_the_updates_page_and_count_as_needing_the_person()
    {
        Assert.Contains("Text=\"{x:Bind AutoUpdateNote, Mode=OneWay}\"", RepoFile("src/Integra/Pages/UpdatesPage.xaml"));
        Assert.Contains("item.IsThirdParty ? !item.AutoUpdateOn || item.AutoUpdateNeedsYou", RepoFile("src/Integra/ViewModels/SuiteManager.cs"));
        Assert.Contains("_autoDecision is AutoUpdateDecision.Stopped or AutoUpdateDecision.NeedsAdministrator", RepoFile("src/Integra/ViewModels/AppItem.cs"));
    }

    [Fact]
    public void Old_settings_files_without_the_new_fields_still_load()
    {
        var s = JsonSerializer.Deserialize<AppSettings>("{\"AutoUpdate\":true}", JsonFile.Options)!;
        Assert.False(s.AutoUpdateThirdParty);
        Assert.NotNull(s.ThirdPartyAutoUpdateApps);
        Assert.NotNull(s.ThirdPartyAutoUpdateFailures);
    }
}

/// <summary>Third-party versions are compared like with like, or not at all. All versions here are made up.</summary>
public class VersionMatchTests
{
    [Theory]
    [InlineData("3.0.20", "3.0.21", VersionVerdict.Newer)]
    [InlineData("3.0.21", "3.0.21", VersionVerdict.UpToDate)]
    [InlineData("3.0.22", "3.0.21", VersionVerdict.UpToDate)]
    [InlineData("3.0.21", "4.0.0", VersionVerdict.Newer)]                    // a new major version, numbered the same way
    [InlineData("150.0.7000.10", "150.0.7000.12", VersionVerdict.Newer)]      // the fourth number counts
    [InlineData("150.0.7000.12", "151.0.7100.3", VersionVerdict.Newer)]
    [InlineData("2.0", "2.0.1", VersionVerdict.Newer)]                       // same first number
    [InlineData("2.0.0", "2.0.0.0", VersionVerdict.UpToDate)]
    [InlineData("0.88.0", "1.4.300.0", VersionVerdict.NotComparable)]         // the app's own numbering against the package's
    [InlineData("12.1", "3.2.1.0", VersionVerdict.NotComparable)]
    [InlineData("", "1.2.3", VersionVerdict.Unknown)]
    [InlineData("Unknown", "1.2.3", VersionVerdict.Unknown)]
    [InlineData("1.2.3", null, VersionVerdict.Unknown)]
    public void Versions_compare_only_when_numbered_alike(string? installed, string? latest, VersionVerdict expected) =>
        Assert.Equal(expected, VersionMatch.Compare(installed, latest));

    [Theory]
    [InlineData("0.88.0", "1.4.290.0", "1.4.290.0")]   // winget's own idea of the installed version wins
    [InlineData("0.88.0", "Unknown", "0.88.0")]
    [InlineData("0.88.0", "< 1.4", "0.88.0")]           // a range isn't a version
    [InlineData("0.88.0", null, "0.88.0")]
    [InlineData("0.88.0", "", "0.88.0")]
    public void Wingets_installed_version_is_used_when_it_has_a_plain_one(string app, string? winget, string expected) =>
        Assert.Equal(expected, VersionMatch.Installed(app, winget));

    [Fact]
    public void Like_with_like_turns_a_false_update_into_up_to_date()
    {
        var installed = VersionMatch.Installed("0.88.0", "1.4.300.0");
        Assert.Equal(VersionVerdict.UpToDate, VersionMatch.Compare(installed, "1.4.300.0"));
    }

    [Fact]
    public void An_app_that_updates_itself_with_different_numbering_is_unknown_not_an_update()
    {
        Assert.Equal(SelfUpdateState.Unknown, SelfUpdatingApps.Decide("0.88.0", "1.4.300.0", null, hasWinget: true));
        Assert.Equal(SelfUpdateState.UpdateAvailable, SelfUpdatingApps.Decide("150.0.7000.10", "150.0.7000.12", null, hasWinget: true));
    }

    private static string RepoFile(string relative, [CallerFilePath] string here = "") =>
        File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", relative))).Replace("\r\n", "\n");

    [Fact]
    public void Third_party_apps_offer_and_take_updates_only_when_the_versions_compare()
    {
        var item = RepoFile("src/Integra/ViewModels/AppItem.cs");
        Assert.Contains("Entry.IsThirdParty ? Verdict == VersionVerdict.Newer", item);
        Assert.Contains("SelfUpdatingApps.Decide(ComparedInstalledVersion,", item);
        Assert.Contains("It doesn't offer an update or update it automatically.", item);
        Assert.Contains("Title=\"Versions can't be compared\"", RepoFile("src/Integra/Pages/AppsPage.xaml"));
        Assert.Contains("item.WingetInstalledVersion = release?.Provider == \"winget\"", RepoFile("src/Integra/ViewModels/SuiteManager.cs"));
    }

    // ----- `winget list` -----

    private const string ListHeader = "Name           Id                  Version   Available  Source\n" +
                                      "-----------------------------------------------------------------\n";

    [Fact]
    public void Winget_list_gives_the_installed_and_the_available_version()
    {
        var output = "   - \r \\ \r" + ListHeader + "Sample Player  Example.Player      0.88.0    1.4.300.0  winget\n";
        Assert.Equal(new Winget.Installed("0.88.0", "1.4.300.0"), Winget.ParseList(output, "Example.Player"));
    }

    [Fact]
    public void Winget_list_without_a_newer_version_or_source_column()
    {
        var noSource = "Name           Id                  Version   Available\n" + new string('-', 60) + "\n" +
                       "Sample Player  Example.Player      2.5.1\n";
        Assert.Equal(new Winget.Installed("2.5.1", ""), Winget.ParseList(noSource, "Example.Player"));
        var unknown = ListHeader + "Sample Player  Example.Player      Unknown   2.0.0.42   winget\n";
        Assert.Equal("Unknown", Winget.ParseList(unknown, "Example.Player")!.Version);
    }

    [Fact]
    public void Winget_list_for_something_not_installed_gives_nothing()
    {
        Assert.Null(Winget.ParseList("No installed package found matching input criteria.\n", "Example.Player"));
        Assert.Null(Winget.ParseList(ListHeader + "Other Thing    Example.Other       1.0       1.1        winget\n", "Example.Player"));
    }

    [Fact]
    public async Task Winget_is_asked_about_the_exact_package_only()
    {
        var calls = new List<string>();
        var original = Winget.Runner;
        Winget.Runner = (args, _) => { calls.Add(args); return Task.FromResult(new Winget.Result(0, ListHeader + "Sample Player  Example.Player      0.88.0    1.4.300.0  winget\n")); };
        try
        {
            Assert.Equal("0.88.0", (await Winget.GetInstalledAsync("Example.Player", CancellationToken.None))!.Version);
            Assert.Null(await Winget.GetInstalledAsync("--bad", CancellationToken.None));
            Assert.Equal("list --id Example.Player --exact --source winget --accept-source-agreements --disable-interactivity", Assert.Single(calls));
        }
        finally { Winget.Runner = original; }
    }
}

/// <summary>The link beside an update goes to GitHub only for apps on GitHub; otherwise the app's release notes or website, or none.</summary>
public class ReleaseLinkTests : IDisposable
{
    private readonly Func<string, CancellationToken, Task<Winget.Result>> _original = Winget.Runner;
    public void Dispose() => Winget.Runner = _original;

    private static ReleaseInfo Release(string url, bool website = false) => new() { HtmlUrl = url, LinkIsWebsite = website };

    [Theory]
    [InlineData("https://github.com/example/player/releases/tag/v1.2.0", false, "View release on GitHub")]
    [InlineData("https://github.com/example/player", false, "View on GitHub")]
    [InlineData("https://player.example.com/notes", false, "Release notes")]
    [InlineData("https://player.example.com/", true, "Visit website")]
    [InlineData("http://player.example.com/notes", false, "")]   // not https: no link
    [InlineData("javascript:alert(1)", false, "")]
    [InlineData("", true, "")]
    public void The_link_says_where_it_goes(string url, bool website, string expected)
    {
        Assert.Equal(expected, ReleaseLinks.Text(Release(url, website)));
        Assert.Equal(expected.Length > 0, ReleaseLinks.Address(Release(url, website)) is not null);
    }

    [Fact]
    public void Wingets_release_notes_come_first_then_the_catalogs_then_the_website()
    {
        var entry = new CatalogEntry { Id = "player", Homepage = "https://player.example.com/", ReleaseNotes = "https://player.example.com/notes" };
        Assert.Equal(("https://notes.example.com/1.2", false), ReleaseLinks.ForWinget(entry, "https://notes.example.com/1.2"));
        Assert.Equal(("https://player.example.com/notes", false), ReleaseLinks.ForWinget(entry, ""));
        var noNotes = new CatalogEntry { Id = "player", Homepage = "https://player.example.com/" };
        Assert.Equal(("https://player.example.com/", true), ReleaseLinks.ForWinget(noNotes, ""));
        Assert.Equal("", ReleaseLinks.ForWinget(new CatalogEntry { Id = "player" }, "").Url);
    }

    [Fact]
    public void The_release_notes_link_is_read_from_winget_show()
    {
        Assert.Equal("https://player.example.com/notes/1.2", Winget.ParseReleaseNotesUrl("Version: 1.2\nRelease Notes Url: https://player.example.com/notes/1.2\n"));
        Assert.Equal("", Winget.ParseReleaseNotesUrl("Version: 1.2\nRelease Notes Url: http://player.example.com/notes\n"));
        Assert.Equal("", Winget.ParseReleaseNotesUrl("Version: 1.2\n"));
    }

    [Fact]
    public async Task A_version_from_winget_links_to_the_apps_own_pages()
    {
        Winget.Runner = (_, _) => Task.FromResult(new Winget.Result(0, "Found Player [Example.Player]\nVersion: 1.2.0\n"));
        var entry = new CatalogEntry { Id = "player", Name = "Player", Source = "thirdParty", Provider = "winget", WingetId = "Example.Player", Homepage = "https://player.example.com/" };
        var release = (await ReleaseSource.GetLatestAsync(entry))!;
        Assert.Equal("Visit website", ReleaseLinks.Text(release));
        Assert.Equal("https://player.example.com/", release.HtmlUrl);
    }

    private static string RepoFile(string relative, [CallerFilePath] string here = "") =>
        File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", relative))).Replace("\r\n", "\n");

    [Fact]
    public void No_third_party_app_off_github_links_to_github()
    {
        var catalog = JsonSerializer.Deserialize<List<CatalogEntry>>(RepoFile("src/Integra/Assets/catalog.json"), JsonFile.Options)!;
        foreach (var e in catalog.Where(e => e.IsThirdParty && e.Owner.Length == 0 && e.HasWinget))
        {
            var (url, _) = ReleaseLinks.ForWinget(e, "");
            Assert.True(url.Length > 0, e.Id);
            Assert.DoesNotContain("github.com", url);
        }
        Assert.Equal("https://chromereleases.googleblog.com/", catalog.Single(e => e.Id == "chrome").ReleaseNotes);
    }

    [Fact]
    public void The_updates_row_and_details_page_use_the_fitting_text()
    {
        var updates = RepoFile("src/Integra/Pages/UpdatesPage.xaml");
        var row = updates[..updates.IndexOf("</DataTemplate>", StringComparison.Ordinal)];
        Assert.DoesNotContain("Content=\"View release on GitHub\"", row);
        Assert.Contains("Content=\"{x:Bind ReleaseLinkText, Mode=OneWay}\"\n                                     Visibility=\"{x:Bind HasReleaseLink, Mode=OneWay}\"", row);
        Assert.Contains("Content=\"{x:Bind ReleaseLinkText, Mode=OneWay}\"", RepoFile("src/Integra/Pages/AppsPage.xaml"));
    }
}
