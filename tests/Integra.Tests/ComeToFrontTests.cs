using System.Runtime.CompilerServices;
using Xunit;

namespace Integra.Tests;

/// <summary>
/// One click (Porta's "Open Integra's updates", the tray icon, a notification) brings Integra's window to the front,
/// also when Integra was already running in the tray: Windows only lets a window come forward when its program has
/// the right to, so the start that is handed over passes that right on, and the window asks Windows directly.
/// </summary>
public class ComeToFrontTests
{
    private static string RepoFile(string relative, [CallerFilePath] string here = "") =>
        File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", relative))).Replace("\r\n", "\n");

    [Fact]
    public void A_handed_over_start_passes_on_the_right_to_come_to_the_front_before_handing_over()
    {
        var program = RepoFile("src/Integra/Program.cs");
        int allow = program.IndexOf("AllowSetForegroundWindow(instance.ProcessId)", StringComparison.Ordinal);
        int redirect = program.IndexOf("RedirectActivationToAsync", StringComparison.Ordinal);
        Assert.True(allow > 0, "the forwarded start must call AllowSetForegroundWindow for the running copy");
        Assert.True(allow < redirect, "the right must be passed on before the start is handed over");
    }

    [Fact]
    public void Showing_the_window_asks_Windows_to_put_it_in_front_and_logs_whether_it_did()
    {
        var window = RepoFile("src/Integra/MainWindow.xaml.cs");
        var show = window[window.IndexOf("public void ShowAndFocus()", StringComparison.Ordinal)..];
        show = show[..show.IndexOf("\n    }\n", StringComparison.Ordinal)];
        Assert.Contains("AppWindow.Show();", show);
        Assert.Contains("presenter.Restore();", show);   // minimised
        Assert.Contains("SetForegroundWindow(hwnd)", show); // behind other windows
        Assert.Contains("StartupDiagnostics.Write(", show);
        // The Updates page, the tray icon and notifications all come through it.
        Assert.Contains("ShowAndFocus();\n        Nav.SelectedItem = UpdatesItem;", window);
        var app = RepoFile("src/Integra/App.xaml.cs");
        Assert.Contains("public void ShowWindow() => MainWindow?.ShowAndFocus();", app);
        Assert.Contains("_tray.Clicked += (_, _) => ShowWindow();", app);
        Assert.Contains("new(\"Open Integra\", ShowWindow)", app);
    }
}
