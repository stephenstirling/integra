using System.Diagnostics;
using Integra.Services;
using Microsoft.Windows.AppNotifications;

namespace Integra.Shell;

/// <summary>
/// What the uninstaller runs ("Integra.exe --uninstall-cleanup") before it deletes Integra's files: closes a copy still
/// running in the notification area, removes the sign-in start entry and the notification registration, so nothing is
/// left pointing at a program that is gone. Settings and the app list in %LOCALAPPDATA%\Integra stay, for a reinstall.
/// </summary>
public static class UninstallCleanup
{
    public static int Run()
    {
        WaitForOtherCopiesToClose(TimeSpan.FromSeconds(10));
        Try(() => StartupService.Apply(enabled: false, startMinimized: false));
        Try(() => AppNotificationManager.Default.UnregisterAll());
        return 0;
    }

    /// <summary>
    /// The uninstaller asks the running copy to quit just before this; give it time, then end any copy from this folder that
    /// is still running, because its files are about to be deleted. Copies elsewhere (a portable ZIP) are left alone.
    /// </summary>
    private static void WaitForOtherCopiesToClose(TimeSpan wait)
    {
        var self = Environment.ProcessId;
        var exe = Path.Combine(AppContext.BaseDirectory, "Integra.exe");
        foreach (var process in Process.GetProcessesByName("Integra"))
        {
            using (process)
            {
                try
                {
                    if (process.Id == self || !string.Equals(process.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!process.WaitForExit((int)wait.TotalMilliseconds)) process.Kill();
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    // Already gone, or not ours to inspect.
                }
            }
        }
    }

    private static void Try(Action action)
    {
        try { action(); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Best effort: the uninstall goes on, and a leftover entry is harmless.
        }
    }
}
