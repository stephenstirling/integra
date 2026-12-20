using Integra.Models;

namespace Integra.Services;

/// <summary>What an automatic update of a third-party app does at this check.</summary>
public enum AutoUpdateDecision
{
    /// <summary>Automatic updates are off for the app, or there is nothing Integra can install.</summary>
    None,
    /// <summary>Update it now with winget, silently.</summary>
    Update,
    /// <summary>The app is running: try again at the next check or the next sign-in. Integra never closes it.</summary>
    WaitUntilClosed,
    /// <summary>The app has downloaded its own update; it applies it the next time it starts. Integra starts and restarts nothing.</summary>
    LeaveToApp,
    /// <summary>The last automatic try failed less than a day ago.</summary>
    TryTomorrow,
    /// <summary>Three tries in a row failed: automatic updates of the app have stopped until an update works.</summary>
    Stopped,
    /// <summary>Installed for all users, so its update would bring up an administrator prompt: the person updates it.</summary>
    NeedsAdministrator,
}

/// <summary>The facts about one third-party app that decide whether it is updated automatically.</summary>
public sealed record AutoUpdateCandidate(
    bool On, bool HasWinget, bool UpdateAvailable, bool UpdateReady, bool Running, bool NeedsAdministrator, AutoUpdateFailure? Failure);

/// <summary>
/// Automatic, silent updates of third-party apps with winget (Settings > "Update third-party apps automatically", and each
/// app's own "Update automatically" switch). Only for an app that isn't running, never more than one failed try per app a
/// day, and none after three failures in a row.
/// </summary>
public static class ThirdPartyAutoUpdate
{
    public const int MaxFailures = 3;
    public static readonly TimeSpan RetryAfter = TimeSpan.FromDays(1);

    /// <summary>The app's own switch when the person changed it, otherwise the setting for all third-party apps.</summary>
    public static bool IsOn(string appId, bool allApps, IReadOnlyDictionary<string, bool> perApp) =>
        perApp.TryGetValue(appId, out var on) ? on : allApps;

    /// <summary>The per-app choices after the person sets one app's switch: kept only where it differs from the setting for all.</summary>
    public static void SetForApp(string appId, bool on, bool allApps, IDictionary<string, bool> perApp)
    {
        if (on == allApps) perApp.Remove(appId);
        else perApp[appId] = on;
    }

    public static AutoUpdateDecision Decide(AutoUpdateCandidate app, DateTimeOffset now)
    {
        if (!app.On) return AutoUpdateDecision.None;
        if (app.UpdateReady) return AutoUpdateDecision.LeaveToApp;
        if (!app.UpdateAvailable || !app.HasWinget) return AutoUpdateDecision.None;
        if (app.Failure is { Count: >= MaxFailures }) return AutoUpdateDecision.Stopped;
        if (app.Failure is { } f && now - f.LastAttemptUtc < RetryAfter) return AutoUpdateDecision.TryTomorrow;
        if (app.NeedsAdministrator) return AutoUpdateDecision.NeedsAdministrator;
        if (app.Running) return AutoUpdateDecision.WaitUntilClosed;
        return AutoUpdateDecision.Update;
    }

    /// <summary>The failure record after one more failed try.</summary>
    public static AutoUpdateFailure Failed(AutoUpdateFailure? before, string version, string error, DateTimeOffset now) => new()
    {
        Count = (before?.Count ?? 0) + 1,
        LastAttemptUtc = now,
        Version = version,
        Error = error,
    };

    /// <summary>
    /// True when the app lives where only an administrator may write (Program Files, Windows), or where isn't known: its
    /// installer would ask for administrator rights, which an unattended update must never pop up.
    /// </summary>
    public static bool NeedsAdministrator(string? exePath, IEnumerable<string>? protectedFolders = null)
    {
        if (string.IsNullOrWhiteSpace(exePath)) return true;
        string full;
        try { full = Path.GetFullPath(Environment.ExpandEnvironmentVariables(exePath)); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return true; }
        foreach (var folder in protectedFolders ?? ProtectedFolders())
        {
            if (folder.Length == 0) continue;
            var root = folder.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private static IEnumerable<string> ProtectedFolders() => new[]
    {
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        Environment.GetEnvironmentVariable("ProgramW6432") ?? "",
        Environment.GetFolderPath(Environment.SpecialFolder.Windows),
    };

    /// <summary>What the app's details page and Updates row say about its automatic update; empty when there's nothing to say.</summary>
    public static string Note(AutoUpdateDecision decision, string name, AutoUpdateFailure? failure) => decision switch
    {
        AutoUpdateDecision.WaitUntilClosed => $"Updates automatically once {name} is closed. Integra never closes it; it tries again at the next check or the next time you sign in.",
        AutoUpdateDecision.LeaveToApp => $"{name} has already downloaded its update and finishes it the next time it starts. Integra doesn't restart it.",
        AutoUpdateDecision.TryTomorrow => $"The last automatic update failed, so Integra tries again tomorrow. {Reason(failure)}",
        AutoUpdateDecision.Stopped => $"Automatic updates of {name} stopped after {MaxFailures} failed tries. {Reason(failure)} Click Update to try it yourself; a successful update starts them again.",
        AutoUpdateDecision.NeedsAdministrator => $"{name} is installed for all users, so its update needs an administrator prompt. Integra doesn't update it automatically; click Update, or Update all-users apps on the Updates page for one prompt for all of them.",
        _ => "",
    };

    private static string Reason(AutoUpdateFailure? failure) =>
        failure?.Error is { Length: > 0 } error ? $"Last error: {error.TrimEnd('.')}." : "";
}
