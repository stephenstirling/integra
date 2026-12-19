using System.Runtime.CompilerServices;
using Xunit;

namespace Integra.Tests;

/// <summary>
/// Integra offers its own update on the Updates page like any other app, Check now (button and tray) also checks
/// Integra itself, and every self-update check leaves a line in the log saying what it found.
/// </summary>
public class SelfUpdateOnUpdatesPageTests
{
    private static string RepoFile(string relative, [CallerFilePath] string here = "") =>
        File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", relative))).Replace("\r\n", "\n");

    [Fact]
    public void Check_now_checks_integra_too_from_the_page_and_the_tray()
    {
        Assert.Contains("CheckNow_Click(object sender, RoutedEventArgs e) => await Suite.CheckEverythingNowAsync();",
            RepoFile("src/Integra/Pages/UpdatesPage.xaml.cs"));
        Assert.Contains("() => _ = Suite.CheckEverythingNowAsync(), Enabled: !Suite.IsChecking)", RepoFile("src/Integra/App.xaml.cs"));
        Assert.Contains("public Task CheckEverythingNowAsync() => Task.WhenAll(CheckNowAsync(), CheckSelf?.Invoke() ?? Task.CompletedTask);",
            RepoFile("src/Integra/ViewModels/SuiteManager.cs"));
    }

    [Fact]
    public void The_main_window_connects_its_check_and_install_to_the_updates_page()
    {
        var window = RepoFile("src/Integra/MainWindow.xaml.cs");
        Assert.Contains("App.Suite.CheckSelf = () => _selfUpdating ? Task.CompletedTask : CheckSelfUpdateAsync();", window);
        Assert.Contains("App.Suite.InstallSelf = () => ApplySelfUpdateAsync(automatic: false);", window);
        Assert.Contains("App.Suite.SelfUpdate = _availableSelfUpdate;", window);
    }

    [Fact]
    public void The_updates_page_shows_integra_as_a_row_with_an_update_button()
    {
        var page = RepoFile("src/Integra/Pages/UpdatesPage.xaml");
        Assert.Contains("Visibility=\"{x:Bind Suite.HasSelfUpdate, Mode=OneWay}\"", page);
        Assert.Contains("IsEnabled=\"{x:Bind Suite.CanInstallSelfUpdate, Mode=OneWay}\" Click=\"UpdateIntegra_Click\"", page);
        Assert.Contains("pages:ReleaseNotesView.Markdown=\"{x:Bind Suite.SelfReleaseNotes, Mode=OneWay}\"", page);
        // "Everything is up to date" never shows while Integra itself has an update waiting.
        Assert.Contains("_selfUpdate is null &&", RepoFile("src/Integra/ViewModels/SuiteManager.cs"));
    }

    [Fact]
    public void Every_self_update_check_and_install_is_logged()
    {
        var window = RepoFile("src/Integra/MainWindow.xaml.cs");
        Assert.Contains("Self-update check: Integra {found.Release.Version} is available", window);
        Assert.Contains("Self-update check: no release newer than {AppInfo.Version}", window);
        Assert.Equal(2, window.Split("StartupDiagnostics.Write($\"Self-update check failed").Length - 1);
        Assert.Contains("Self-update: installing Integra {update.Release.Version}", window);
        Assert.Contains("Self-update of Integra {update.Release.Version} failed", window);
    }
}
