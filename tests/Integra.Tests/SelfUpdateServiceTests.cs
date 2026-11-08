using Integra.Services;
using Xunit;

namespace Integra.Tests;

public sealed class SelfUpdateServiceTests
{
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
