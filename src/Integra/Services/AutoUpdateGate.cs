namespace Integra.Services;

/// <summary>Decides which apps an unattended update may touch.</summary>
public static class AutoUpdateGate
{
    /// <summary>
    /// True when the app's process is running. Unattended updates leave such apps alone (the
    /// installer would have to close them) and pick them up on a later pass once they have exited.
    /// An unknown executable name counts as not running. An app that can be stopped and restarted (<paramref name="canRestart"/>) never has to wait.
    /// </summary>
    public static bool MustWaitForExit(string? exeName, Func<string, bool> isRunning, bool canRestart = false) =>
        !canRestart && !string.IsNullOrWhiteSpace(exeName) && isRunning(exeName);
}
