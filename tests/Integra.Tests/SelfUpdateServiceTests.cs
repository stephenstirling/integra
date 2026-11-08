using Integra.Models;
using Integra.Services;
using Xunit;

namespace Integra.Tests;

public sealed class SelfUpdateServiceTests
{
    [Fact]
    public void FindInstallerAsset_RequiresExactVersionedX64SetupName()
    {
        var release = new ReleaseInfo
        {
            Version = "1.2.3",
            Assets = new[]
            {
                new ReleaseAsset { Name = "Integra-1.2.3-win-x64.zip" },
                new ReleaseAsset { Name = "Integra-1.2.3-win-x64-setup.exe" },
                new ReleaseAsset { Name = "Integra-1.2.2-win-x64-setup.exe" },
                new ReleaseAsset { Name = "Integra-1.2.3-win-arm64-setup.exe" },
            },
        };

        Assert.Equal("Integra-1.2.3-win-x64-setup.exe", SelfUpdateService.FindInstallerAsset(release)?.Name);
    }

    [Fact]
    public void FindInstallerAsset_ReturnsNullWhenSetupIsMissing()
    {
        var release = new ReleaseInfo { Version = "1.2.3", Assets = new[] { new ReleaseAsset { Name = "Integra-1.2.3-win-x64.zip" } } };
        Assert.Null(SelfUpdateService.FindInstallerAsset(release));
    }

    [Theory]
    [InlineData("0.2.0", "0.1.0", true)]
    [InlineData("v1.0.0", "1.0.0", false)]
    [InlineData("1.0.1", "1.0.0", true)]
    [InlineData("0.9.9", "1.0.0", false)]
    [InlineData("not-a-version", "1.0.0", false)]
    [InlineData("1.2.0", "unknown", true)]
    public void IsNewerVersion_ComparesReleaseVersions(string latest, string installed, bool expected) =>
        Assert.Equal(expected, SelfUpdateService.IsNewerVersion(latest, installed));
}
