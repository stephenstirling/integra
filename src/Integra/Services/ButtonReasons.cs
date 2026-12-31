namespace Integra.Services;

/// <summary>Why a button can't be used right now, in one sentence; empty when it can. Shown by mouse, by keyboard and to screen readers.</summary>
public static class ButtonReasons
{
    public const string Busy = "Integra is working on this app.";
    public const string NoRelease = "This app has no release to install yet.";
    public const string UpToDate = "You have the newest version.";
    public const string UpdatesItself = "This app updates itself, and its newest version isn't known.";
    public const string CantCompare = "The app numbers its versions differently, so Integra can't tell which is newer.";
    public const string InstallFirst = "Install it first.";
    public const string UnknownProgram = "Integra doesn't know which file starts this app. Open it from the Start menu.";
    public const string NotInstalled = "This app isn't installed.";
    public const string CantKeep = "This app updates itself, so Integra can't hold it back.";
    public const string NothingToUpdate = "Everything is up to date.";
    public const string AlreadyUpdating = "Updates are already being installed.";
    public const string AlreadyChecking = "Already checking.";
    public const string WaitForUpdates = "Wait until the other updates have finished.";

    /// <summary>Install, Update, Repair, "Up to date" and the like.</summary>
    public static string Primary(bool enabled, bool busy, bool installed, bool cantCompare, bool selfUpdates, bool unknownVersion) =>
        enabled ? "" : busy ? Busy : !installed ? NoRelease : cantCompare && !selfUpdates ? CantCompare : unknownVersion ? UpdatesItself
        : selfUpdates && cantCompare ? UpdatesItself : UpToDate;

    public static string Open(bool enabled, bool busy, bool installed) =>
        enabled ? "" : busy ? Busy : installed ? UnknownProgram : InstallFirst;

    public static string Remove(bool enabled, bool busy) => enabled ? "" : busy ? Busy : NotInstalled;

    /// <summary>Keep this version, on the Updates page.</summary>
    public static string Keep(bool enabled, bool busy) => enabled ? "" : busy ? Busy : CantKeep;

    public static string UpdateAll(bool enabled, bool updating) => enabled ? "" : updating ? AlreadyUpdating : NothingToUpdate;

    public static string RollBack(bool current, bool signed, bool present) =>
        current ? "This is the version you have now." : !present ? "The older copy is no longer on this PC." : !signed ? "The older copy has no signature to check." : "";
}
