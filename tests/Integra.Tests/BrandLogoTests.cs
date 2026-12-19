using System.Runtime.CompilerServices;
using Integra.Models;
using Integra.Services;
using Xunit;

namespace Integra.Tests;

/// <summary>
/// Only logos whose owners' published rules allow Integra's use are bundled (docs/TRADEMARKS.md). The other
/// third-party apps show the neutral icon until installed, then the installed program's own icon.
/// </summary>
public class BrandLogoTests
{
    /// <summary>Checked against each owner's rules in docs/TRADEMARKS.md; nothing goes here without that.</summary>
    private static readonly string[] Allowed = { "vlc.png" };

    private static string RepoFile(string relative, [CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", relative));

    [Fact]
    public void Only_allowed_logos_are_bundled()
    {
        var logos = Directory.GetFiles(RepoFile("src/Integra/Assets/Apps/brand"))
            .Select(Path.GetFileName)
            .Where(name => !string.Equals(name, "README.md", StringComparison.OrdinalIgnoreCase))
            .OrderBy(name => name)
            .ToArray();
        Assert.Equal(Allowed, logos);
    }

    [Theory]
    [InlineData("steam", false)]
    [InlineData("chrome", false)]
    [InlineData("discord", false)]
    [InlineData("vlc", true)]
    public void Apps_without_a_bundled_logo_fall_back(string id, bool bundled)
    {
        var personal = Path.Combine(Path.GetTempPath(), "integra-no-icons-" + Guid.NewGuid().ToString("N"));
        var found = IconFinder.Find(new CatalogEntry { Id = id }, personal, RepoFile("src/Integra/Assets/Apps/brand"));
        Assert.Equal(bundled, found is not null);   // null: the neutral icon, then the installed app's own icon
    }
}
