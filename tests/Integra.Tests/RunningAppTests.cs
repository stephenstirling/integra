using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using Integra.Models;
using Integra.Services;
using Xunit;

namespace Integra.Tests;

/// <summary>
/// Integra never replaces the files of a running app: each of Stephen Stirling's apps, updated automatically and by a click.
/// A small stand-in program plays the app and its setup in a scratch folder; the person's own programs are never seen,
/// closed or changed. The stand-in setup notes when it finds the app still running, as a real one would break it then.
/// </summary>
public sealed class RunningAppTests : IDisposable
{
    private const string StandInSource = """
        using System; using System.IO; using System.Threading;
        static class StandIn {
            static int Main(string[] a) {
                var exe = System.Reflection.Assembly.GetExecutingAssembly().Location; var dir = Path.GetDirectoryName(exe);
                var app = Environment.GetEnvironmentVariable("STANDIN_APP");
                if (exe.ToLower().Contains("setup")) {
                    Mutex m; if (Mutex.TryOpenExisting(Key(app) + "r", out m)) File.WriteAllText(Path.Combine(app, "REPLACED-WHILE-RUNNING"), "");
                    File.WriteAllText(Path.Combine(app, "version.txt"), "2"); return 0;
                }
                var quit = new EventWaitHandle(false, EventResetMode.ManualReset, Key(dir) + "q");
                if (a.Length > 0 && a[0] == "--quit") { if (!File.Exists(Path.Combine(dir, "busy.txt"))) quit.Set(); return 0; }
                bool made; using (new Mutex(true, Key(dir) + "r", out made)) { File.WriteAllText(Path.Combine(dir, "up.txt"), ""); quit.WaitOne(60000); }
                return 0;
            }
            static string Key(string dir) { return "integra-" + dir.ToLower().Replace('\\', '/'); }
        }
        """;

    /// <summary>For every test in this project: only programs in the temporary folder exist, never the person's own.</summary>
    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void SeeOnlyTestPrograms()
    {
        // The stand-ins carry real apps' names: their lines must not land in the log of the Integra installed on this PC.
        StartupDiagnostics.Initialize(Path.Combine(Path.GetTempPath(), "integra-test-log"));
        RunningApps.List = () => RunningApps.ListPrograms().Where(p => p.Path?.StartsWith(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase) == true).ToList();
    }

    private static readonly Lazy<string> StandIn = new(() =>
    {
        var dir = Directory.CreateTempSubdirectory("integra-standin-").FullName;
        File.WriteAllText(Path.Combine(dir, "s.cs"), StandInSource);
        var csc = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Microsoft.NET\Framework64\v4.0.30319\csc.exe");
        using var p = Process.Start(new ProcessStartInfo(csc, "/nologo /target:winexe /out:standin.exe s.cs") { WorkingDirectory = dir, CreateNoWindow = true, UseShellExecute = false })!;
        p.WaitForExit();
        Assert.Equal(0, p.ExitCode);
        return Path.Combine(dir, "standin.exe");
    });

    private readonly string _work = Directory.CreateTempSubdirectory("integra-running-").FullName;
    private readonly string _root = AppPaths.Root;
    private readonly FakeGitHub _github = new();
    private readonly InstallerService _installer = new();
    private readonly (Func<IReadOnlyList<RunningProgram>>, Func<string, bool>, TimeSpan, Action<string, IReadOnlyList<string>?>) _before =
        (RunningApps.List, AppStopper.IsRunning, RunningApps.CloseLimit, PackagedApp.Start);

    public RunningAppTests()
    {
        AppPaths.Root = Path.Combine(_work, "IntegraData");
        RunningApps.List = () => RunningApps.ListPrograms().Where(p => p.Path?.StartsWith(_work, StringComparison.OrdinalIgnoreCase) == true).ToList();
        AppStopper.IsRunning = name => RunningApps.List().Any(p => p.Name.Equals(Path.GetFileNameWithoutExtension(name), StringComparison.OrdinalIgnoreCase));
        RunningApps.CloseLimit = TimeSpan.FromSeconds(2);
        PackagedApp.Start = (folder, switches) => Process.Start(new ProcessStartInfo(Directory.GetFiles(folder, "*.exe").First(), string.Join(" ", switches!)))!.Dispose();
    }

