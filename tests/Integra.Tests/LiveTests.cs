using System.Text.Json;
using Integra.Models;
using Integra.Services;
using Xunit;
using Xunit.Abstractions;

namespace Integra.Tests;

/// <summary>Against the real GitHub. Run with INTEGRA_LIVE=1 and INTEGRA_FIXTURES set. Installs and removes Porta in a temporary folder.</summary>
public class LiveTests : IsolatedInstallTest
{
    private const string RealPortaThumbprint = "D341E7E329C364E1F5C20FD39D1A6536FE31DD10";
    private readonly ITestOutputHelper _out;

    public LiveTests(ITestOutputHelper output) => _out = output;

    private static async Task<ReleaseInfo> RealReleaseAsync(string tag)
    {
        GitHubReleaseClient.ResetNetworkForTests();
        using var http = new HttpClient();
        http.DefaultRequestHeaders.UserAgent.ParseAdd(AppInfo.UserAgent);
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        var json = await http.GetStringAsync($"https://api.github.com/repos/stephenstirling/porta/releases/tags/{tag}");
        using var doc = JsonDocument.Parse(json);
        return GitHubReleaseClient.Parse(doc.RootElement);
    }

    [LiveFact]
    public async Task Real_v0_1_0_installs_runs_refuses_a_live_update_then_updates_and_uninstalls()
    {
        // 1. The real release as GitHub publishes it. v0.1.0 predates integra-app.json and --quit.
        var v010 = await RealReleaseAsync("v0.1.0");
        Assert.DoesNotContain(v010.Assets, a => a.Name == ReleaseManifest.FileName);
        var latest = await GitHubReleaseClient.GetLatestAsync(Fx.Porta);
        _out.WriteLine($"Latest real release: {latest?.Tag}");

        var record = await InstallAsync(v010);                 // old way: GitHub's checksum only
        Assert.Equal("0.1.0", record.Version);
        Assert.Null(record.StopCommand);
        Assert.True(File.Exists(record.Path));

        // 2. The real signature on the real file verifies as ours (and not as someone else's).
        SignatureVerifier.RequireSigner(record.Path!, RealPortaThumbprint);
        SignatureVerifier.RequireSigner(Path.ChangeExtension(record.Path!, ".dll"), RealPortaThumbprint);
        Assert.Contains("different certificate",
            Assert.Throws<UserFacingException>(() => SignatureVerifier.RequireSigner(record.Path!, "9F7493E52DD5590F5F3FFE178DE8923EEBBCA3A7")).Message);

        // 3. Running v0.1.0 can't be asked to quit, so an update must not touch it.
        StartPorta(record.Path!, waitForStatus: false);
        Assert.True(PortaRunning());
        var github = new FakeGitHub();
        var next = github.Add("v0.2.0", Fx.CopyRelease("0.2.0", Path.Combine(Work, "src")));
        github.Install();
        var ex = await Assert.ThrowsAsync<UserFacingException>(() => InstallAsync(next, record));
        Assert.Equal("Close Porta first, then try again.", ex.Message);
        Assert.True(PortaRunning());
        Assert.True(File.Exists(record.Path));

        // 4. Once the person has closed it, the update goes through.
        foreach (var p in System.Diagnostics.Process.GetProcessesByName("Porta")) { p.Kill(); p.WaitForExit(5000); p.Dispose(); }
        var updated = await InstallAsync(next, record);
        Assert.Equal("0.2.0", updated.Version);
        Assert.Equal("Porta.exe --quit", updated.StopCommand);
        Assert.False(Directory.Exists(Path.Combine(AppPaths.Apps, "porta", "0.1.0")));

        // 5. Uninstall.
        await Installer.UninstallAsync(Fx.Porta, updated, _ => { }, CancellationToken.None);
        Assert.False(Directory.Exists(Path.Combine(AppPaths.Apps, "porta")));
    }

    [LiveFact]
    public async Task The_latest_real_release_installs_when_it_has_an_app_description()
    {
        GitHubReleaseClient.ResetNetworkForTests();
        var latest = await GitHubReleaseClient.GetLatestAsync(Fx.Porta);
        Assert.NotNull(latest);
        if (!latest!.Assets.Any(a => a.Name == ReleaseManifest.FileName))
        {
            _out.WriteLine($"NOT EXERCISED: the latest real release ({latest.Tag}) has no {ReleaseManifest.FileName} yet.");
            return;
        }

        var record = await InstallAsync(latest);
        Assert.Equal(latest.Version, record.Version);
        Assert.Equal(RealPortaThumbprint, record.SignerThumbprint);
        Assert.Equal("Porta.exe --quit", record.StopCommand);

        StartPorta(record.Path!);
        Assert.True(await AppStopper.StopAsync(record.Path, record.StopCommand, CancellationToken.None));
        Assert.False(PortaRunning());

        await Installer.UninstallAsync(Fx.Porta, record, _ => { }, CancellationToken.None);
        Assert.False(Directory.Exists(Path.Combine(AppPaths.Apps, "porta")));
    }
}
