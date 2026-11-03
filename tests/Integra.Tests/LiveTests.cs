using System.Diagnostics;
using System.Text.Json;
using Integra.Models;
using Integra.Services;
using Xunit;
using Xunit.Abstractions;

namespace Integra.Tests;

/// <summary>
/// Against the real GitHub releases of Porta. Run with INTEGRA_LIVE=1 and INTEGRA_FIXTURES set (the fixtures supply a
/// newer stand-in release, 0.2.1, to update to). Installs and removes Porta in a temporary folder and starts the real Porta.
/// </summary>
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

    private ReleaseInfo StandIn021()
    {
        var github = new FakeGitHub();
        var release = github.Add("v0.2.1", Fx.CopyRelease("0.2.1", Path.Combine(Work, "src")));
        github.Install();   // from here on the network is the fake one; do real downloads first
        return release;
    }

    private static void CloseByHand()
    {
        foreach (var p in Process.GetProcessesByName("Porta")) { p.Kill(); p.WaitForExit(5000); p.Dispose(); }
    }

    [LiveFact]
    public async Task Real_v0_2_0_passes_the_manifest_checksum_and_signature_checks()
    {
        var release = await RealReleaseAsync("v0.2.0");
        var entry = Fx.Porta;

        // Manifest: read from the real release and accepted for this PC.
        var manifest = await ReleaseManifest.TryLoadAsync(entry, release, CancellationToken.None);
        Assert.NotNull(manifest);
        Assert.Equal("porta", manifest!.Id);
        Assert.Equal("v0.2.0", manifest.Tag);
        Assert.Equal(RealPortaThumbprint, manifest.SignerThumbprint);
        Assert.Equal("Porta.exe --quit", manifest.StopCommand);

        // Checksums: GitHub's digest and SHA256SUMS.txt agree.
        var zip = ReleaseManifest.PickAsset(manifest, release);
        Assert.Equal("Porta-0.2.0-win-x64.zip", zip.Name);
        var expected = await ReleaseManifest.ExpectedChecksumAsync(manifest, release, zip, CancellationToken.None);
        Assert.Equal(zip.Sha256, expected);
        _out.WriteLine($"zip sha256 {expected}");

        // Install: downloads, checks the download against both, verifies the signature before moving into place.
        var record = await InstallAsync(release);
        Assert.Equal("0.2.0", record.Version);
        Assert.Equal(RealPortaThumbprint, record.SignerThumbprint);
        Assert.Equal("Porta.exe --quit", record.StopCommand);
        Assert.StartsWith(Path.Combine(AppPaths.Apps, "porta", "0.2.0"), record.Path);
        SignatureVerifier.RequireSigner(record.Path!, RealPortaThumbprint);
        SignatureVerifier.RequireSigner(Path.ChangeExtension(record.Path!, ".dll"), RealPortaThumbprint);
        Assert.Equal("Porta 0.2.0", Run(record.Path!, "--version", out var code));
        Assert.Equal(0, code);

        // The latest real release is this one, found the way Integra finds it.
        var latest = await GitHubReleaseClient.GetLatestAsync(entry);
        Assert.Equal(release.Tag, latest!.Tag);
    }

    [LiveFact]
    public async Task Real_v0_2_0_is_removed_while_running_using_quit()
    {
        var record = await InstallAsync(await RealReleaseAsync("v0.2.0"));
        StartPorta(record.Path!);
        Assert.True(PortaRunning());

        await Installer.UninstallAsync(Fx.Porta, record, _ => { }, CancellationToken.None);

        Assert.False(PortaRunning());
        Assert.False(Directory.Exists(Path.Combine(AppPaths.Apps, "porta")));
    }

    [LiveFact]
    public async Task Real_v0_2_0_is_updated_while_running_using_quit()
    {
        var record = await InstallAsync(await RealReleaseAsync("v0.2.0"));
        StartPorta(record.Path!);
        Assert.True(PortaRunning());

        var stages = new List<string>();
        var updated = await InstallAsync(StandIn021(), record, stages.Add);

        Assert.Contains("Closing Porta…", stages);
        Assert.False(PortaRunning());
        Assert.Equal("0.2.1", updated.Version);
        Assert.Equal("Porta 0.2.1", Run(updated.Path!, "--version", out _));
        Assert.False(Directory.Exists(Path.Combine(AppPaths.Apps, "porta", "0.2.0")));
    }

    [LiveFact]
    public async Task Real_v0_1_0_to_v0_2_0_says_close_Porta_first_then_works_once_closed_by_hand()
    {
        // The real v0.1.0 (no manifest, no --quit) installs the old way.
        var v010 = await RealReleaseAsync("v0.1.0");
        Assert.DoesNotContain(v010.Assets, a => a.Name == ReleaseManifest.FileName);
        var old = await InstallAsync(v010);
        Assert.Equal("0.1.0", old.Version);
        Assert.Null(old.StopCommand);
        SignatureVerifier.RequireSigner(old.Path!, RealPortaThumbprint);   // the real v0.1.0 is signed with the same real certificate

        StartPorta(old.Path!, waitForStatus: false);
        Assert.True(PortaRunning());

        // Update to the real v0.2.0 while v0.1.0 runs: refused, and nothing is closed or changed.
        var v020 = await RealReleaseAsync("v0.2.0");
        var ex = await Assert.ThrowsAsync<UserFacingException>(() => InstallAsync(v020, old));
        Assert.Equal("Close Porta first, then try again.", ex.Message);
        Assert.True(PortaRunning());
        Assert.True(File.Exists(old.Path));
        Assert.False(Directory.Exists(Path.Combine(AppPaths.Apps, "porta", "0.2.0")));

        // Closed by hand, the same update works.
        CloseByHand();
        var updated = await InstallAsync(v020, old);
        Assert.Equal("0.2.0", updated.Version);
        Assert.Equal("Porta.exe --quit", updated.StopCommand);
        Assert.Equal(RealPortaThumbprint, updated.SignerThumbprint);
        Assert.False(Directory.Exists(Path.Combine(AppPaths.Apps, "porta", "0.1.0")));

        // And from here on Integra can close it itself.
        StartPorta(updated.Path!);
        await Installer.UninstallAsync(Fx.Porta, updated, _ => { }, CancellationToken.None);
        Assert.False(PortaRunning());
        Assert.False(Directory.Exists(Path.Combine(AppPaths.Apps, "porta")));
    }
}