    public void Dispose()
    {
        foreach (var p in RunningApps.List()) try { using var process = Process.GetProcessById(p.Id); process.Kill(); process.WaitForExit(5000); } catch (Exception e) when (e is ArgumentException or InvalidOperationException) { }
        AppPaths.Root = _root;
        (RunningApps.List, AppStopper.IsRunning, RunningApps.CloseLimit, PackagedApp.Start) = _before;
        GitHubReleaseClient.ResetNetworkForTests();
        Environment.SetEnvironmentVariable("STANDIN_APP", null);
        try { Directory.Delete(_work, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static CatalogEntry Entry(string id)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Integra", "Assets", "catalog.json");
        return JsonSerializer.Deserialize<List<CatalogEntry>>(File.ReadAllText(path), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!.Single(e => e.Id == id);
    }

    private sealed record Setup(CatalogEntry Entry, InstallRecord Record, ReleaseInfo Release, string Folder, string Exe);

    /// <summary>The app as it is on a PC (Porta and Arca unpacked by Integra, Scripta by its setup, Capta as a package) and a newer release.</summary>
    private Setup Installed(string id)
    {
        var entry = Entry(id);
        var portable = id is "porta" or "arca";
        var folder = portable ? Path.Combine(AppPaths.Apps, id, "1.0.0") : Path.Combine(_work, "Programs", entry.Name);
        Directory.CreateDirectory(folder);
        var exe = Path.Combine(folder, entry.Name + ".exe");
        File.Copy(StandIn.Value, exe);
        File.WriteAllText(Path.Combine(folder, "version.txt"), "1");
        Environment.SetEnvironmentVariable("STANDIN_APP", folder);

        var release = Path.Combine(_work, "release");
        Directory.CreateDirectory(release);
        if (portable)
        {
            using var zip = ZipFile.Open(Path.Combine(release, $"{entry.Name}-2.0.0-win-x64.zip"), ZipArchiveMode.Create);
            zip.CreateEntryFromFile(StandIn.Value, entry.Name + ".exe");
        }
        else File.Copy(StandIn.Value, Path.Combine(release, $"{entry.Name}-setup-2.0.0-x64.exe"));
        var info = _github.Add("v2.0.0", release);
        _github.Install();

        return new Setup(entry, new InstallRecord
        {
            Id = id, Version = "1.0.0", Kind = portable ? InstallKind.Portable : InstallKind.Installer, ExeName = entry.Name + ".exe",
            Path = id == "capta" ? folder : exe, StopCommand = portable ? $"{entry.Name}.exe --quit" : null, // Scripta's and Capta's come from the catalog
        }, info, folder, exe);
    }

    private static void Start(string exe)
    {
        Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false })!.Dispose();
        var up = Path.Combine(Path.GetDirectoryName(exe)!, "up.txt");
        for (var i = 0; i < 100 && !File.Exists(up); i++) Thread.Sleep(50);
        Assert.True(File.Exists(up));
    }

    private Task<InstallRecord> Update(Setup s, bool clickedYes, Action<string>? stage = null, bool found = false) =>
        _installer.InstallAsync(s.Entry, s.Release, found ? null : s.Record, new Progress<double>(), stage ?? (_ => { }), CancellationToken.None,
            silent: true, present: s.Record, mayClose: clickedYes || AutoUpdateGate.ClosesAndReturns(s.Entry, s.Record));

    private static bool Runs(Setup s) => RunningApps.IsRunning(s.Entry, s.Record);

    private void AssertUntouched(Setup s)
    {
        Assert.Equal("1", File.ReadAllText(Path.Combine(s.Folder, "version.txt")));
        Assert.False(File.Exists(Path.Combine(s.Folder, "REPLACED-WHILE-RUNNING")));
        Assert.False(Directory.Exists(Path.Combine(AppPaths.Apps, s.Entry.Id, "2.0.0")));
    }

    private static void AssertUpdated(Setup s, InstallRecord record)
    {
        Assert.Equal("2.0.0", record.Version);
        Assert.False(File.Exists(Path.Combine(s.Folder, "REPLACED-WHILE-RUNNING")));
        if (record.Kind == InstallKind.Portable) Assert.True(File.Exists(record.Path));
        else Assert.Equal("2", File.ReadAllText(Path.Combine(s.Folder, "version.txt")));
    }

    [Theory, InlineData("porta"), InlineData("arca"), InlineData("capta"), InlineData("scripta")]
    public async Task A_closed_app_is_updated(string id)
    {
        var s = Installed(id);
        AssertUpdated(s, await Update(s, clickedYes: false));
    }

    [Theory, InlineData("arca"), InlineData("capta"), InlineData("scripta")]
    public async Task An_automatic_update_leaves_a_running_app_alone(string id)
    {
        var s = Installed(id);
        Start(s.Exe);
        Assert.False((await Assert.ThrowsAsync<AppRunningException>(() => Update(s, clickedYes: false))).AskedToClose);
        Assert.True(Runs(s));
        AssertUntouched(s);
    }

    [Fact]
    public async Task An_automatic_update_closes_Porta_first()
    {
        var s = Installed("porta");
        Start(s.Exe);
        var record = await Update(s, clickedYes: false);
        Assert.False(Runs(s));
        AssertUpdated(s, record);
    }

    [Theory, InlineData("porta"), InlineData("arca"), InlineData("capta"), InlineData("scripta")]
    public async Task Close_it_and_update_closes_the_app_before_its_files_change(string id)
    {
        var s = Installed(id);
        Start(s.Exe);
        var stages = new List<string>();
        var record = await Update(s, clickedYes: true, stages.Add);
        Assert.Contains($"Closing {s.Entry.Name}…", stages);
        Assert.False(Runs(s));
        AssertUpdated(s, record);
    }

    [Theory, InlineData("porta"), InlineData("arca"), InlineData("capta"), InlineData("scripta")]
    public async Task An_app_that_stays_open_is_never_forced_or_replaced(string id)
    {
        var s = Installed(id);
        File.WriteAllText(Path.Combine(s.Folder, "busy.txt"), ""); // asking to save, or recording
        Start(s.Exe);
        Assert.True((await Assert.ThrowsAsync<AppRunningException>(() => Update(s, clickedYes: true))).AskedToClose);
        Assert.True(Runs(s));
        AssertUntouched(s);
    }

    [Theory, InlineData("arca"), InlineData("capta"), InlineData("scripta")]
    public async Task An_app_opened_while_the_update_downloads_is_left_alone(string id)
    {
        var s = Installed(id);
        await Assert.ThrowsAsync<AppRunningException>(() => Update(s, clickedYes: false, stage => { if (stage == "Downloading…") Start(s.Exe); }));
        Assert.True(Runs(s));
        AssertUntouched(s);
    }

    [Fact]
    public async Task A_copy_Integra_only_found_is_not_replaced_while_it_runs()
    {
        var s = Installed("scripta");
        Start(s.Exe);
        await Assert.ThrowsAsync<AppRunningException>(() => Update(s, clickedYes: false, found: true));
        AssertUntouched(s);
    }

    [Fact]
    public async Task A_helper_still_running_from_the_apps_folder_counts_as_the_app()
    {
        var s = Installed("scripta");
        var helper = Path.Combine(s.Folder, "runtime", "bin", "javaw.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(helper)!);
        File.Copy(StandIn.Value, helper);
        Start(helper);
        await Assert.ThrowsAsync<AppRunningException>(() => Update(s, clickedYes: false));
        AssertUntouched(s);
    }

    [Fact]
    public void Only_Porta_is_closed_without_asking() =>
        Assert.Equal(["porta"], new[] { "porta", "arca", "capta", "scripta" }.Where(id => AutoUpdateGate.ClosesAndReturns(Entry(id),
            new InstallRecord { Id = id, Path = @"C:\Sample\App.exe", StopCommand = "App.exe --quit" })));

    [Fact]
    public void A_shared_folder_is_never_taken_for_the_apps_own()
    {
        var entry = Entry("scripta");
        var programs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs");
        foreach (var folder in new[] { @"C:\", Environment.GetFolderPath(Environment.SpecialFolder.System), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), programs })
            Assert.Null(RunningApps.Folder(entry, new InstallRecord { Kind = InstallKind.Installer, Path = Path.Combine(folder, "Scripta.exe") }));
        Assert.Equal(Path.Combine(programs, "Scripta"), RunningApps.Folder(entry, new InstallRecord { Kind = InstallKind.Installer, Path = Path.Combine(programs, "Scripta", "Scripta.exe") }));
    }

    [Theory]
    [InlineData(@"C:\Sample\Vendor", "Player", @"C:\Sample\Vendor\Player.exe", true)]
    [InlineData(@"C:\Sample\Vendor", "Service", @"C:\Sample\Vendor\Service.exe", false)]   // runs all day; it isn't the app
    [InlineData(@"C:\Sample\Vendor", "Player", @"C:\Sample\Other\Player.exe", false)]      // someone else's program of that name
    [InlineData(@"C:\Sample\Vendor", "Player", null, true)]                                 // can't be told, so it counts
    public void A_third_party_app_is_its_own_program_in_its_own_folder(string folder, string name, string? path, bool runs)
    {
        RunningApps.List = () => [new RunningProgram(1, name, path)];
        var entry = new CatalogEntry { Id = "player", Name = "Player", Source = "thirdParty" };
        Assert.Equal(runs, RunningApps.IsRunning(entry, new InstallRecord { Kind = InstallKind.Installer, ExeName = "Player.exe", Path = folder + @"\Player.exe" }));
    }

    [Fact]
    public async Task A_same_named_program_from_elsewhere_is_never_asked_to_close()
    {
        var other = Path.Combine(_work, "Elsewhere", "Porta.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(other)!);
        File.Copy(StandIn.Value, other);
        Start(other);
        var record = new InstallRecord { Id = "porta", Kind = InstallKind.Portable, ExeName = "Porta.exe", Path = Path.Combine(AppPaths.Apps, "porta", "1.0.0", "Porta.exe") };
        Assert.False(await RunningApps.CloseAsync(Entry("porta"), record, CancellationToken.None)); // counts as running, so nothing is replaced
        Assert.Single(RunningApps.List());
    }

    [Theory]
    [InlineData(@"C:\Program Files\WindowsApps\Sample.App_1.2.3.0_x64__abc123", "Sample.App_abc123!App")]
    [InlineData(@"C:\Sample\App", null)]
    public void A_package_is_started_by_its_Windows_name(string folder, string? id) => Assert.Equal(id, PackagedApp.Id(folder));
}
