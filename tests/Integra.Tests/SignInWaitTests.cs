using System.Runtime.CompilerServices;
using Integra.Services;
using Xunit;

namespace Integra.Tests;

/// <summary>Started at sign-in, Integra waits about a minute before its update checks; opened by hand it checks at once.</summary>
public class SignInWaitTests
{
    [Fact]
    public void Only_a_quiet_start_waits()
    {
        Assert.Equal(TimeSpan.FromSeconds(60), SignInWait.For(["Integra.exe", "--minimized"], opensUpdates: false).Length);
        Assert.Equal(TimeSpan.Zero, SignInWait.For(["Integra.exe"], opensUpdates: false).Length);
        Assert.Equal(TimeSpan.Zero, SignInWait.For(["Integra.exe", "--updates"], opensUpdates: false).Length);
        Assert.Equal(TimeSpan.Zero, SignInWait.For(["Integra.exe", "--minimized"], opensUpdates: true).Length); // back after an update the person started
    }

    [Fact]
    public async Task Without_a_wait_the_checks_start_at_once_and_a_wait_runs_out_by_itself()
    {
        Assert.True(new SignInWait(TimeSpan.Zero).WaitAsync().IsCompleted);
        await new SignInWait(TimeSpan.FromMilliseconds(50)).WaitAsync().WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Opening_the_window_ends_the_wait()
    {
        var wait = new SignInWait(TimeSpan.FromHours(1));
        var checks = wait.WaitAsync();
        Assert.False(checks.IsCompleted);
        wait.End();
        wait.End(); // opened again: nothing more to end
        await checks.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void Both_checks_come_after_the_wait_and_showing_the_window_ends_it()
    {
        var suite = Source("ViewModels", "SuiteManager.cs");
        var start = suite[suite.IndexOf("public async Task InitializeAsync(", StringComparison.Ordinal)..];
        Assert.True(start.IndexOf("await beforeChecks();", StringComparison.Ordinal) is > 0 and var wait
            && wait < start.IndexOf("await CheckNowAsync();", StringComparison.Ordinal));

        var window = Source("MainWindow.xaml.cs");
        Assert.True(window.IndexOf("await App.Suite.InitializeAsync(DispatcherQueue, WaitAtSignInAsync);", StringComparison.Ordinal)
            < window.IndexOf("        await CheckSelfUpdateAsync();\n        StartupDiagnostics", StringComparison.Ordinal));
        var show = window[window.IndexOf("public void ShowAndFocus()", StringComparison.Ordinal)..];
        Assert.Contains("_signInWait.End();", show[..show.IndexOf("\n    }", StringComparison.Ordinal)]);
    }

    private static string Source(params string[] file) => File.ReadAllText(Path.Combine([Here(), "..", "..", "src", "Integra", .. file])).Replace("\r\n", "\n");
    private static string Here([CallerFilePath] string here = "") => Path.GetDirectoryName(here)!;
}
