using Integra.Services;
using Xunit;

namespace Integra.Tests;

public class StartMenuShortcutsTests
{
    [Fact]
    public void NamesWindowsRefusesBecomeUsable()
    {
        Assert.Equal("Porta", StartMenuShortcuts.SafeFileName("Porta"));
        Assert.Equal("A B", StartMenuShortcuts.SafeFileName("A/B"));
        Assert.Equal("Tool", StartMenuShortcuts.SafeFileName("Tool..."));
        Assert.Equal("App", StartMenuShortcuts.SafeFileName("???"));
    }

    [Fact]
    public void OnlyShortcutsIntoIntegrasAppsFolderCountAsIntegras()
    {
        var apps = Path.Combine(Path.GetTempPath(), "Integra", "Apps");
        Assert.True(StartMenuShortcuts.IsUnder(Path.Combine(apps, "porta", "0.3.4", "Porta.exe"), apps));
        Assert.False(StartMenuShortcuts.IsUnder(Path.Combine(apps + "Old", "Porta.exe"), apps));
        Assert.False(StartMenuShortcuts.IsUnder(Path.Combine(apps, "..", "Porta.exe"), apps));
    }
}
