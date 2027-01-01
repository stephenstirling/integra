using System.Globalization;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Integra.Models;
using Integra.Services;
using Xunit;

namespace Integra.Tests;

/// <summary>0.6.0: accent color, details panel, reasons on disabled buttons, Settings with search, and the look when Updates opens.</summary>
public class Integra060Tests
{
    private static string RepoFile(string relative, [CallerFilePath] string here = "") =>
        File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", relative))).Replace("\r\n", "\n");

    // ----- accent -----

    [Fact]
    public void Integras_color_is_the_logos_blue_and_is_the_default()
    {
        Assert.Equal(AccentChoice.Integra, new AppSettings().AccentColor);
        Assert.Equal(AccentChoice.Integra, System.Text.Json.JsonSerializer.Deserialize<AppSettings>("{}")!.AccentColor);
        Assert.Equal(Rgb.From(0x3B6FE0), AccentPalette.For(null, light: true).Fill);
        Assert.Equal(Rgb.From(0x3B6FE0), AccentPalette.For(null, light: false).Fill);
    }

    public static TheoryData<int> Accents => new() { -1, 0x0078D4, 0xE81123, 0xFFB900, 0xFFFFFF, 0x000000, 0x4A5459, 0x00CC6A, 0x767676 };

    [Theory, MemberData(nameof(Accents))]
    public void Every_accent_can_be_read_in_dark_and_light(int windows)
    {
        foreach (var light in new[] { false, true })
        {
            var p = AccentPalette.For(windows < 0 ? null : Rgb.From(windows), light);
            Assert.True(Rgb.Contrast(p.Fill, p.OnFill) >= 4.5, "button text");
            foreach (var back in AccentPalette.Backgrounds(light))
            {
                Assert.True(Rgb.Contrast(p.Text, back) >= 4.5, $"link {p.Text} on {back}");
                Assert.True(Rgb.Contrast(p.Mark, back) >= 3, $"switch {p.Mark} on {back}");
            }
        }
    }

    [Fact]
    public void High_contrast_is_never_recolored_and_status_colors_are_left_alone()
    {
        var code = RepoFile("src/Integra/Shell/Accent.cs");
        Assert.DoesNotContain("\"HighContrast\"", code);
        foreach (var status in new[] { "SystemFillColorSuccess", "SystemFillColorCaution", "SystemFillColorCritical" }) Assert.DoesNotContain(status, code);
        Assert.Contains(".HighContrast)", RepoFile("src/Integra/MainWindow.xaml.cs"));
    }

    // ----- dates -----

    private static readonly DateTimeOffset Nov = new(2026, 11, 3, 12, 0, 0, TimeSpan.Zero), Dec = new(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);
    private static InstallRecord Record(DateTimeOffset at, DateTimeOffset? first = null, string origin = "") => new() { Id = "porta", InstalledAt = at, FirstInstalledAt = first, Origin = origin };
    private static ActivityEntry Entry(ActivityKind kind, DateTimeOffset when, string? error = null, string id = "porta") => new() { AppId = id, Kind = kind, When = when, Error = error };

    [Fact]
    public void The_first_install_is_kept_through_updates()
    {
        var installed = Record(Nov);
        installed.FirstInstalledAt = AppFacts.FirstInstalledAfter(null, installed, []);
        var updated = Record(Dec);
        updated.FirstInstalledAt = AppFacts.FirstInstalledAfter(installed, updated, []);
        Assert.Equal(Nov, updated.FirstInstalledAt);
        Assert.Equal(Dec, AppFacts.LastUpdated(updated, updated.FirstInstalledAt));
        Assert.Null(AppFacts.LastUpdated(installed, installed.FirstInstalledAt)); // never updated yet
    }

    [Fact]
    public void An_app_from_before_uses_the_activity_list_or_says_nothing()
    {
        ActivityEntry[] list = [Entry(ActivityKind.Updated, Dec), Entry(ActivityKind.Installed, Nov.AddDays(2), "it failed"), Entry(ActivityKind.Installed, Nov), Entry(ActivityKind.Installed, Nov.AddDays(-9), id: "arca")];
        Assert.Equal(Nov, AppFacts.FirstInstalled(Record(Dec), list));
        Assert.Null(AppFacts.FirstInstalled(Record(Dec), [Entry(ActivityKind.Updated, Dec)]));
        // An unknown date stays unknown: an update must not pass for the first install.
        Assert.Null(AppFacts.FirstInstalledAfter(Record(Nov), Record(Dec), []));
        // Removed and installed again: only the present installation counts.
        Assert.Equal(Dec, AppFacts.FirstInstalled(Record(Dec), [Entry(ActivityKind.Installed, Dec), Entry(ActivityKind.Uninstalled, Nov.AddDays(1)), Entry(ActivityKind.Installed, Nov)]));
    }

