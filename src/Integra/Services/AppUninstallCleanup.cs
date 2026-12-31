using Integra.Models;

namespace Integra.Services;

/// <summary>
/// Lets an app Integra unpacked remove what it added to Windows (Porta's sign-in task, Arca's "Open with" and menu entries) just before its folder is deleted.
/// Best effort: the uninstall goes on whatever happens here.
/// </summary>
public static class AppUninstallCleanup
{
    /// <summary>
    /// The switches to run, or null when there is nothing to run: no command, a version from before it existed (that one
    /// would just start normally), or a command that isn't the app's own exe with plain switches.
    /// </summary>
    public static IReadOnlyList<string>? Switches(CatalogEntry entry, InstallRecord record)
    {
        if (record.Kind != InstallKind.Portable || entry.UninstallCommand.Length == 0 || entry.UninstallCommandSince.Length == 0) return null;
        if (record.Version.Length == 0 || VersionUtil.IsNewer(entry.UninstallCommandSince, record.Version)) return null;
        return AppCommand.Switches(entry.UninstallCommand, record.Path);
    }

    /// <summary>Runs it and waits. The exit code, or null when it didn't run or didn't finish in time.</summary>
    public static async Task<int?> RunAsync(CatalogEntry entry, InstallRecord record, CancellationToken ct) =>
        Switches(entry, record) is null ? null : await AppCommand.RunAsync(record.Path, entry.UninstallCommand, ct).ConfigureAwait(false);
}
