using Integra.Services;
using Xunit;

namespace Integra.Tests;

public class DownloadPathTests
{
    [Fact]
    public void A_copy_left_by_an_earlier_attempt_is_removed_and_the_name_reused()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var path = Path.Combine(dir, "Capta-Setup-1.1.2-x64.exe");
            File.WriteAllText(path, "old");
            File.WriteAllText(path + ".part", "old");

            Assert.Equal(path, InstallerService.FreeDownloadPath(path));
            Assert.False(File.Exists(path));
            Assert.False(File.Exists(path + ".part"));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void A_file_that_is_still_open_gets_a_fresh_name_beside_it()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var path = Path.Combine(dir, "Capta-Setup-1.1.2-x64.exe");
            using var open = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None); // a running setup holds its exe like this

            var fresh = InstallerService.FreeDownloadPath(path);

            Assert.NotEqual(path, fresh);
            Assert.Equal(dir, Path.GetDirectoryName(fresh));
            Assert.EndsWith("-Capta-Setup-1.1.2-x64.exe", fresh);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }
}