    [Fact]
    public void An_app_installed_outside_integra_shows_no_dates()
    {
        var found = Record(Dec, Nov, InstallRecord.DetectedOrigin);
        Assert.Null(AppFacts.FirstInstalled(found, [Entry(ActivityKind.Installed, Nov)]));
        Assert.Null(AppFacts.LastUpdated(found, null));
    }

    [Theory]
    [InlineData(true, true, true, "Nobody: kept on this version")]
    [InlineData(false, true, true, "The app itself")]
    [InlineData(false, false, true, "Integra, automatically")]
    [InlineData(false, false, false, "You: click Update")]
    public void Who_handles_updates_is_one_of_four(bool kept, bool self, bool automatic, string expected) =>
        Assert.Equal(expected, AppFacts.UpdatesHandledBy(kept, self, automatic));

    [Fact]
    public void Days_read_as_month_day_year() => Assert.Equal("Dec 31, 2026", AppFacts.Day(Dec, CultureInfo.GetCultureInfo("en-US")));

    // ----- why a button can't be used -----

    [Fact]
    public void Every_disabled_state_has_a_reason_and_an_enabled_button_has_none()
    {
        foreach (var bits in Enumerable.Range(0, 32))
        {
            bool B(int n) => (bits >> n & 1) == 1;
            Assert.NotEmpty(ButtonReasons.Primary(false, B(0), B(1), B(2), B(3), B(4)));
            Assert.Empty(ButtonReasons.Primary(true, B(0), B(1), B(2), B(3), B(4)));
            Assert.NotEmpty(ButtonReasons.Open(false, B(0), B(1)));
            Assert.NotEmpty(ButtonReasons.Remove(false, B(0)));
            Assert.NotEmpty(ButtonReasons.Keep(false, B(0)));
            Assert.NotEmpty(ButtonReasons.UpdateAll(false, B(0)));
            if (B(0) || !B(1) || !B(2)) Assert.NotEmpty(ButtonReasons.RollBack(B(0), B(1), B(2)));
        }
        Assert.Equal(ButtonReasons.InstallFirst, ButtonReasons.Open(false, busy: false, installed: false));
        Assert.Equal(ButtonReasons.UpToDate, ButtonReasons.Primary(false, false, true, false, false, false));
        Assert.Empty(ButtonReasons.RollBack(current: false, signed: true, present: true));
    }

    [Theory]
    [InlineData("AppsPage")]
    [InlineData("UpdatesPage")]
    [InlineData("SettingsPage")]
    public void Every_button_a_page_can_disable_sits_in_a_frame_that_says_why(string page)
    {
        var xaml = Regex.Replace(RepoFile($"src/Integra/Pages/{page}.xaml"), "<shell:Why.*?</shell:Why>", "", RegexOptions.Singleline);
        Assert.DoesNotContain(Regex.Matches(xaml, "<Button\\b[^>]*>").Select(m => m.Value), b => b.Contains("IsEnabled="));
        Assert.DoesNotContain("x:Name=\"RemoveTokenButton\"", xaml);
    }

    [Fact]
    public void The_reason_reaches_the_mouse_the_keyboard_and_a_screen_reader()
    {
        var code = RepoFile("src/Integra/Shell/Why.cs");
        Assert.Contains("ToolTipService.SetToolTip(this,", code);
        Assert.Contains("button.AllowFocusWhenDisabled = true;", code);
        Assert.Contains("AutomationProperties.SetHelpText(button, reason);", code);
    }

    // ----- shortcuts and the details panel -----

    [Fact]
    public void A_page_with_shortcuts_shows_no_floating_label_and_names_ctrl_f_in_its_search_box()
    {
        foreach (var page in new[] { "AppsPage", "UpdatesPage", "SettingsPage" })
        {
            var xaml = RepoFile($"src/Integra/Pages/{page}.xaml");
            if (!xaml.Contains("<KeyboardAccelerator ")) continue;
            Assert.Contains("KeyboardAcceleratorPlacementMode=\"Hidden\"", xaml);
            if (!xaml.Contains("Key=\"F\" Modifiers=\"Control\"")) continue;
            Assert.Contains("x:Name=\"SearchKeys\" Text=\"Ctrl+F\"", xaml);
            Assert.Contains("AutomationProperties.AcceleratorKey=\"Ctrl+F\"", xaml);
        }
        Assert.DoesNotContain("<KeyboardAccelerator ", RepoFile("src/Integra/MainWindow.xaml"));
    }

