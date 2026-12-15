using Integra.Models;
using Integra.Services;
using Xunit;

namespace Integra.Tests;

/// <summary>
/// The clean-up after a portable update keeps the version it replaced, so rollback has something to go back to. Uses the
/// layout Integra really makes: the zip unpacks into its own sub-folder (porta\0.3.9\Porta-0.3.9-win-x64\Porta.exe).
/// </summary>
public sealed class KeepOldVersionTests : IDisposable
{
    private readonly string _apps = Path.Combine(Path.GetTempPath(), "integra-keep-" + Guid.NewGuid().ToString("N"), "porta");

    public void Dispose()
    {
        try { Directory.Delete(Path.GetDirectoryName(_apps)!, recursive: true); } catch { }
    }

    /// <summary>Makes Apps\porta\{version}\{subFolder}\Porta.exe (and Porta.dll) and returns the exe's path.</summary>
    private string Version(string version, string? subFolder = "")
    {
        var dir = Path.Combine(_apps, version, subFolder == "" ? $"Porta-{version}-win-x64" : subFolder ?? "");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "Porta.dll"), "");
        var exe = Path.Combine(dir, "Porta.exe");
        File.WriteAllText(exe, "");
        return exe;
    }

    private static InstallRecord Record(string version, string exe, params InstallHistoryEntry[] history) => new()
    {
        Id = "porta", Version = version, Kind = InstallKind.Portable, Path = exe, ExeName = "Porta.exe",
        AssetName = $"Porta-{version}-win-x64.zip", StopCommand = "Porta.exe --quit",
        SignerThumbprint = "D341E7E329C364E1F5C20FD39D1A6536FE31DD10", History = history.ToList(),
    };

    private string[] VersionFolders() => Directory.GetDirectories(_apps).Select(Path.GetFileName).Order().ToArray()!;

    [Fact]
    public void An_update_keeps_the_replaced_version_folder_and_fills_the_rollback_list()
    {
        var oldExe = Version("0.3.9");
        var previous = Record("0.3.9", oldExe);
        var newExe = Version("0.4.0");

        InstallerService.RemoveOldVersions(_apps, Path.Combine(_apps, "0.4.0"), previous);

        Assert.Equal(new[] { "0.3.9", "0.4.0" }, VersionFolders());
        Assert.True(File.Exists(oldExe));

        var history = InstallerService.HistoryAfterInstall(previous, Record("0.4.0", newExe));
        var back = Assert.Single(history);
        Assert.Equal("0.3.9", back.Version);
        Assert.Equal(oldExe, back.Path);
        Assert.Equal("D341E7E329C364E1F5C20FD39D1A6536FE31DD10", back.SignerThumbprint);
    }

    [Fact]
    public void Versions_no_longer_in_the_rollback_list_are_removed()
    {
        var oldest = Version("0.3.7");
        var older = Version("0.3.8");
        var old = Version("0.3.9");
        Version("0.4.0");
        var previous = Record("0.3.9", old,
            new InstallHistoryEntry { Version = "0.3.8", Path = older, SignerThumbprint = "D341E7E329C364E1F5C20FD39D1A6536FE31DD10" },
            new InstallHistoryEntry { Version = "0.3.7", Path = oldest, SignerThumbprint = "D341E7E329C364E1F5C20FD39D1A6536FE31DD10" });
        Directory.CreateDirectory(Path.Combine(_apps, "0.3.6", "Porta-0.3.6-win-x64"));   // left over, not listed anywhere

        InstallerService.RemoveOldVersions(_apps, Path.Combine(_apps, "0.4.0"), previous);

        Assert.Equal(new[] { "0.3.7", "0.3.8", "0.3.9", "0.4.0" }, VersionFolders());
    }

    [Fact]
    public void A_zip_without_a_sub_folder_keeps_its_version_folder_too()
    {
        var oldExe = Version("0.3.9", subFolder: null);   // Apps\porta\0.3.9\Porta.exe
        Version("0.4.0", subFolder: null);

        InstallerService.RemoveOldVersions(_apps, Path.Combine(_apps, "0.4.0"), Record("0.3.9", oldExe));

        Assert.Equal(new[] { "0.3.9", "0.4.0" }, VersionFolders());
    }
}
