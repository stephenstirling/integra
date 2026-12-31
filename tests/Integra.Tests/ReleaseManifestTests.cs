using Integra.Models;
using Integra.Services;
using Xunit;

namespace Integra.Tests;

public class ReleaseManifestTests
{
    private const string Thumb = "D341E7E329C364E1F5C20FD39D1A6536FE31DD10";

    private static readonly CatalogEntry Porta = new() { Id = "porta", Name = "Porta", Owner = "stephenstirling", Repo = "porta" };
    private static readonly ReleaseInfo Release = new() { Tag = "v0.2.0", Version = "0.2.0" };
    private static readonly Version Win11 = new(10, 0, 26300);

    private static AppManifest Good(Func<AppManifest, AppManifest>? change = null)
    {
        var m = new AppManifest
        {
            Schema = 1, Id = "porta", Name = "Porta", Publisher = "Stephen Stirling", Repo = "stephenstirling/porta",
            AssetPattern = "Porta-*-win-x64.zip", ChecksumAsset = "SHA256SUMS.txt", SignerThumbprint = Thumb,
            Exe = "Porta.exe", MinWindows = "10.0.22000", Arch = "x64", StopCommand = "Porta.exe --quit",
            Version = "0.2.0", Tag = "v0.2.0", Asset = "Porta-0.2.0-win-x64.zip",
        };
        return change is null ? m : change(m);
    }

    private static string Reason(Action act) => Assert.Throws<UserFacingException>(act).Message;

    [Fact]
    public void A_matching_manifest_is_accepted() => ReleaseManifest.Validate(Good(), Porta, Release, Win11);

    [Theory]
    [InlineData(null, true)]                                  // optional
    [InlineData("", true)]
    [InlineData("Porta.exe --register", true)]
    [InlineData("Porta.exe", false)]                          // would just open the app
    [InlineData("powershell.exe --register", false)]
    [InlineData("Porta.exe --register C:\\x.dll", false)]
    [InlineData("Porta.exe --register & calc", false)]
    public void A_register_command_must_be_the_apps_own_program_with_plain_switches(string? command, bool accepted)
    {
        var m = Good();
        typeof(AppManifest).GetProperty(nameof(AppManifest.RegisterCommand))!.SetValue(m, command);
        if (accepted) ReleaseManifest.Validate(m, Porta, Release, Win11);
        else Assert.Contains("'registerCommand'", Reason(() => ReleaseManifest.Validate(m, Porta, Release, Win11)));
    }

    [Theory]
    [InlineData("manifest")]
    [InlineData("catalog entry")]
    [InlineData("release")]
    [InlineData("Windows version")]
    public void Null_validation_context_is_rejected_with_a_user_facing_error(string missing)
    {
        Action act = () =>
        {
            switch (missing)
            {
                case "manifest": ReleaseManifest.Validate(null!, Porta, Release, Win11); break;
                case "catalog entry": ReleaseManifest.Validate(Good(), null!, Release, Win11); break;
                case "release": ReleaseManifest.Validate(Good(), Porta, null!, Win11); break;
                case "Windows version": ReleaseManifest.Validate(Good(), Porta, Release, null!); break;
                default: throw new ArgumentOutOfRangeException(nameof(missing));
            }
        };

        var error = Assert.Throws<UserFacingException>(act);
        if (missing == "manifest")
            Assert.Contains("integra-app.json is empty", error.Message);
        else
            Assert.Contains("release information is incomplete", error.Message);
    }


    [Theory]
    [InlineData(nameof(AppManifest.Id))]
    [InlineData(nameof(AppManifest.Repo))]
    [InlineData(nameof(AppManifest.Arch))]
    [InlineData(nameof(AppManifest.Tag))]
    [InlineData(nameof(AppManifest.Version))]
    [InlineData(nameof(AppManifest.Exe))]
    [InlineData(nameof(AppManifest.ChecksumAsset))]
    [InlineData(nameof(AppManifest.AssetPattern))]
    [InlineData(nameof(AppManifest.SignerThumbprint))]
    [InlineData(nameof(AppManifest.MinWindows))]
    public void Explicit_null_required_fields_are_rejected_without_throwing_null_reference(string propertyName)
    {
        var malformed = Good();
        typeof(AppManifest).GetProperty(propertyName)!.SetValue(malformed, null);

        var message = Reason(() => ReleaseManifest.Validate(malformed, Porta, Release, Win11));

        Assert.Contains("missing or empty", message);
        Assert.Contains(char.ToLowerInvariant(propertyName[0]) + propertyName[1..], message);
    }

