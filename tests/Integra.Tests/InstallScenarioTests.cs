using System.IO.Compression;
using System.Text.RegularExpressions;
using Integra.Models;
using Integra.Services;
using Xunit;

namespace Integra.Tests;

/// <summary>Install, update and uninstall of stand-in Porta releases (0.2.0, 0.2.1) served by a fake GitHub.</summary>
public class InstallScenarioTests : IsolatedInstallTest
{
    private readonly FakeGitHub _github = new();

    private ReleaseInfo Release(string version, Func<string, bool>? withoutDigest = null, Func<string, bool>? hidden = null, string? dir = null)
    {
        dir ??= Fx.CopyRelease(version, Path.Combine(Work, "src"));
        var release = _github.Add("v" + version, dir, withoutDigest, hidden);
        _github.Install();
        return release;
    }

    private static string FakeSignerThumbprint(string releaseDir) =>
        new System.Security.Cryptography.X509Certificates.X509Certificate2(Path.Combine(releaseDir, "Porta-signing.cer")).Thumbprint;

    [FixtureFact]
    public async Task Install_from_a_release_with_an_app_description()
    {
        var stages = new List<string>();
        var record = await InstallAsync(Release("0.2.0"), stage: stages.Add);

        Assert.Equal("0.2.0", record.Version);
        Assert.Equal(InstallKind.Portable, record.Kind);
        Assert.Equal("Porta.exe", record.ExeName);
        Assert.Equal("Porta.exe --quit", record.StopCommand);
        Assert.Equal(FakeSignerThumbprint(Path.Combine(Work, "src", "0.2.0")), record.SignerThumbprint);
        Assert.StartsWith(Path.Combine(AppPaths.Apps, "porta", "0.2.0"), record.Path);   // Integra's own folder, not the manifest's installDir
        Assert.True(File.Exists(record.Path));
        Assert.Contains("Checking the signature…", stages);

        Assert.Equal("Porta 0.2.0", Run(record.Path!, "--version", out var code));
        Assert.Equal(0, code);

        Assert.Empty(Directory.GetDirectories(Path.Combine(AppPaths.Apps, "porta"), "*.new"));  // no staging folder left behind
        Assert.False(File.Exists(Path.Combine(AppPaths.Downloads, "porta", "Porta-0.2.0-win-x64.zip")));
    }

    [FixtureFact]
    public async Task Updating_a_running_app_closes_it_with_its_stop_command()
    {
        var v1 = await InstallAsync(Release("0.2.0"));
        StartPorta(v1.Path!);
        Assert.True(PortaRunning());

        var stages = new List<string>();
        var v2 = await InstallAsync(Release("0.2.1"), v1, stages.Add);

        Assert.Contains("Closing Porta…", stages);
        Assert.False(PortaRunning());                         // closed cleanly by "Porta.exe --quit"
        Assert.Equal("0.2.1", v2.Version);
        Assert.Equal("Porta 0.2.1", Run(v2.Path!, "--version", out _));
        Assert.Equal(new[] { "0.2.0", "0.2.1" }, Directory.GetDirectories(Path.Combine(AppPaths.Apps, "porta")).Select(Path.GetFileName).Order());  // old version kept for rollback
        Assert.True(File.Exists(v1.Path));
    }

    [FixtureFact]
    public async Task A_running_app_with_no_stop_command_is_left_alone_with_the_close_it_first_message()
    {
        var v1 = await InstallAsync(Release("0.2.0"));
        v1.StopCommand = null;                                // what a record from a release without integra-app.json (Porta v0.1.0) looks like
        StartPorta(v1.Path!);

        var ex = await Assert.ThrowsAsync<UserFacingException>(() => InstallAsync(Release("0.2.1"), v1));

        Assert.Equal("Close Porta first, then try again.", ex.Message);
        Assert.True(PortaRunning());                          // not killed
        Assert.True(File.Exists(v1.Path));                    // the working install is untouched
        Assert.False(Directory.Exists(Path.Combine(AppPaths.Apps, "porta", "0.2.1")));
    }

