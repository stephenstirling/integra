using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Integra.Services;
using Xunit;

namespace Integra.Tests;

/// <summary>Icons are made for the size they are drawn at, and an updated app starts only after its old copy is gone.</summary>
public class SharpIconAndRestartTests
{
    [Fact]
    public async Task Waits_until_the_old_copy_has_really_gone()
    {
        // A harmless stand-in under a name of its own: Windows' ping, which ends by itself.
        var folder = Directory.CreateTempSubdirectory("integra-gone-");
        var exe = Path.Combine(folder.FullName, "IntegraStandIn.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), exe);
        try
        {
            using var old = Process.Start(new ProcessStartInfo(exe, "-n 4 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true })!;
            Assert.False(await AppStopper.WaitUntilGoneAsync("IntegraStandIn.exe", TimeSpan.FromMilliseconds(300)));
            Assert.True(await AppStopper.WaitUntilGoneAsync("IntegraStandIn.exe", TimeSpan.FromSeconds(30)));
            Assert.True(old.HasExited);
        }
        finally
        {
            try { folder.Delete(recursive: true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    [Fact]
    public void An_update_starts_the_new_copy_only_after_that_wait()
    {
        var suite = Source("ViewModels/SuiteManager.cs");
        int check = suite.IndexOf("var runsNow = await Task.Run(() => RunningApps.IsRunning(item.Entry, record));", StringComparison.Ordinal);
        int start = suite.IndexOf("else if (wasRunning && !runsNow) Reopen(item, record);", StringComparison.Ordinal);
        Assert.True(check > 0 && start > check);
    }

    [Fact]
    public void Every_picture_is_made_for_the_size_its_page_draws()
    {
        Assert.Contains("<shell:AppIcon Grid.Column=\"1\" Picture=\"{x:Bind Picture, Mode=OneWay}\" Size=\"48\"", Source("Pages/AppsPage.xaml"));
        Assert.Contains("<shell:AppIcon Picture=\"{x:Bind Picture, Mode=OneWay}\" Size=\"84\"", Source("Pages/AppsPage.xaml"));
        Assert.Contains("<shell:AppIcon Picture=\"{x:Bind Picture, Mode=OneWay}\" Size=\"48\"", Source("Pages/UpdatesPage.xaml"));
        Assert.Contains("SharpIcon.FromBytes(png, size)", Source("Shell/AppIcon.cs"));
        Assert.Matches("x:Bind IntegraIcon}\" Width=\"48\"", Source("Pages/UpdatesPage.xaml"));
        Assert.Contains("ResolveAsset(\"Assets/Apps/integra.png\"), 48)", Source("Pages/UpdatesPage.xaml.cs"));
        Assert.Contains("ResolveAsset(\"Assets/Apps/integra.png\"), 24)", Source("MainWindow.xaml.cs"));
        // Nothing loads a picture without a size.
        foreach (var file in new[] { "ViewModels/AppItem.cs", "Shell/AppIcon.cs", "Pages/UpdatesPage.xaml.cs", "MainWindow.xaml.cs" })
            Assert.DoesNotMatch(new Regex(@"new BitmapImage\("), Source(file));
    }

    [Fact]
    public void Each_app_has_a_picture_large_enough_for_84_at_150_percent()
    {
        var pictures = Directory.GetFiles(Path.Combine(Root(), "Assets", "Apps"), "*.png", SearchOption.AllDirectories)
            .Where(p => !p.EndsWith("-48.png", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(pictures);
        foreach (var p in pictures)
        {
            var b = File.ReadAllBytes(p); // a PNG's width is at byte 16
            Assert.True((b[16] << 24 | b[17] << 16 | b[18] << 8 | b[19]) >= 126, p);
        }
    }

    [Fact]
    public void The_program_icon_has_a_frame_for_the_tray_and_taskbar_at_100_125_and_150_percent()
    {
        var b = File.ReadAllBytes(Path.Combine(Root(), "Assets", "integra.ico"));
        var sizes = Enumerable.Range(0, b[4]).Select(i => b[6 + 16 * i] == 0 ? 256 : b[6 + 16 * i]).ToHashSet();
        foreach (var size in new[] { 16, 20, 24, 30, 36 }) Assert.Contains(size, sizes);
    }

    private static string Root([CallerFilePath] string here = "") => Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Integra");
    private static string Source(string file) => File.ReadAllText(Path.Combine(Root(), file));
}