    [Fact]
    public void A_null_optional_stop_command_is_treated_as_absent()
    {
        var manifest = Good();
        typeof(AppManifest).GetProperty(nameof(AppManifest.StopCommand))!.SetValue(manifest, null);

        ReleaseManifest.Validate(manifest, Porta, Release, Win11);
    }


    [Fact]
    public void Wrong_app_repo_arch_or_version_is_refused()
    {
        Assert.Contains("'capta'", Reason(() => ReleaseManifest.Validate(WithId("capta"), Porta, Release, Win11)));
        Assert.Contains("someone/else", Reason(() => ReleaseManifest.Validate(Good(m => Copy(m, repo: "someone/else")), Porta, Release, Win11)));
        Assert.Contains("arm64", Reason(() => ReleaseManifest.Validate(Good(m => Copy(m, arch: "arm64")), Porta, Release, Win11)));
        Assert.Contains("0.3.0", Reason(() => ReleaseManifest.Validate(Good(m => Copy(m, version: "0.3.0")), Porta, Release, Win11)));
        Assert.Contains("newer", Reason(() => ReleaseManifest.Validate(Good(m => Copy(m, schema: 2)), Porta, Release, Win11)));

        AppManifest WithId(string id) => Good(m => Copy(m, id: id));
    }

    [Fact]
    public void An_older_windows_than_minWindows_is_refused()
    {
        var why = Reason(() => ReleaseManifest.Validate(Good(), Porta, Release, new Version(10, 0, 19045)));
        Assert.Contains("needs Windows 10.0.22000", why);
        Assert.Contains("10.0.19045", why);
        ReleaseManifest.Validate(Good(), Porta, Release, new Version(10, 0, 22000)); // exactly the minimum is fine
    }

    [Theory]
    [InlineData("..\\evil.exe")]
    [InlineData("sub/Porta.exe")]
    [InlineData("Porta.txt")]
    public void Exe_must_be_a_plain_exe_name(string exe) =>
        Reason(() => ReleaseManifest.Validate(Good(m => Copy(m, exe: exe)), Porta, Release, Win11));

    [Theory]
    [InlineData("")]
    [InlineData("not-a-thumbprint")]
    [InlineData("D341E7E329C364E1F5C20FD39D1A6536FE31DD1")] // 39 characters
    public void A_bad_thumbprint_is_refused(string thumb) =>
        Assert.Contains("signerThumbprint", Reason(() => ReleaseManifest.Validate(Good(m => Copy(m, thumb: thumb)), Porta, Release, Win11)));

    [Theory]
    [InlineData("Porta.exe --quit", true)]
    [InlineData("porta.exe --quit", true)]
    [InlineData("Porta.exe", true)]
    [InlineData("C:\\Windows\\System32\\cmd.exe /c del *", false)]
    [InlineData("Porta.exe --quit & calc", false)]
    [InlineData("Porta.exe \"--quit\"", false)]
    [InlineData("Other.exe --quit", false)]
    [InlineData("Porta.exe ..\\x", false)]
    [InlineData("", false)]
    public void Stop_commands_are_limited_to_the_apps_own_exe_and_plain_switches(string command, bool allowed) =>
        Assert.Equal(allowed, ReleaseManifest.ParseStopCommand(command, "Porta.exe") is not null);

    [Fact]
    public void Stop_command_switches_are_split()
    {
        var parts = ReleaseManifest.ParseStopCommand("Porta.exe --quit --now", "Porta.exe");
        Assert.Equal(new[] { "--quit", "--now" }, parts);
    }

