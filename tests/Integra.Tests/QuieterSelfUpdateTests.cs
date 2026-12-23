using System.Runtime.CompilerServices;
using System.Text.Json;
using Integra.Models;
using Integra.Services;
using Xunit;

namespace Integra.Tests;

/// <summary>
/// Integra's own updates don't interrupt: an automatic one waits while the window is open or an install is running and
/// installs when the window is closed to the tray; one the person starts installs at once and reopens on Updates; after
/// any update one line says "Updated to x.y.z"; and a waiting update is offered again after 3 days.
/// </summary>
public class QuieterSelfUpdateTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

    private static string RepoFile(string relative, [CallerFilePath] string here = "") =>
        File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", relative))).Replace("\r\n", "\n");

    // ----- automatic updates -----

    [Fact]
    public void An_automatic_update_waits_while_the_window_is_open()
    {
        Assert.Equal(SelfUpdateStep.WaitForWindow, SelfUpdateTiming.Decide(windowOpen: true, installing: false, waitingSince: null, Now));
        Assert.Equal(SelfUpdateStep.WaitForWindow, SelfUpdateTiming.Decide(true, false, Now.AddDays(-2.9), Now));
    }

    [Fact]
    public void An_automatic_update_waits_while_an_install_is_running_window_open_or_not()
    {
        Assert.Equal(SelfUpdateStep.WaitForInstalls, SelfUpdateTiming.Decide(windowOpen: false, installing: true, null, Now));
        Assert.Equal(SelfUpdateStep.WaitForInstalls, SelfUpdateTiming.Decide(windowOpen: true, installing: true, Now.AddDays(-5), Now));
    }

    [Fact]
    public void With_the_window_closed_to_the_tray_and_nothing_installing_it_installs()
    {
        Assert.Equal(SelfUpdateStep.InstallNow, SelfUpdateTiming.Decide(windowOpen: false, installing: false, null, Now));
        Assert.Equal(SelfUpdateStep.InstallNow, SelfUpdateTiming.Decide(windowOpen: false, installing: false, Now.AddDays(-1), Now));
    }

    [Fact]
    public void After_3_days_with_the_window_open_it_is_offered_again()
    {
        Assert.Equal(TimeSpan.FromDays(3), SelfUpdateTiming.OfferAgainAfter);
        Assert.Equal(SelfUpdateStep.OfferAgain, SelfUpdateTiming.Decide(true, false, Now.AddDays(-3), Now));
        Assert.Equal(SelfUpdateStep.OfferAgain, SelfUpdateTiming.Decide(true, false, Now.AddDays(-10), Now));

        var window = RepoFile("src/Integra/MainWindow.xaml.cs");
        Assert.Contains("case SelfUpdateStep.OfferAgain:", window);
        Assert.Contains("_waitingSince = now; // and again after as long, if it's still open", window);
        Assert.Contains("_waitBarHidden = false;", window); // the bar comes back even if it was hidden with its ✕
    }

    [Fact]
    public void Closing_the_window_to_the_tray_lets_a_waiting_update_install_and_it_starts_back_in_the_tray()
    {
        var window = RepoFile("src/Integra/MainWindow.xaml.cs");
        int hide = window.IndexOf("args.Cancel = true;\n            AppWindow.Hide();", StringComparison.Ordinal);
        int retry = window.IndexOf("if (_availableSelfUpdate is not null && AutoApplies) DispatcherQueue.TryEnqueue(async () => await TryAutoApplyAsync());", StringComparison.Ordinal);
        Assert.True(hide > 0 && retry > hide && retry - hide < 300);
        Assert.Contains("bool windowOpen = AppWindow.IsVisible && App.Suite.Settings.Current.KeepRunningInTray;", window);

        // The silent installer starts Integra back with --minimized, which keeps it in the tray.
        Assert.Contains("Parameters: \"--minimized\"; Flags: nowait; Check: WizardSilent", RepoFile("installer/Integra.iss"));
        Assert.Contains("s.ReopenOnUpdatesNoteUtc = automatic ? null : DateTimeOffset.UtcNow", window);
    }

    [Fact]
    public void A_waiting_update_says_installs_when_you_close_this_window_with_install_now()
    {
        Assert.Equal("Installs when you close this window.", SelfUpdateTiming.WaitingMessage);
        var window = RepoFile("src/Integra/MainWindow.xaml.cs");
        Assert.Contains("SelfUpdateInfoBar.Message = SelfUpdateTiming.WaitingMessage;", window);
        Assert.Contains("var button = new Button { Content = \"Install now\" };\n        button.Click += SelfUpdate_Click;", window);

        // The Updates page row says the same, and its button reads "Install now".
        var suite = RepoFile("src/Integra/ViewModels/SuiteManager.cs");
        Assert.Contains("? $\"You have {AppInfo.Version}. {SelfUpdateTiming.WaitingMessage}\"", suite);
        Assert.Contains("public string SelfUpdateButtonText => _selfUpdateWaiting ? \"Install now\" : \"Update\";", suite);
        Assert.Contains("Content=\"{x:Bind Suite.SelfUpdateButtonText, Mode=OneWay}\"", RepoFile("src/Integra/Pages/UpdatesPage.xaml"));
    }

    // ----- an update the person starts -----

    [Fact]
    public void Update_pressed_by_you_installs_straight_away()
    {
        var window = RepoFile("src/Integra/MainWindow.xaml.cs");
        Assert.Contains("App.Suite.InstallSelf = () => ApplySelfUpdateAsync(automatic: false);", window);
        // The chosen install doesn't go through the waiting rules (TryAutoApplyAsync), only the busy check.
        var install = window[window.IndexOf("private async Task ApplySelfUpdateAsync(bool automatic)", StringComparison.Ordinal)..];
        install = install[..install.IndexOf("\n    }\n", StringComparison.Ordinal)];
        Assert.DoesNotContain("SelfUpdateTiming.Decide", install);
        Assert.Contains("Process.Start(new ProcessStartInfo", install);
    }

    [Fact]
    public void After_an_update_you_started_Integra_reopens_on_the_updates_page()
    {
        Assert.True(SelfUpdateTiming.ReopenOnUpdates(Now.AddMinutes(-2), Now));
        Assert.False(SelfUpdateTiming.ReopenOnUpdates(null, Now));                 // an automatic update: back in the tray
        Assert.False(SelfUpdateTiming.ReopenOnUpdates(Now.AddMinutes(-16), Now));  // an old note, e.g. a failed install
        Assert.False(SelfUpdateTiming.ReopenOnUpdates(Now.AddMinutes(5), Now));    // a clock that went back

        var app = RepoFile("src/Integra/App.xaml.cs");
        int reopen = app.IndexOf("SelfUpdateTiming.ReopenOnUpdates(Suite.Settings.Current.ReopenOnUpdatesNoteUtc, DateTimeOffset.UtcNow))", StringComparison.Ordinal);
        Assert.True(reopen > 0);
        var branch = app[reopen..app.IndexOf("else if", reopen, StringComparison.Ordinal)];
        Assert.Contains("s.ReopenOnUpdatesNoteUtc = null", branch); // used once
        Assert.Contains("window.ShowUpdates();", branch);
        // A failed install clears the note, so a later sign-in doesn't open the window.
        Assert.Contains("if (App.Suite.Settings.Current.ReopenOnUpdatesNoteUtc is not null) App.Suite.Settings.Update(s => s.ReopenOnUpdatesNoteUtc = null);",
            RepoFile("src/Integra/MainWindow.xaml.cs"));
    }

    // ----- "Updated to 0.5.x" -----

    [Fact]
    public void After_any_update_one_line_says_updated_to_with_whats_new()
    {
        Assert.Equal("Updated to 0.5.14", SelfUpdateTiming.UpdatedLine("0.5.13", "0.5.14", firstRun: false));
        Assert.Equal("https://github.com/stephenstirling/integra/releases/tag/v0.5.14", SelfUpdateTiming.ReleasePage("0.5.14"));

        var xaml = RepoFile("src/Integra/MainWindow.xaml");
        Assert.Contains("<HyperlinkButton x:Name=\"UpdatedWhatsNew\" Grid.Column=\"1\" Content=\"What's new\"", xaml);
        Assert.Contains("Click=\"DismissUpdatedLine_Click\"", xaml);
        Assert.Contains("UpdatedWhatsNew.NavigateUri = new Uri(SelfUpdateTiming.ReleasePage(AppInfo.Version));", RepoFile("src/Integra/MainWindow.xaml.cs"));
    }

    [Fact]
    public void The_updated_line_shows_once_and_not_on_a_first_install_or_the_same_version()
    {
        Assert.Null(SelfUpdateTiming.UpdatedLine(null, "0.5.14", firstRun: true));     // a new install
        Assert.Null(SelfUpdateTiming.UpdatedLine("0.5.14", "0.5.14", firstRun: false)); // already seen
        Assert.Null(SelfUpdateTiming.UpdatedLine("0.5.15", "0.5.14", firstRun: false)); // going back to an older version
        // Settings saved by 0.5.13 or older have no version yet: updating from them shows the line.
        Assert.Equal("Updated to 0.5.14", SelfUpdateTiming.UpdatedLine(null, "0.5.14", firstRun: false));

        // Counted as seen once the window comes up, or when hidden with its ✕.
        var window = RepoFile("src/Integra/MainWindow.xaml.cs");
        Assert.Contains("Activated -= Seen;\n            settings.Update(s => s.LastSeenVersion = AppInfo.Version);", window);
        Assert.Contains("UpdatedLine.Visibility = Visibility.Collapsed;\n        App.Suite.Settings.Update(s => s.LastSeenVersion = AppInfo.Version);", window);
    }

    [Fact]
    public void Settings_from_0_5_13_still_load_and_the_new_values_round_trip()
    {
        var old = JsonSerializer.Deserialize<AppSettings>("""{"AutoUpdateIntegra":true,"KeepRunningInTray":true,"StartupDefaultApplied":true}""")!;
        Assert.Null(old.LastSeenVersion);
        Assert.Null(old.ReopenOnUpdatesNoteUtc);

        var saved = new AppSettings { LastSeenVersion = "0.5.14", ReopenOnUpdatesNoteUtc = Now };
        var back = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(saved))!;
        Assert.Equal("0.5.14", back.LastSeenVersion);
        Assert.Equal(Now, back.ReopenOnUpdatesNoteUtc);
    }
}
