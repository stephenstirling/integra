namespace Integra.Services;

/// <summary>Decides which apps an unattended update may touch.</summary>
public static class AutoUpdateGate
{
    /// <summary>
    /// True when the app's process is running. Unattended updates leave such apps alone (the
    /// installer would have to close them) and pick them up on a later pass once they have exited.
    /// An unknown executable name counts as not running.
    /// </summary>
    public static bool MustWaitForExit(string? exeName, Func<string, bool> isRunning) =>
        !string.IsNullOrWhiteSpace(exeName) && isRunning(exeName);
}
