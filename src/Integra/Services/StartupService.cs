using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Integra.Services;

/// <summary>Manages the current user's Windows logon entry. No elevation or background service is required.</summary>
public static class StartupService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Integra";

    /// <summary>A copy run from a build folder (bin\...) is a test build. It never updates itself and never touches the sign-in entry, which is the installed copy's.</summary>
    public static bool IsTestBuild(string folder) =>
        folder.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase);

    [SupportedOSPlatform("windows")]
    public static void Apply(bool enabled, bool startMinimized)
    {
        if (IsTestBuild(AppContext.BaseDirectory)) return;
        using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true)
            ?? throw new InvalidOperationException("Windows couldn't open the current user's startup settings.");

        if (!enabled)
        {
            key.DeleteValue(ValueName, throwOnMissingValue: false);
            return;
        }

        var executable = Path.Combine(AppContext.BaseDirectory, "Integra.exe");
        if (!File.Exists(executable))
            throw new FileNotFoundException("Integra.exe couldn't be found, so startup registration was not changed.", executable);

        var command = $"\"{executable}\"{(startMinimized ? " --minimized" : "")}";
        key.SetValue(ValueName, command, RegistryValueKind.String);
    }

    public static string BuildCommand(string executable, bool startMinimized) =>
        $"\"{executable}\"{(startMinimized ? " --minimized" : "")}";
}
