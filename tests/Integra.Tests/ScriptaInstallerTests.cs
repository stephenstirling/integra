using Integra.Models;
using Integra.Services;
using Xunit;

namespace Integra.Tests;

public class ScriptaInstallerTests
{
    private static CatalogEntry Scripta()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Integra", "Assets", "catalog.json");
        var entries = System.Text.Json.JsonSerializer.Deserialize<List<CatalogEntry>>(File.ReadAllText(path),
            new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        return entries.Single(e => e.Id == "scripta");
    }

    [Fact]
    public void Scripta_installs_from_its_setup_quietly_for_the_current_user()
    {
        var scripta = Scripta();
        Assert.False(scripta.IsThirdParty);
        Assert.Equal(".exe", scripta.PreferExtension);
        Assert.Contains("/VERYSILENT", scripta.SilentArgs);
        Assert.Contains("/CURRENTUSER", scripta.SilentArgs);
    }

    [Fact]
    public void Scripta_ignores_the_source_archives_release()
    {
        // Scripta's bundled programs' source is published as its own prerelease (sources-1, sources-2 ...). Integra
        // reads Scripta's latest release, which GitHub never makes a prerelease, and skips prereleases and other
        // tags wherever it reads the list instead.
        Assert.Equal("", Scripta().TagPrefix);
        static string R(string tag, bool pre, string asset) => System.Text.Json.JsonSerializer.Serialize(new
        {
            tag_name = tag,
            draft = false,
            prerelease = pre,
            html_url = "https://github.com/o/r/releases/tag/" + tag,
            body = "",
            assets = new[] { new { name = asset, size = 10, browser_download_url = $"https://github.com/o/r/releases/download/{tag}/{asset}" } },
        });
        var list = System.Text.Json.JsonDocument.Parse($"[{R("sources-1", true, "sources-1-libreoffice.zip")},{R("v3.5.0", false, "Scripta-3.5.0-setup-x64.exe")}]").RootElement.Clone();
        var newest = GitHubReleaseClient.NewestWithPrefix(list, "v");
        Assert.Equal("3.5.0", newest!.Version);
        Assert.Equal("Scripta-3.5.0-setup-x64.exe", InstallerService.PickAsset(newest, Scripta().PreferExtension)?.Name);
    }

    [Fact]
    public void Scripta_can_be_closed_before_an_update()
    {
        Assert.Equal(new[] { "--quit" }, ReleaseManifest.ParseStopCommand(Scripta().StopCommand, "Scripta.exe"));
    }

    [Fact]
    public void The_installed_scripta_is_found_from_its_setup_entry()
    {
        var scripta = Scripta();
        var rule = InstalledAppDetector.RuleFor(scripta);
        var exe = @"C:\Users\me\AppData\Local\Programs\Scripta\Scripta.exe";
        var setupEntry = new InstalledProgram("Scripta", "Stephen Stirling", "3.2.0", @"C:\Users\me\AppData\Local\Programs\Scripta\", exe,
            "\"C:\\Users\\me\\AppData\\Local\\Programs\\Scripta\\unins000.exe\" /SILENT");

        var program = InstalledAppDetector.MatchProgram(rule, new[] { setupEntry });
        Assert.Same(setupEntry, program);

        var record = InstalledAppDetector.FromProgram(scripta, rule, program!);
        Assert.Equal(InstallKind.Installer, record.Kind);
        Assert.Equal(exe, record.Path);
        Assert.Equal("Scripta.exe", record.ExeName);
        Assert.Equal("3.2.0", record.Version);
    }
}
