using System.Diagnostics;
using System.Text.Json;
using Integra.Models;
using Integra.Services;
using Xunit;

namespace Integra.Tests;

/// <summary>
/// Uninstalling runs the app's own cleanup before its folder goes. Uses a small stand-in program in a throw-away folder,
/// never Porta itself: closing or cleaning up "Porta" would reach the copy installed on this PC.
/// </summary>
public sealed class AppUninstallCleanupTests : IDisposable
{
    private readonly string _work = Path.Combine(Path.GetTempPath(), "integra-cleanup-" + Guid.NewGuid().ToString("N"));
    private readonly string _originalRoot = AppPaths.Root;
    private readonly Func<bool> _originalIsAdministrator = AppCommand.IsAdministrator;

    private static readonly CatalogEntry App = new()
    {
        Id = "standin", Name = "Stand-in", UninstallCommand = "StandInApp.exe --uninstall-cleanup", UninstallCommandSince = "0.5.7",
    };

    public AppUninstallCleanupTests()
    {
        Directory.CreateDirectory(_work);
        AppPaths.Root = Path.Combine(_work, "IntegraData");
        AppCommand.IsAdministrator = () => false; // a build machine runs everything as administrator
    }

    public void Dispose()
    {
        AppPaths.Root = _originalRoot;
        AppCommand.IsAdministrator = _originalIsAdministrator;
        try { Directory.Delete(_work, recursive: true); } catch (IOException) { }
    }

    private string Ran => Path.Combine(_work, "ran.txt");

    /// <summary>"Installs" a program that writes its switches to ran.txt and exits with a code. Built with the compiler Windows ships.</summary>
    private InstallRecord Install(string version, int exitCode = 0)
    {
        var dir = Path.Combine(AppPaths.Apps, App.Id, version);
        Directory.CreateDirectory(dir);
        var exe = Path.Combine(dir, "StandInApp.exe");
        var source = Path.Combine(_work, "app.cs");
        File.WriteAllText(source, "class P { static int Main(string[] a) { System.IO.File.WriteAllText(@\"" + Ran +
                                  "\", string.Join(\" \", a)); return " + exitCode + "; } }");
        var csc = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Microsoft.NET\Framework64\v4.0.30319\csc.exe");
        using var p = Process.Start(new ProcessStartInfo(csc, $"/nologo /out:\"{exe}\" \"{source}\"") { UseShellExecute = false, CreateNoWindow = true })!;
        p.WaitForExit();
        Assert.True(File.Exists(exe), "the stand-in didn't compile");
        return new InstallRecord { Id = App.Id, Version = version, Kind = InstallKind.Portable, Path = exe, ExeName = "StandInApp.exe" };
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)] // a cleanup that fails never blocks the uninstall
    public async Task Uninstalling_runs_the_cleanup_then_removes_the_folder(int exitCode)
    {
        var record = Install("0.5.7", exitCode);
        await new InstallerService().UninstallAsync(App, record, _ => { }, CancellationToken.None);
        Assert.Equal("--uninstall-cleanup", File.ReadAllText(Ran));
        Assert.False(Directory.Exists(Path.Combine(AppPaths.Apps, App.Id)));
    }

    [Fact]
    public async Task An_older_version_is_removed_without_being_started()
    {
        var record = Install("0.5.6");
        await new InstallerService().UninstallAsync(App, record, _ => { }, CancellationToken.None);
        Assert.False(File.Exists(Ran));
        Assert.False(Directory.Exists(Path.Combine(AppPaths.Apps, App.Id)));
    }

    [Theory]
    [InlineData("0.5.6", "StandInApp.exe --uninstall-cleanup", false)]
    [InlineData("0.5.7", "StandInApp.exe --uninstall-cleanup", true)]
    [InlineData("0.5.10", "StandInApp.exe --uninstall-cleanup", true)]
    [InlineData("1.0.0", "StandInApp.exe --uninstall-cleanup", true)]
    [InlineData("", "StandInApp.exe --uninstall-cleanup", false)]
    [InlineData("0.5.7", "", false)]
    [InlineData("0.5.7", "StandInApp.exe", false)]                      // would just start the app
    [InlineData("0.5.7", "cmd.exe --uninstall-cleanup", false)]         // only the app's own exe
    [InlineData("0.5.7", "StandInApp.exe --cleanup C:\\Users", false)]  // only plain switches
    public void Only_a_version_that_knows_it_and_only_the_apps_own_exe(string version, string command, bool runs)
    {
        var entry = new CatalogEntry { Id = "standin", UninstallCommand = command, UninstallCommandSince = "0.5.7" };
        var record = new InstallRecord { Version = version, Kind = InstallKind.Portable, Path = @"C:\Apps\StandInApp.exe" };
        Assert.Equal(runs, AppUninstallCleanup.Switches(entry, record) is not null);
        record.Kind = InstallKind.Installer; // has an uninstaller of its own
        Assert.Null(AppUninstallCleanup.Switches(entry, record));
    }

    [Fact]
    public void The_catalogue_has_it_for_Porta_and_Arca_from_the_version_that_knows_it_and_for_no_other_app()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Integra", "Assets", "catalog.json")));
        var with = doc.RootElement.EnumerateArray().Where(e => e.TryGetProperty("uninstallCommand", out _))
            .Select(e => $"{e.GetProperty("id")}: {e.GetProperty("uninstallCommand")} since {e.GetProperty("uninstallCommandSince")}");
        Assert.Equal(new[] { "porta: Porta.exe --uninstall-cleanup since 0.5.7", "arca: Arca.exe --unregister since 0.2.0" }, with);
    }
}