    [Fact]
    public void A_closed_message_in_the_details_panel_leaves_no_gap()
    {
        var bars = Regex.Matches(RepoFile("src/Integra/Pages/AppsPage.xaml"), "<InfoBar\\b[^>]*>").Select(m => m.Value).ToList();
        Assert.NotEmpty(bars);
        Assert.All(bars, bar => Assert.Equal(Regex.Match(bar, "IsOpen=(\"[^\"]+\")").Groups[1].Value, Regex.Match(bar, "Visibility=(\"[^\"]+\")").Groups[1].Value));
    }

    // ----- settings -----

    [Theory]
    [InlineData("metered", true)]
    [InlineData("  CONNECTION   wait ", true)]
    [InlineData("isn’t", true)]
    [InlineData("updates metered", true)]
    [InlineData("metered dark", false)]
    public void Settings_search_finds_every_word_in_any_order(string query, bool found) =>
        Assert.Equal(found, SettingsSearch.Matches(query, "Wait for a connection that isn't metered", "For automatic updates only.", "", "Updates"));

    [Fact]
    public void Every_setting_is_still_there_in_six_sections()
    {
        var xaml = RepoFile("src/Integra/Pages/SettingsPage.xaml");
        Assert.Equal(["Appearance", "Updates", "Startup and notifications", "Third-party apps", "GitHub access", "Help and about"],
            Regex.Matches(xaml, "<StackPanel Spacing=\"6\" Tag=\"([^\"]+)\"").Select(m => m.Groups[1].Value));
        var code = RepoFile("src/Integra/Pages/SettingsPage.xaml.cs");
        foreach (var (control, setting) in new[] { ("ThemeBox", "Theme"), ("AccentBox", "AccentColor"), ("AutoSwitch", "AutoUpdate"), ("AutoSelfSwitch", "AutoUpdateIntegra"), ("IntervalBox", "CheckIntervalHours"),
            ("WindowSwitch", "UpdateWindowStart"), ("WindowEndBox", "UpdateWindowEnd"), ("MeteredSwitch", "AvoidMeteredConnections"), ("StartupSwitch", "StartWithWindows"), ("MinimizedSwitch", "StartMinimized"),
            ("TraySwitch", "KeepRunningInTray"), ("NotifySwitch", "ShowNotifications"), ("ThirdPartySwitch", "ShowThirdParty"), ("AutoThirdPartySwitch", "AutoUpdateThirdParty") })
        {
            Assert.Contains($"x:Name=\"{control}\"", xaml);
            Assert.Matches($@"{control}\.(IsOn|SelectedIndex) = [^;]*s\.{setting}", code);   // shows the saved value
            Assert.Matches($@"s\.{setting} = ", code);                                        // and saves a new one
        }
    }

    // ----- Capta's Open button, and test builds -----

