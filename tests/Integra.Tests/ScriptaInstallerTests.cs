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
