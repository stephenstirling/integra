using System.Runtime.CompilerServices;
using Integra.Models;
using Integra.Services;
using Xunit;

namespace Integra.Tests;

/// <summary>
/// No logo of a third-party app is bundled (docs/TRADEMARKS.md). Those
/// apps show the neutral icon until installed, then the installed program's own icon.
/// </summary>
public class BrandLogoTests
{
    /// <summary>Checked against each owner's rules in docs/TRADEMARKS.md; nothing goes here without that.</summary>
    private static readonly string[] Allowed = [];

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
    [InlineData("vlc", false)]
    public void Apps_without_a_bundled_logo_fall_back(string id, bool bundled)
    {
        var personal = Path.Combine(Path.GetTempPath(), "integra-no-icons-" + Guid.NewGuid().ToString("N"));
        var found = IconFinder.Find(new CatalogEntry { Id = id }, personal, RepoFile("src/Integra/Assets/Apps/brand"));
        Assert.Equal(bundled, found is not null);   // null: the neutral icon, then the installed app's own icon
    }
}
