using System.Diagnostics;
using System.Security.Principal;

namespace Integra.Services;

/// <summary>
/// Runs a housekeeping command an app describes for itself: the app's own program with plain switches, without a window,
/// for a limited time and never as administrator. What it returns is only for the record: nothing Integra does depends on it.
/// </summary>
public static class AppCommand
{
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

    /// <summary>Whether Integra itself runs as administrator: anything it starts would too. Replaced in tests.</summary>
    internal static Func<bool> IsAdministrator = () =>
    {
        using var me = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(me).IsInRole(WindowsBuiltInRole.Administrator);
    };

    /// <summary>
    /// The switches in <paramref name="command"/>, or null when it isn't the program at <paramref name="exePath"/> plus at
    /// least one plain switch. Without a switch the app would just open.
    /// </summary>
    public static IReadOnlyList<string>? Switches(string? command, string? exePath) =>
        ReleaseManifest.ParseStopCommand(command, Path.GetFileName(exePath ?? "")) is { Count: > 0 } switches ? switches : null;

    /// <summary>Runs it and waits. The exit code, or null when it wasn't run or didn't finish in time (it is then ended).</summary>
    public static async Task<int?> RunAsync(string? exePath, string? command, CancellationToken ct, TimeSpan? limit = null)
    {
        if (Switches(command, exePath) is not { } switches || !File.Exists(exePath) || IsAdministrator()) return null;
        // Not through the shell: a program that asks for administrator rights is then refused instead of prompting for them.
        var psi = new ProcessStartInfo(exePath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetTempPath(), // not the app's folder: that may be about to be deleted
        };
        foreach (var s in switches) psi.ArgumentList.Add(s);

        try
        {
            using var proc = Process.Start(psi);
            if (proc is null) return null;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(limit ?? Limit);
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
