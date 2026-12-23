namespace Integra.Services;

/// <summary>What an automatic update of Integra itself does next (see <see cref="SelfUpdateTiming.Decide"/>).</summary>
public enum SelfUpdateStep
{
    /// <summary>The window is closed to the tray and nothing is installing: install, and start back in the tray.</summary>
    InstallNow,
    /// <summary>An app install or update is running: wait for it to finish.</summary>
    WaitForInstalls,
    /// <summary>The window is open: "Installs when you close this window", with "Install now".</summary>
    WaitForWindow,
    /// <summary>The window has stayed open for <see cref="SelfUpdateTiming.OfferAgainAfter"/>: offer it again.</summary>
    OfferAgain,
}

/// <summary>
/// When Integra installs its own updates, so they don't interrupt: an automatic update waits while the window is open
/// or an install is running, and installs once the window is closed to the tray. An update the person starts installs
/// at once and reopens on the Updates page. After any update, one line says "Updated to x.y.z".
/// </summary>
public static class SelfUpdateTiming
{
    /// <summary>An update waiting this long for the window to close is offered again, so it can't wait forever.</summary>
    public static readonly TimeSpan OfferAgainAfter = TimeSpan.FromDays(3);

    /// <summary>A note to reopen on the Updates page counts only this long, so a failed install doesn't leave it behind.</summary>
    public static readonly TimeSpan ReopenNoteLasts = TimeSpan.FromMinutes(15);

    public const string WaitingMessage = "Installs when you close this window.";

    public static SelfUpdateStep Decide(bool windowOpen, bool installing, DateTimeOffset? waitingSince, DateTimeOffset now)
    {
        if (installing) return SelfUpdateStep.WaitForInstalls;
        if (!windowOpen) return SelfUpdateStep.InstallNow;
        return waitingSince is { } since && now - since >= OfferAgainAfter ? SelfUpdateStep.OfferAgain : SelfUpdateStep.WaitForWindow;
    }

    /// <summary>
    /// The installer always starts Integra back with --minimized. After an update the person started, the note saved
    /// just before it makes that start open the window on the Updates page instead.
    /// </summary>
    public static bool ReopenOnUpdates(DateTimeOffset? noteSavedUtc, DateTimeOffset nowUtc) =>
        noteSavedUtc is { } saved && nowUtc >= saved && nowUtc - saved <= ReopenNoteLasts;

    /// <summary>
    /// "Updated to 0.5.14" once Integra runs a newer version than last time. Not on a first install. A settings file
    /// saved by a version before this line existed has no version yet: that start is an update too.
    /// </summary>
    public static string? UpdatedLine(string? lastSeenVersion, string runningVersion, bool firstRun)
    {
        if (firstRun) return null;
        if (lastSeenVersion is not null && !VersionUtil.IsNewer(runningVersion, lastSeenVersion)) return null;
        return $"Updated to {runningVersion}";
    }

    public static string ReleasePage(string version) => $"https://github.com/stephenstirling/integra/releases/tag/v{version}";
}