    [FixtureFact]
    public async Task Uninstalling_a_running_app_closes_it_then_removes_only_Integras_copy()
    {
        var record = await InstallAsync(Release("0.2.0"));
        StartPorta(record.Path!);
        var appData = Path.Combine(Work, "PortaData");        // stands in for %LocalAppData%\Porta
        Directory.CreateDirectory(appData);
        File.WriteAllText(Path.Combine(appData, "settings.json"), "{}");

        await Installer.UninstallAsync(Fx.Porta, record, _ => { }, CancellationToken.None);

        Assert.False(PortaRunning());
        Assert.False(Directory.Exists(Path.Combine(AppPaths.Apps, "porta")));
        Assert.True(File.Exists(Path.Combine(appData, "settings.json")));
    }

    [FixtureFact]
    public async Task Uninstalling_a_running_app_that_cannot_be_closed_is_refused()
    {
        var record = await InstallAsync(Release("0.2.0"));
        record.StopCommand = null;
        StartPorta(record.Path!);

        var ex = await Assert.ThrowsAsync<UserFacingException>(() => Installer.UninstallAsync(Fx.Porta, record, _ => { }, CancellationToken.None));

        Assert.Equal("Close Porta first, then try again.", ex.Message);
        Assert.True(Directory.Exists(Path.Combine(AppPaths.Apps, "porta")));
    }

    [FixtureFact]
    public async Task Failed_same_version_legacy_reinstall_preserves_the_existing_install()
    {
        var working = await InstallAsync(Release("0.2.0"));
        var damagedDir = Fx.CopyRelease("0.2.0", Path.Combine(Work, "missing-exe"));
        using (var zip = ZipFile.Open(Fx.ZipOf(damagedDir), ZipArchiveMode.Update))
            zip.Entries.Single(entry => entry.Name.Equals("Porta.exe", StringComparison.OrdinalIgnoreCase)).Delete();

        var brokenRelease = Release("0.2.0", hidden: name => name == "integra-app.json", dir: damagedDir);
        var ex = await Assert.ThrowsAsync<UserFacingException>(() => InstallAsync(brokenRelease, working));

        Assert.Contains("doesn't contain a program (.exe)", ex.Message);
        Assert.True(File.Exists(working.Path));
        Assert.Equal("Porta 0.2.0", Run(working.Path!, "--version", out var code));
        Assert.Equal(0, code);
        Assert.Empty(Directory.GetDirectories(Path.Combine(AppPaths.Apps, "porta"), "*.new"));
        Assert.Empty(Directory.GetDirectories(Path.Combine(AppPaths.Apps, "porta"), "*.rollback"));
    }

    [FixtureFact]
    public async Task An_exe_changed_after_signing_is_refused_even_if_every_checksum_matches()
    {
        var good = await InstallAsync(Release("0.2.0"));
        var dir = Fx.CopyRelease("0.2.1", Path.Combine(Work, "tampered"));
        using (var zip = ZipFile.Open(Fx.ZipOf(dir), ZipArchiveMode.Update))
        {
            var entry = zip.Entries.Single(e => e.Name == "Porta.exe");
            byte[] bytes;
            using (var s = entry.Open()) { using var ms = new MemoryStream(); s.CopyTo(ms); bytes = ms.ToArray(); }
            bytes[0x50] ^= 0xFF;                               // a byte in the DOS stub: part of what the signature covers
            var name = entry.FullName; entry.Delete();
            using var w = zip.CreateEntry(name).Open(); w.Write(bytes);
        }
        Fx.RewriteSums(dir);                                   // the attacker made the checksums agree with the damaged zip

        var ex = await Assert.ThrowsAsync<UserFacingException>(() => InstallAsync(Release("0.2.1", dir: dir), good));

        Assert.Contains("has been changed since it was signed", ex.Message);
        Assert.True(File.Exists(good.Path));                   // the existing install is intact
        Assert.False(Directory.Exists(Path.Combine(AppPaths.Apps, "porta", "0.2.1")));
        Assert.Empty(Directory.GetDirectories(Path.Combine(AppPaths.Apps, "porta"), "*.new"));
    }

