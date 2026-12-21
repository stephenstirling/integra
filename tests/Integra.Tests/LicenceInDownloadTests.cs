using System.Runtime.CompilerServices;
using Xunit;

namespace Integra.Tests;

/// <summary>The MIT licence is shipped as LICENSE.txt in the zip and the installer, and a release without it fails.</summary>
public class LicenceInDownloadTests
{
    private static string RepoFile(string relative, [CallerFilePath] string here = "") =>
        File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", relative))).Replace("\r\n", "\n");

    [Fact]
    public void The_licence_is_published_beside_Integra_and_a_release_without_it_fails()
    {
        Assert.StartsWith("MIT License", RepoFile("LICENSE"));
        Assert.Contains("<None Include=\"..\\..\\LICENSE\" Link=\"LICENSE.txt\" CopyToOutputDirectory=\"PreserveNewest\" CopyToPublishDirectory=\"PreserveNewest\" />",
            RepoFile("src/Integra/Integra.csproj"));
        var release = RepoFile("tools/Build-Release.ps1");
        Assert.Contains("if (-not (Test-Path (Join-Path $stage 'LICENSE.txt'))) { throw \"Integra's LICENSE.txt was not published.\" }", release);
        // The zip and the installer are both made from that folder, after the check.
        Assert.True(release.IndexOf("'LICENSE.txt'", StringComparison.Ordinal) < release.IndexOf("== Zipping", StringComparison.Ordinal));
        Assert.Contains("Source: \"{#SourceDir}\\*\"; DestDir: \"{app}\"; Flags: recursesubdirs", RepoFile("installer/Integra.iss"));
    }
}
