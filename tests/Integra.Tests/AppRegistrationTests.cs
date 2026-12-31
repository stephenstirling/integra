using System.Diagnostics;
using Integra.Models;
using Integra.Services;
using Xunit;

namespace Integra.Tests;

/// <summary>
/// After an install, an update or going back a version, the app points Windows at itself with its registerCommand. Uses a
/// small stand-in program in a throw-away folder, never a real app: that would change what is registered on this PC.
/// </summary>
public sealed class AppRegistrationTests : IDisposable
{
    private const string Command = "StandInApp.exe --register";
    private readonly string _work = Path.Combine(Path.GetTempPath(), "integra-register-" + Guid.NewGuid().ToString("N"));
    private readonly string _originalRoot = AppPaths.Root;
    private readonly Func<bool> _originalIsAdministrator = AppCommand.IsAdministrator;

    public AppRegistrationTests()
    {
        Directory.CreateDirectory(_work);
        AppPaths.Root = Path.Combine(_work, "IntegraData");
        AppCommand.IsAdministrator = () => false; // a build machine runs everything as administrator
    }

    public void Dispose()
    {
        AppPaths.Root = _originalRoot;
        AppCommand.IsAdministrator = _originalIsAdministrator;
        try { Directory.Delete(_work, recursive: true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private string Ran => Path.Combine(_work, "ran.txt");

    /// <summary>A program that notes its folder's name, its switches and Integra's list as it was, then does <paramref name="then"/>.</summary>
    private InstallRecord Install(string version, string? command = Command, string then = "return 0;", InstallKind kind = InstallKind.Portable)
    {
        var dir = Path.Combine(AppPaths.Apps, "standin", version);
        Directory.CreateDirectory(dir);
        var exe = Path.Combine(dir, "StandInApp.exe");
        var source = Path.Combine(_work, "app.cs");
        File.WriteAllText(source, "using System.IO; class P { static int Main(string[] a) { var me = System.Reflection.Assembly.GetExecutingAssembly().Location;" +
            "File.WriteAllText(@\"" + Ran + "\", new DirectoryInfo(Path.GetDirectoryName(me)).Name + \" \" + string.Join(\" \", a)" +
            " + \" listed:\" + File.ReadAllText(@\"" + AppPaths.InstalledFile + "\").Contains(me.Replace(\"\\\\\", \"\\\\\\\\\"))); " + then + " } }");
        var csc = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Microsoft.NET\Framework64\v4.0.30319\csc.exe");
        using var p = Process.Start(new ProcessStartInfo(csc, $"/nologo /out:\"{exe}\" \"{source}\"") { UseShellExecute = false, CreateNoWindow = true })!;
        p.WaitForExit();
        Assert.True(File.Exists(exe), "the stand-in didn't compile");
        return new InstallRecord { Id = "standin", Version = version, Kind = kind, Path = exe, ExeName = "StandInApp.exe", RegisterCommand = command };
    }

    private static Task<int?> RegisterAsync(InstallRecord record) => AppRegistration.SaveAndRegisterAsync(new InstallStore(), record, _ => { });

    [Fact]
    public async Task The_new_version_registers_itself_once_Integras_list_names_it()
    {
        Assert.Equal(0, await RegisterAsync(Install("1.0.0")));
        Assert.Equal("1.0.0 --register listed:True", File.ReadAllText(Ran));
        Assert.Equal(0, await RegisterAsync(Install("1.1.0")));
        Assert.Equal("1.1.0 --register listed:True", File.ReadAllText(Ran));
    }

    [Theory]
    [InlineData(null)]                                  // a version from before it had one: it would just open
    [InlineData("")]
    [InlineData("StandInApp.exe")]                      // no switch: the same
    [InlineData("cmd.exe --register")]                  // only the app's own program
    [InlineData("..\\StandInApp.exe --register")]
    [InlineData("StandInApp.exe --register C:\\Users")] // only plain switches
    [InlineData("StandInApp.exe --register & calc")]
    [InlineData("StandInApp.exe --to=x")]
    public async Task Anything_but_the_apps_own_program_with_plain_switches_is_never_started(string? command)
    {
        var record = Install("1.0.0", command);
        Assert.Null(await RegisterAsync(record));
        Assert.False(File.Exists(Ran));
        Assert.Equal("1.0.0", new InstallStore().Get("standin")!.Version); // the install itself is kept
    }

    [Fact]
    public async Task Never_as_administrator()
    {
        AppCommand.IsAdministrator = () => true;
        Assert.Null(await RegisterAsync(Install("1.0.0")));
        Assert.False(File.Exists(Ran));
    }

    [Fact]
    public async Task A_command_that_fails_or_never_ends_changes_nothing_else()
    {
        Assert.Equal(3, await RegisterAsync(Install("1.0.0", then: "return 3;")));

        var stuck = Install("1.1.0", then: "System.Threading.Thread.Sleep(60000); return 0;");
        new InstallStore().Set(stuck);
        var watch = Stopwatch.StartNew();
        Assert.Null(await AppCommand.RunAsync(stuck.Path, stuck.RegisterCommand, CancellationToken.None, TimeSpan.FromSeconds(2)));
        Assert.InRange(watch.Elapsed.TotalSeconds, 1.5, 20);
        Assert.True(await AppStopper.WaitUntilGoneAsync("StandInApp.exe", TimeSpan.FromSeconds(5)), "it was left running");
    }

    [Fact]
    public async Task A_program_a_setup_installed_must_carry_its_publishers_signature()
    {
        var record = Install("1.0.0", kind: InstallKind.Installer);
        Assert.Null(await RegisterAsync(record)); // no signer known
        record.SignerThumbprint = new string('A', 40);
        Assert.Null(await RegisterAsync(record)); // not signed
        Assert.False(File.Exists(Ran));
    }

    [Fact]
    public void Each_version_keeps_its_own_command_for_going_back()
    {
        var old = Install("1.0.0", command: null);
        old.SignerThumbprint = new string('A', 40);
        var current = Install("1.1.0");
        current.SignerThumbprint = new string('A', 40);
        current.History = InstallerService.HistoryAfterInstall(old, current);
        Assert.Null(Assert.Single(current.History).RegisterCommand);

        var next = Install("1.2.0", "StandInApp.exe --register-again");
        next.History = InstallerService.HistoryAfterInstall(current, next);
        Assert.Equal(new[] { Command, null }, next.History.Select(h => h.RegisterCommand));

        var store = new InstallStore();
        store.Set(next);
        Assert.Equal(Command, new InstallStore().Get("standin")!.History[0].RegisterCommand); // also after a restart
    }
}