    [Fact]
    public void An_app_whose_setup_installed_a_windows_package_can_be_opened()
    {
        var root = Path.Combine(Path.GetTempPath(), "integra-package-" + Guid.NewGuid().ToString("N"));
        var package = Directory.CreateDirectory(Path.Combine(root, "Example.Sample_1.2.3.0_x64__abc123")).FullName;
        var plain = Directory.CreateDirectory(Path.Combine(root, "Sample")).FullName;
        try
        {
            InstallRecord At(string path) => new() { Id = "sample", Kind = InstallKind.Installer, Path = path };
            Assert.Equal("Example.Sample_abc123!App", InstallerService.PackageTarget(At(package)));
            Assert.True(InstallerService.CanOpen(At(package)));
            Assert.False(InstallerService.CanOpen(At(plain)));
            Assert.False(InstallerService.CanOpen(At(package + "gone")));
        }
        finally { Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData(@"C:\Sample\integra\src\Integra\bin\Test\", true)]
    [InlineData(@"C:\Sample\Programs\Integra\", false)]
    public void Only_a_build_folder_copy_leaves_the_sign_in_entry_alone(string folder, bool test)
    {
        Assert.Equal(test, StartupService.IsTestBuild(folder));
        Assert.Contains("{\n        if (IsTestBuild(AppContext.BaseDirectory)) return;", RepoFile("src/Integra/Services/StartupService.cs"));
    }

    // ----- opening the Updates page -----

    [Fact]
    public void Opening_updates_looks_only_after_fifteen_minutes()
    {
        Assert.True(PageCheck.IsDue(null, null, Dec));
        Assert.False(PageCheck.IsDue(Dec.AddMinutes(-14), null, Dec));
        Assert.True(PageCheck.IsDue(Dec.AddMinutes(-16), null, Dec));
        Assert.False(PageCheck.IsDue(Dec.AddHours(-9), Dec.AddMinutes(-3), Dec));
        Assert.False(PageCheck.IsDue(Dec.AddMinutes(-3), Dec.AddHours(-9), Dec));
        Assert.True(PageCheck.IsDue(Dec.AddHours(2), null, Dec));
    }

    [Fact]
    public void A_look_installs_nothing_and_leaves_the_regular_checks_time_alone()
    {
        var suite = RepoFile("src/Integra/ViewModels/SuiteManager.cs");
        Assert.Contains("CheckItemsAsync(Apps.ToList(), updateLastChecked: false, lookOnly: true), LookSelf?.Invoke()", suite);
        Assert.Contains("if (lookOnly) _lastLook = DateTimeOffset.UtcNow;\n            else if (items.Any(a => a.Check != CheckState.Failed))", suite);
        // Nor may the timer that retries waiting updates pick up what only a look has seen.
        Assert.Equal(2, suite.Split("!_seenOnlyByLook.Contains(AutoKey(").Length - 1);
        var window = RepoFile("src/Integra/MainWindow.xaml.cs");
        var look = window[window.IndexOf("private async Task LookForSelfUpdateAsync()", StringComparison.Ordinal)..window.IndexOf("private void ShowManualOffer()", StringComparison.Ordinal)];
        foreach (var never in new[] { "TryAutoApplyAsync", "ApplySelfUpdateAsync", "_nextSelfCheck", "_availableSelfUpdate =" }) Assert.DoesNotContain(never, look);
    }
}

/// <summary>"Merged, not released yet" is only for someone whose saved token may release the app.</summary>
public class WhoSeesMergedTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "integra-who-" + Guid.NewGuid().ToString("N"));
    private readonly string _oldRoot = AppPaths.Root;

    private sealed class Answer(string json, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public int Requests;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests++;
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(json) });
        }
    }

    public WhoSeesMergedTests()
    {
        AppPaths.Root = _root;
        GitHubAccess.Protect = b => b.Select(x => (byte)(x ^ 0x5A)).ToArray();
        GitHubAccess.Unprotect = GitHubAccess.Protect;
        GitHubAccess.ForgetCacheForTests();
    }

    public void Dispose()
    {
        GitHubReleaseClient.ResetNetworkForTests();
        AppPaths.Root = _oldRoot;
        GitHubAccess.ForgetCacheForTests();
        try { Directory.Delete(_root, true); } catch { }
    }

    private static readonly CatalogEntry App = new() { Id = "x", Name = "X", Owner = "o", Repo = "r", Source = "suite", Provider = "github" };

    [Theory]
    [InlineData(false, """{"permissions":{"admin":true,"push":true}}""", 200, false, 0)]  // no token: not even asked
    [InlineData(true, """{"permissions":{"admin":false,"push":false,"pull":true}}""", 200, false, 1)] // someone else's token
    [InlineData(true, """{"name":"r"}""", 200, false, 1)]
    [InlineData(true, """{"message":"Bad credentials"}""", 401, false, 1)]
    [InlineData(true, """{"permissions":{"admin":true,"push":true}}""", 200, true, 1)]
    public async Task Only_a_saved_token_that_may_release_shows_it(bool token, string answer, int status, bool sees, int asked)
    {
        if (token) GitHubAccess.Save("sample-token");
        var github = new Answer(answer, (HttpStatusCode)status);
        GitHubReleaseClient.UseHandlerForTests(github);
        Assert.Equal(sees, await GitHubReleaseClient.CanReleaseAsync(App));
        Assert.Equal(asked, github.Requests);
    }

    [Fact]
    public async Task A_token_never_shows_it_for_a_third_party_app()
    {
        GitHubAccess.Save("sample-token");
        var github = new Answer("""{"permissions":{"admin":true,"push":true}}""");
        GitHubReleaseClient.UseHandlerForTests(github);
        Assert.False(await GitHubReleaseClient.CanReleaseAsync(new CatalogEntry { Id = "y", Name = "Y", Owner = "o", Repo = "y", Source = "thirdParty", Provider = "github" }));
        Assert.Equal(0, github.Requests);
    }
}