    [FixtureFact]
    public async Task A_release_signed_by_a_different_certificate_is_refused()
    {
        var dir = Fx.CopyRelease("0.2.0", Path.Combine(Work, "wrongsigner"));
        var manifest = Path.Combine(dir, "integra-app.json");
        File.WriteAllText(manifest, Regex.Replace(File.ReadAllText(manifest), "\"signerThumbprint\":\\s*\"[0-9A-F]{40}\"", "\"signerThumbprint\": \"D341E7E329C364E1F5C20FD39D1A6536FE31DD10\""));

        var ex = await Assert.ThrowsAsync<UserFacingException>(() => InstallAsync(Release("0.2.0", dir: dir)));

        Assert.Contains("signed by a different certificate", ex.Message);
        Assert.False(Directory.Exists(Path.Combine(AppPaths.Apps, "porta", "0.2.0")));
    }

    [FixtureFact]
    public async Task GitHubs_checksum_and_SHA256SUMS_must_agree()
    {
        var dir = Fx.CopyRelease("0.2.0", Path.Combine(Work, "disagree"));
        var sums = Path.Combine(dir, "SHA256SUMS.txt");
        File.WriteAllText(sums, Regex.Replace(File.ReadAllText(sums), @"^[0-9a-f]{64}(?=  Porta-)", new string('0', 64), RegexOptions.Multiline));

        var ex = await Assert.ThrowsAsync<UserFacingException>(() => InstallAsync(Release("0.2.0", dir: dir)));

        Assert.Contains("doesn't match SHA256SUMS.txt", ex.Message);
    }

    [FixtureFact]
    public async Task A_release_without_GitHubs_checksum_for_the_zip_is_refused()
    {
        var ex = await Assert.ThrowsAsync<UserFacingException>(() => InstallAsync(Release("0.2.0", withoutDigest: n => n.EndsWith(".zip"))));
        Assert.Contains("GitHub hasn't published a checksum", ex.Message);
    }

    [FixtureFact]
    public async Task A_release_missing_SHA256SUMS_is_refused()
    {
        var ex = await Assert.ThrowsAsync<UserFacingException>(() => InstallAsync(Release("0.2.0", hidden: n => n == "SHA256SUMS.txt")));
        Assert.Contains("has no SHA256SUMS.txt", ex.Message);
    }

    [FixtureFact]
    public async Task A_download_that_differs_from_both_checksums_is_thrown_away()
    {
        var dir = Fx.CopyRelease("0.2.0", Path.Combine(Work, "corrupt"));
        var release = Release("0.2.0", dir: dir);              // checksums are taken from the good file...
        File.AppendAllText(Fx.ZipOf(dir), "garbage");          // ...then the file served is damaged

        var ex = await Assert.ThrowsAsync<UserFacingException>(() => InstallAsync(release));

        Assert.Contains("doesn't match the checksum", ex.Message);
        Assert.False(Directory.Exists(Path.Combine(AppPaths.Apps, "porta", "0.2.0")));
    }

    [FixtureFact]
    public async Task A_release_that_needs_a_newer_Windows_is_refused()
    {
        var dir = Fx.CopyRelease("0.2.0", Path.Combine(Work, "newwindows"));
        var manifest = Path.Combine(dir, "integra-app.json");
        File.WriteAllText(manifest, File.ReadAllText(manifest).Replace("\"10.0.22000\"", "\"99.0.0\""));

        var ex = await Assert.ThrowsAsync<UserFacingException>(() => InstallAsync(Release("0.2.0", dir: dir)));

        Assert.Contains("needs Windows 99.0.0 or newer", ex.Message);
    }

    [FixtureFact]
    public async Task A_release_without_an_app_description_still_installs_the_old_way()
    {
        var record = await InstallAsync(Release("0.2.0", hidden: n => n == "integra-app.json"));

        Assert.Equal("0.2.0", record.Version);
        Assert.Null(record.StopCommand);                       // so a running copy would get "Close Porta first"
        Assert.Null(record.SignerThumbprint);
        Assert.True(File.Exists(record.Path));
    }
}
