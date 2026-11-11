using Integra.Models;
using Xunit;

namespace Integra.Tests;

public class CaptaInstallerTests
{
    private static CatalogEntry Capta()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Integra", "Assets", "catalog.json");
        var entries = System.Text.Json.JsonSerializer.Deserialize<List<CatalogEntry>>(File.ReadAllText(path),
            new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        return entries.Single(e => e.Id == "capta");
    }

    [Fact]
    public void Capta_installs_from_its_setup_quietly()
    {
        // Capta's release carries Capta-Setup-<version>-x64.exe (a setup that trusts the release's one-time
        // certificate, then installs the MSIX); it takes these switches.
        var capta = Capta();
        Assert.False(capta.IsThirdParty);
        Assert.Equal(".exe", capta.PreferExtension);
        Assert.Contains("/VERYSILENT", capta.SilentArgs);
        Assert.Contains("/SUPPRESSMSGBOXES", capta.SilentArgs);
        Assert.Contains("/NORESTART", capta.SilentArgs);
        Assert.Equal("StephenStirling.Capta", capta.Detect?.PackageName);
    }
}
