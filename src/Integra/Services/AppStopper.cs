using System.Diagnostics;

namespace Integra.Services;

/// <summary>Closes a running app the way the app itself asks for (its stopCommand, e.g. "Porta.exe --quit").</summary>
public static class AppStopper
{
    private static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan ExitTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// True when the app is no longer running: it wasn't, or its stop command exited with code 0 and the process then went away.
    /// False when it is still running, there is no usable stop command (apps released without one, like Porta v0.1.0),
    /// or the command failed. Nothing is ever force-closed.
    /// </summary>
    public static async Task<bool> StopAsync(string? exePath, string? stopCommand, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(exePath)) return false;
        var exeName = Path.GetFileName(exePath);
        if (!IsRunning(exeName)) return true;

        // Only the app's own exe, from where Integra put it, with plain switches. The command comes from the
        // release's description, so it is never run as a shell command line.
        var switches = ReleaseManifest.ParseStopCommand(stopCommand, exeName);
        if (switches is null || !File.Exists(exePath)) return false;

        var psi = new ProcessStartInfo(exePath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(exePath)!,
        };
        foreach (var s in switches) psi.ArgumentList.Add(s);

        try
        {
            using var proc = Process.Start(psi);
            if (proc is null) return false;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(CommandTimeout);
            try { await proc.WaitForExitAsync(timeout.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return false; }
            if (proc.ExitCode != 0) return false;
        }
        catch (System.ComponentModel.Win32Exception) { return false; }

        // Exit code 0 isn't enough on its own: an older build that doesn't know the switch just starts normally.
        var until = DateTime.UtcNow + ExitTimeout;
        while (IsRunning(exeName) && DateTime.UtcNow < until)
            await Task.Delay(100, ct).ConfigureAwait(false);
        return !IsRunning(exeName);
    }

    /// <summary>
    /// Waits until no copy of the app is left, so a new version never runs beside the one it replaces (two copies of
    /// Porta would both hold the Win key and the Start button). False when one is still there after the time limit.
    /// </summary>
    public static async Task<bool> WaitUntilGoneAsync(string exeFileName, TimeSpan limit, CancellationToken ct = default)
    {
        var watch = Stopwatch.StartNew();
        while (IsRunning(exeFileName))
        {
            if (watch.Elapsed >= limit) return false;
            await Task.Delay(100, ct).ConfigureAwait(false);
        }
        return true;
    }

    /// <summary>Replaced in tests, so the person's own copy of an app doesn't count.</summary>
    internal static Func<string, bool> IsRunning = AnyNamed;

    private static bool AnyNamed(string exeFileName)
    {
        try
        {
            var procs = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exeFileName));
            foreach (var p in procs) p.Dispose();
            return procs.Length > 0;
        }
        catch { return false; }
    }
}
