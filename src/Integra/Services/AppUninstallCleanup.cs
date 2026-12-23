using System.Diagnostics;
using Integra.Models;

namespace Integra.Services;

/// <summary>
/// Lets an app Integra unpacked remove what it added to Windows (Porta's sign-in task) just before its folder is deleted.
/// Best effort: the uninstall goes on whatever happens here.
/// </summary>
public static class AppUninstallCleanup
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    /// <summary>
    /// The switches to run, or null when there is nothing to run: no command, a version from before it existed (that one
    /// would just start normally), or a command that isn't the app's own exe with plain switches.
    /// </summary>
    public static IReadOnlyList<string>? Switches(CatalogEntry entry, InstallRecord record)
    {
        if (record.Kind != InstallKind.Portable || entry.UninstallCommand.Length == 0 || entry.UninstallCommandSince.Length == 0) return null;
        if (record.Version.Length == 0 || VersionUtil.IsNewer(entry.UninstallCommandSince, record.Version)) return null;
        var switches = ReleaseManifest.ParseStopCommand(entry.UninstallCommand, Path.GetFileName(record.Path ?? ""));
        return switches is { Count: > 0 } ? switches : null;
    }

    /// <summary>Runs it and waits. The exit code, or null when it didn't run or didn't finish in time.</summary>
    public static async Task<int?> RunAsync(CatalogEntry entry, InstallRecord record, CancellationToken ct)
    {
        if (Switches(entry, record) is not { } switches || !File.Exists(record.Path)) return null;
        var psi = new ProcessStartInfo(record.Path)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetTempPath(), // not the app's folder: that is about to be deleted
        };
        foreach (var s in switches) psi.ArgumentList.Add(s);

        try
        {
            using var proc = Process.Start(psi);
            if (proc is null) return null;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(Timeout);
            try { await proc.WaitForExitAsync(timeout.Token).ConfigureAwait(false); }
            catch (OperationCanceledException)
            {
                proc.Kill(); // the helper Integra itself just started; left running it would lock the folder
                ct.ThrowIfCancellationRequested();
                return null;
            }
            return proc.ExitCode;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { return null; }
    }
}
