using Integra.Models;
using Integra.Services;
using Xunit;

namespace Integra.Tests;

/// <summary>A setup program described by an integra-app.json (Scripta's) is picked, and checked before it runs.</summary>
public sealed class SignedSetupTests : IDisposable
{
    private const string Thumb = "0123456789ABCDEF0123456789ABCDEF01234567";
    private const string Other = "FEDCBA9876543210FEDCBA9876543210FEDCBA98";
    private readonly string _dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "integra-setup-" + Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static AppManifest Scripta() => new()
    {
        Schema = 1, Id = "scripta", Name = "Scripta", Publisher = "Stephen Stirling", Repo = "stephenstirling/scripta",
        AssetPattern = "Scripta-*-setup-x64.exe", ChecksumAsset = "SHA256SUMS.txt", SignerThumbprint = Thumb,
        Exe = "Scripta.exe", MinWindows = "10.0.17763", Arch = "x64", StopCommand = "Scripta.exe --quit",
        Version = "3.5.1", Tag = "v3.5.1", Asset = "Scripta-3.5.1-setup-x64.exe",
    };

    private string Unsigned()
    {
        var path = Path.Combine(_dir, "Scripta-3.5.1-setup-x64.exe");
        File.WriteAllText(path, "not a signed program");
        return path;
    }

    private static string Reason(Action act) => Assert.Throws<UserFacingException>(act).Message;

    [Fact]
    public void The_setup_exe_named_by_the_manifest_is_picked()
    {
        ReleaseAsset A(string n) => new() { Name = n };
        var release = new ReleaseInfo
        {
            Tag = "v3.5.1", Version = "3.5.1",
            Assets = new[] { A("Scripta-3.5.1-setup-x64.exe"), A("SHA256SUMS.txt"), A("Scripta-signing.cer"), A("integra-app.json") },
        };
        Assert.Equal("Scripta-3.5.1-setup-x64.exe", ReleaseManifest.PickAsset(Scripta(), release).Name);
    }

    [Fact]
    public void Other_file_types_are_still_refused()
    {
        ReleaseAsset A(string n) => new() { Name = n };
        var m = new AppManifest
        {
            Schema = 1, Id = "scripta", Name = "Scripta", AssetPattern = "Scripta-*-x64.*", Asset = "Scripta-3.5.1-x64.msi",
        };
        var release = new ReleaseInfo { Tag = "v3.5.1", Version = "3.5.1", Assets = new[] { A("Scripta-3.5.1-x64.msi") } };
        Assert.Contains(".zip or setup .exe", Reason(() => ReleaseManifest.PickAsset(m, release)));
    }

    [Fact]
    public void An_unsigned_setup_is_not_run()
    {
        // Not a signed program either way: refused before it can run.
        Assert.Contains("so Integra won't install it", Reason(() => InstallerService.RequireSetupSigner(Unsigned(), Scripta(), existing: null)));
    }

    [Fact]
    public void An_update_signed_by_another_certificate_than_the_installed_version_is_not_run()
    {
        var installed = new InstallRecord { Id = "scripta", Kind = InstallKind.Installer, Version = "3.5.1", SignerThumbprint = Other };
        Assert.Contains("different certificate", Reason(() => InstallerService.RequireSetupSigner(Unsigned(), Scripta(), installed)));
    }

    [Fact]
    public void A_manifest_without_a_valid_signer_is_refused()
    {
        var m = new AppManifest
        {
            Schema = 1, Id = "scripta", Name = "Scripta", SignerThumbprint = "not-a-thumbprint", Exe = "Scripta.exe",
        };
        Assert.Contains("no valid signer", Reason(() => InstallerService.RequireSetupSigner(Unsigned(), m, existing: null)));
    }
}
