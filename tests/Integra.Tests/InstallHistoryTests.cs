using Integra.Models;
using Integra.Services;
using System.Text.Json;
using Xunit;

namespace Integra.Tests;

public sealed class InstallHistoryTests
{
    [Fact]
    public void PreviousPortableVersionsSurviveSettingsSerialization()
    {
        var record = new InstallRecord
        {
            Id = "porta",
            Version = "2.0.0",
            Kind = InstallKind.Portable,
            Path = @"C:\Integra\Apps\porta\2.0.0\Porta.exe",
            History =
            {
                new InstallHistoryEntry
                {
                    Version = "1.9.0",
                    Path = @"C:\Integra\Apps\porta\1.9.0\Porta.exe",
                    ExeName = "Porta.exe",
                    SignerThumbprint = "ABC123",
                    InstalledAt = DateTimeOffset.Parse("2026-10-01T12:00:00Z")
                }
            }
        };

        var json = JsonSerializer.Serialize(record, JsonFile.Options);
        var restored = JsonSerializer.Deserialize<InstallRecord>(json, JsonFile.Options);

        Assert.NotNull(restored);
        var previous = Assert.Single(restored!.History);
        Assert.Equal("1.9.0", previous.Version);
        Assert.Equal(@"C:\Integra\Apps\porta\1.9.0\Porta.exe", previous.Path);
        Assert.Equal("ABC123", previous.SignerThumbprint);
    }
}

public sealed class StartupCommandTests
{
    [Fact]
    public void StartupCommandQuotesPathsContainingSpaces()
    {
        Assert.Equal("\"C:\\Program Files\\Integra\\Integra.exe\"", StartupService.BuildCommand(@"C:\Program Files\Integra\Integra.exe", false));
    }

    [Fact]
    public void StartupCommandAddsMinimizedSwitchOnlyWhenRequested()
    {
        Assert.Equal("\"C:\\Integra\\Integra.exe\" --minimized", StartupService.BuildCommand(@"C:\Integra\Integra.exe", true));
    }
}