    [Fact]
    public void Checksum_lines_are_found_by_exact_file_name()
    {
        var sums = "AAAA" + new string('a', 60) + "  Porta-0.2.0-win-x64.zip\n" +
                   new string('b', 64) + " *Porta-signing.cer\r\n" +
                   new string('C', 64) + "  integra-app.json\n";
        Assert.Equal("aaaa" + new string('a', 60), ReleaseManifest.FindChecksum(sums, "Porta-0.2.0-win-x64.zip"));
        Assert.Equal(new string('b', 64), ReleaseManifest.FindChecksum(sums, "Porta-signing.cer"));   // "*" = binary marker
        Assert.Equal(new string('c', 64), ReleaseManifest.FindChecksum(sums, "integra-app.json"));    // upper case is lowered
        Assert.Null(ReleaseManifest.FindChecksum(sums, "porta-0.2.0-win-x64.zip"));                   // names are exact
        Assert.Null(ReleaseManifest.FindChecksum("not a checksum file", "x"));
    }

    [Theory]
    [InlineData("Porta-*-win-x64.zip", "Porta-0.2.0-win-x64.zip", true)]
    [InlineData("Porta-*-win-x64.zip", "Porta-0.2.0-win-arm64.zip", false)]
    [InlineData("Porta-*-win-x64.zip", "Porta-0.2.0-win-x64.zip.sig", false)]
    [InlineData("Porta-?.zip", "Porta-1.zip", true)]
    [InlineData("a.b", "aXb", false)] // "." is a dot, not "any character"
    public void Asset_patterns_use_simple_wildcards(string pattern, string name, bool match) =>
        Assert.Equal(match, ReleaseManifest.GlobToRegex(pattern).IsMatch(name));

    [Fact]
    public void The_asset_is_picked_by_pattern_and_must_be_exactly_one_zip()
    {
        ReleaseAsset A(string n) => new() { Name = n };
        var m = Good();
        var one = new ReleaseInfo { Tag = "v0.2.0", Version = "0.2.0", Assets = new[] { A("Porta-0.2.0-win-x64.zip"), A("SHA256SUMS.txt"), A("Porta-signing.cer") } };
        Assert.Equal("Porta-0.2.0-win-x64.zip", ReleaseManifest.PickAsset(m, one).Name);

        var none = new ReleaseInfo { Tag = "v0.2.0", Version = "0.2.0", Assets = new[] { A("SHA256SUMS.txt") } };
        Assert.Contains("found 0", Reason(() => ReleaseManifest.PickAsset(m, none)));

        var two = new ReleaseInfo { Tag = "v0.2.0", Version = "0.2.0", Assets = new[] { A("Porta-0.2.0-win-x64.zip"), A("Porta-0.2.0-win-x64.zip.zip") } };
        Assert.Equal("Porta-0.2.0-win-x64.zip", ReleaseManifest.PickAsset(m, two).Name); // 'asset' in the manifest settles it
    }

    [Fact]
    public void Thumbprints_are_normalised()
    {
        Assert.Equal(Thumb, ReleaseManifest.NormalizeThumbprint(Thumb.ToLowerInvariant()));
        Assert.Equal(Thumb, ReleaseManifest.NormalizeThumbprint(" " + Thumb[..20] + " " + Thumb[20..] + "\n"));
        Assert.Null(ReleaseManifest.NormalizeThumbprint("xyz"));
        Assert.Null(ReleaseManifest.NormalizeThumbprint(null));
    }

    // AppManifest has init-only properties, so a changed copy is made by hand.
    private static AppManifest Copy(AppManifest m, int? schema = null, string? id = null, string? repo = null, string? arch = null,
        string? version = null, string? exe = null, string? thumb = null) => new()
    {
        Schema = schema ?? m.Schema, Id = id ?? m.Id, Name = m.Name, Publisher = m.Publisher, Repo = repo ?? m.Repo,
        AssetPattern = m.AssetPattern, ChecksumAsset = m.ChecksumAsset, SignerThumbprint = thumb ?? m.SignerThumbprint,
        Exe = exe ?? m.Exe, MinWindows = m.MinWindows, Arch = arch ?? m.Arch, StopCommand = m.StopCommand,
        Version = version ?? m.Version, Tag = m.Tag, Asset = m.Asset,
    };
}
