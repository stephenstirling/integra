using Integra.Services;
using System.Text.Json.Serialization;

namespace Integra.Models;

/// <summary>One app in Assets/catalog.json.</summary>
public sealed class CatalogEntry
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    public string Owner { get; init; } = "";
    public string Repo { get; init; } = "";
    public int Order { get; init; }
    public string Icon { get; init; } = "";

    /// <summary>"suite" (Stephen Stirling's own apps, the default) or "thirdParty" (someone else's open-source app).</summary>
    public string Source { get; init; } = "suite";
    /// <summary>Third-party apps only: who makes the app, shown to the person before they install it.</summary>
    public string Publisher { get; init; } = "";
    /// <summary>Third-party apps only: the licence as the project states it, for example "MIT or Apache-2.0".</summary>
    public string License { get; init; } = "";
    /// <summary>
    /// For repositories that publish several products or tag styles: only releases whose tag starts with this text
    /// count (for example "artcraft-v"), and the rest of the tag is the version. Empty means every release counts.
    /// </summary>
    public string TagPrefix { get; init; } = "";
    /// <summary>When a release offers both a .exe and an .msi, the extension to prefer (for example ".exe").</summary>
    public string PreferExtension { get; init; } = "";

    /// <summary>How to recognise a copy installed outside Integra. Omitted: match the program name and, for suite apps, the publisher.</summary>
    public DetectRule? Detect { get; init; }

    /// <summary>Where releases come from: "github" (default) or "videolan" (VideoLAN's own download server, for VLC, which has no GitHub releases).</summary>
    public string Provider { get; init; } = "github";
    /// <summary>Windows Package Manager ID (for example "VideoLAN.VLC"). When set and winget works, winget installs and updates the app; Provider/GitHub is the fallback.</summary>
    public string WingetId { get; init; } = "";
    /// <summary>Project page shown instead of the GitHub repository when the app isn't distributed through GitHub.</summary>
    public string Homepage { get; init; } = "";
    /// <summary>The app's own release notes page (https), linked from an update when winget's manifest names none.</summary>
    public string ReleaseNotes { get; init; } = "";

    /// <summary>Command-line switches that make this app's setup program (.exe) install without windows (NSIS "/S", Inno "/VERYSILENT"). Empty means its setup is interactive.</summary>
    public string SilentArgs { get; init; } = "";
    /// <summary>
    /// How to close the app before an update when its release has no integra-app.json to say so ("Scripta.exe --quit"):
    /// the app's exe plus plain switches, run from where the app is installed.
    /// </summary>
    public string StopCommand { get; init; } = "";
    /// <summary>
    /// Portable apps only: run just before Integra deletes the app's folder, so the app can remove what it added to Windows
    /// ("Porta.exe --uninstall-cleanup" removes its sign-in task). The app's exe plus plain switches, like a stop command.
    /// </summary>
    public string UninstallCommand { get; init; } = "";
    /// <summary>The first version that knows <see cref="UninstallCommand"/>; an older one would just start normally, so it is never run there.</summary>
    public string UninstallCommandSince { get; init; } = "";
    /// <summary>
    /// True for apps that run all day (a Start menu replacement, a tray tool). An unattended update may close one with its
    /// stop command and start it again afterwards instead of waiting for the person to quit it. Needs a stop command.
    /// </summary>
    public bool RunsInBackground { get; init; }
    /// <summary>Switches for starting a <see cref="RunsInBackground"/> app again after an update so it comes up quietly ("--startup").</summary>
    public string BackgroundLaunchArgs { get; init; } = "";
    /// <summary>Set for apps that are a command-line tool rather than an installed program.</summary>
    public ToolSpec? Tool { get; init; }
    /// <summary>What the app can be the default for, in plain words ("PDF files"). Empty means no Set as default button.</summary>
    public string DefaultFor { get; init; } = "";
    /// <summary>The name the app registers in Windows' Default apps list when it differs from <see cref="Name"/>.</summary>
    public string DefaultAppName { get; init; } = "";
    /// <summary>A caution shown with the third-party notice before the first install (for example that an app breaks another service's rules).</summary>
    public string Warning { get; init; } = "";
    /// <summary>
    /// True for apps that update themselves (Steam). Integra never updates them automatically; it shows when they are behind,
    /// when they have downloaded an update that a restart finishes, and offers winget's update by hand.
    /// </summary>
    public bool SelfUpdates { get; init; }
    /// <summary>The sign this app leaves when it has downloaded an update it hasn't started yet (SelfUpdatingApps.AppFolders or NewExe); empty when there's no reliable one.</summary>
    public string PendingUpdate { get; init; } = "";
    /// <summary>
    /// A program that starts the app properly (%VARIABLES% allowed), used by Open instead of the app's own exe. For Discord this is
    /// Update.exe: the exe Integra found sits in a versioned folder that Discord's own updates leave behind.
    /// </summary>
    public string LaunchPath { get; init; } = "";
    public string LaunchArgs { get; init; } = "";
    /// <summary>Added by the person from winget (not shipped in the catalog), so it can be taken off the list again.</summary>
    [JsonIgnore] public bool AddedByUser { get; init; }

    /// <summary>True for apps Integra can only find and open, not install: no package source exists, so Install opens the maker's download page.</summary>
    [JsonIgnore] public bool IsWebOnly => Provider.Equals("web", StringComparison.OrdinalIgnoreCase);
    [JsonIgnore] public bool IsWingetOnly => Provider.Equals("winget", StringComparison.OrdinalIgnoreCase);
    [JsonIgnore] public bool IsVideoLan => Provider.Equals("videolan", StringComparison.OrdinalIgnoreCase);
    [JsonIgnore] public string SourceName => IsVideoLan ? "VideoLAN's download server" : IsWingetOnly ? "winget" : IsWebOnly ? "the maker's website" : "GitHub";
    [JsonIgnore] public bool HasWinget => WingetId.Length > 0;
    [JsonIgnore] public bool IsThirdParty => Source.Equals("thirdParty", StringComparison.OrdinalIgnoreCase);
    [JsonIgnore] public string RepoSlug => $"{Owner}/{Repo}";
    [JsonIgnore] public string RepoUrl => Homepage.Length > 0 ? Homepage : $"https://github.com/{Owner}/{Repo}";
}

/// <summary>An app that is a small command-line tool run on demand (Vencord's installer), not a program that is installed and opened.</summary>
public sealed class ToolSpec
{
    /// <summary>Exact name of the release file to download (a release may offer a GUI and a command-line version).</summary>
    public string PreferAsset { get; init; } = "";
    public string InstallArgs { get; init; } = "";
    public string RepairArgs { get; init; } = "";
    public string UninstallArgs { get; init; } = "";
    /// <summary>Catalog id of the app that must be installed first (discord). Install several adds it ahead of this one.</summary>
    public string RequiresApp { get; init; } = "";
    /// <summary>A folder pattern (with * in folder names, %VARIABLES% allowed) that exists once the required program has finished its own first-run setup. The tool waits for it.</summary>
    public string ReadyPath { get; init; } = "";
    /// <summary>Name in Windows' installed-programs list of the program this tool modifies. Installing is refused while it is missing.</summary>
    public string RequiresProgram { get; init; } = "";
    /// <summary>
    /// Versioned folders of the modified program (* in folder names, %VARIABLES% allowed). With <see cref="AppliedFile"/>, tells
    /// whether the tool's change is still in place: the program's own updates make a new folder without it.
    /// </summary>
    public string AppliedIn { get; init; } = "";
    /// <summary>A file, relative to the newest <see cref="AppliedIn"/> folder, that exists only while the change is applied.</summary>
    public string AppliedFile { get; init; } = "";

    /// <summary>True when the change is applied, false when the program updated and lost it, null when that can't be told.</summary>
    public bool? IsApplied() =>
        AppliedIn.Length == 0 || AppliedFile.Length == 0 ? null : PathGlob.ExistsInNewest(AppliedIn, AppliedFile);
}

/// <summary>Catalog hints for finding an app that was installed by its own setup or the Store.</summary>
public sealed class DetectRule
{
    /// <summary>MSIX package name (for example "StephenStirling.Capta"), checked first.</summary>
    public string PackageName { get; init; } = "";
    /// <summary>Name shown in Windows' installed-programs list. Empty means the catalog name.</summary>
    public string DisplayName { get; init; } = "";
    /// <summary>Text the program's publisher must contain. Empty means any publisher.</summary>
    public string Publisher { get; init; } = "";
    /// <summary>Program file to look for in the install folder when Windows doesn't say which file starts the app.</summary>
    public string ExeName { get; init; } = "";
    /// <summary>Usual locations of the program file (environment variables and * in folder names allowed), tried when Windows' list doesn't name it.</summary>
    public string[] ExePaths { get; init; } = Array.Empty<string>();
}

public enum InstallKind
{
    /// <summary>.msix / .msixbundle / .appx, installed for the current user with Add-AppxPackage.</summary>
    Msix,
    /// <summary>A .zip unpacked into %LOCALAPPDATA%\Integra\Apps\&lt;id&gt;\&lt;version&gt;.</summary>
    Portable,
    /// <summary>A setup .exe/.msi run by the user; Integra only remembers the version.</summary>
    Installer,
    /// <summary>A command-line tool kept in Integra's own folder and run to patch or repair another program.</summary>
    Tool,
}

/// <summary>What Integra installed, kept in %LOCALAPPDATA%\Integra\installed.json.</summary>
public sealed class InstallRecord
{
    public string Id { get; set; } = "";
    public string Version { get; set; } = "";
    public InstallKind Kind { get; set; }
    /// <summary>Portable: full path of the exe. Msix: the package's install folder. Installer: null.</summary>
    public string? Path { get; set; }
    public string? ExeName { get; set; }
    public string? PackageName { get; set; }
    public string? PackageFullName { get; set; }
    /// <summary>Msix only: "PackageFamilyName!AppId", used to launch through the shell.</summary>
    public string? LaunchTarget { get; set; }
    public string AssetName { get; set; } = "";
    /// <summary>Portable apps released with an integra-app.json: how to close this installed version (e.g. "Porta.exe --quit"). Null when its release had none.</summary>
    public string? StopCommand { get; set; }
    /// <summary>How this version points Windows at itself, from its integra-app.json (e.g. "Arca.exe --register"). Null when it has none.</summary>
    public string? RegisterCommand { get; set; }
    /// <summary>Apps released with an integra-app.json: the certificate thumbprint the portable exe or the setup was verified against.</summary>
    /// <summary>Set when winget installed this app, so Uninstall goes through winget too.</summary>
    public string? WingetId { get; set; }
    /// <summary>Tool apps: the switches that repair the patch (for example after the target program updated).</summary>
    public string? RepairArgs { get; set; }
    /// <summary>Tool apps: the switches that undo the patch.</summary>
    public string? UninstallArgs { get; set; }
    public string? SignerThumbprint { get; set; }
    /// <summary>This version's date: every update sets it again.</summary>
    public DateTimeOffset InstalledAt { get; set; }
    /// <summary>The first install, kept through updates since 0.6.0; null when it isn't known (AppFacts).</summary>
    public DateTimeOffset? FirstInstalledAt { get; set; }
    /// <summary>Previously installed, locally retained portable versions that passed signature verification.</summary>
    public List<InstallHistoryEntry> History { get; set; } = new();

    /// <summary>"detected" for a copy Windows already had when Integra looked; empty for installs Integra made. Detected records live in memory only.</summary>
    public string Origin { get; set; } = "";
    [JsonIgnore] public bool IsDetected => Origin == DetectedOrigin;
    public const string DetectedOrigin = "detected";
}

public sealed class InstallHistoryEntry
{
    public string Version { get; set; } = "";
    public string Path { get; set; } = "";
    public string ExeName { get; set; } = "";
    public string AssetName { get; set; } = "";
    public string? StopCommand { get; set; }
    /// <summary>How this version points Windows at itself, from its integra-app.json (e.g. "Arca.exe --register"). Null when it has none.</summary>
    public string? RegisterCommand { get; set; }
    public string SignerThumbprint { get; set; } = "";
    public DateTimeOffset InstalledAt { get; set; }
}

public sealed class ReleaseAsset
{
    public string Name { get; init; } = "";
    public long Size { get; init; }
    public string Url { get; init; } = "";
    /// <summary>Lower-case hex SHA-256 when GitHub reports a digest for the asset, otherwise null.</summary>
    public string? Sha256 { get; init; }
    /// <summary>True when the file may be served from a mirror host after redirects, because its checksum (required) was read from the official server.</summary>
    public bool MirrorsAllowed { get; init; }
    /// <summary>GitHub's API address for the file. Private repositories can only be downloaded through it, with the person's access token.</summary>
    public string ApiUrl { get; init; } = "";
    /// <summary>True when the release was read with an access token, so the file must be fetched through <see cref="ApiUrl"/>.</summary>
    public bool ViaApi { get; init; }
}

public sealed class ReleaseInfo
{
    public string Tag { get; init; } = "";
    /// <summary>The tag without a leading "v".</summary>
    public string Version { get; init; } = "";
    public string HtmlUrl { get; init; } = "";
    /// <summary>True when <see cref="HtmlUrl"/> is the app's website rather than this release's notes.</summary>
    public bool LinkIsWebsite { get; init; }
    /// <summary>"winget" when the version came from Windows Package Manager and winget will do the install; empty otherwise.</summary>
    public string Provider { get; init; } = "";
    public string Body { get; init; } = "";
    public IReadOnlyList<ReleaseAsset> Assets { get; init; } = Array.Empty<ReleaseAsset>();
}

public enum AppStatus { NotInstalled, Installed, UpdateAvailable, NeedsRepair, Working, Error }

public enum CheckState { Unchecked, Ok, NoRelease, Failed }

public enum ThemeChoice { System, Light, Dark }

public enum AccentChoice { Integra, Windows }

public sealed class AppSettings
{
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public ThemeChoice Theme { get; set; } = ThemeChoice.System;
    /// <summary>The color of the main buttons, switches, links and the selected app (AccentPalette).</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public AccentChoice AccentColor { get; set; } = AccentChoice.Integra;
    /// <summary>Install newer app releases by itself (apps that are running are skipped until closed).</summary>
    public bool AutoUpdate { get; set; } = true;
    /// <summary>Set once the on-by-default change has been applied to a settings file saved before it existed.</summary>
    public bool AutoUpdateDefaultApplied { get; set; }
    /// <summary>Install a newer Integra by itself when one is published (installed copies only, never a build folder).</summary>
    public bool AutoUpdateIntegra { get; set; } = true;
    /// <summary>The Integra version last seen in its window, for the "Updated to x.y.z" line (SelfUpdateTiming).</summary>
    public string? LastSeenVersion { get; set; }
    /// <summary>Set just before an update the person started: the restart after it opens on the Updates page.</summary>
    public DateTimeOffset? ReopenOnUpdatesNoteUtc { get; set; }
    /// <summary>12 or 24.</summary>
    public int CheckIntervalHours { get; set; } = 24;
    /// <summary>False hides the third-party section and skips checking those repositories.</summary>
    public bool ShowThirdParty { get; set; } = true;
    /// <summary>
    /// Register Integra in the current user's Windows startup list. On by default: automatic updates only happen while
    /// Integra runs.
    /// </summary>
    public bool StartWithWindows { get; set; } = true;
    /// <summary>Start minimized when launched by Windows startup: in the notification area when <see cref="KeepRunningInTray"/> is on.</summary>
    public bool StartMinimized { get; set; } = true;
    /// <summary>Set once the start-with-Windows default has been applied to a settings file saved before it existed.</summary>
    public bool StartupDefaultApplied { get; set; }
    /// <summary>Closing the window leaves Integra running in the notification area, so automatic updates and checks go on.</summary>
    public bool KeepRunningInTray { get; set; } = true;
    /// <summary>Show Windows notifications for updates, finished automatic updates and apps that need repair.</summary>
    public bool ShowNotifications { get; set; } = true;
    /// <summary>What has already been notified (see NotificationPlanner), so a restart doesn't say it again.</summary>
    public List<string> NotifiedKeys { get; set; } = new();
    /// <summary>Automatic updates only run from this hour (0–23, local time) up to <see cref="UpdateWindowEnd"/>; null means any time.</summary>
    public int? UpdateWindowStart { get; set; }
    public int? UpdateWindowEnd { get; set; }
    /// <summary>Local time automatic updates first had to wait for the chosen hours; null while none are waiting (UpdateWindow).</summary>
    public DateTime? UpdatesWaitingSince { get; set; }
    /// <summary>Automatic updates wait while the connection is metered (a phone hotspot, a capped plan).</summary>
    public bool AvoidMeteredConnections { get; set; } = true;
    /// <summary>
    /// Update third-party apps silently with winget, accepting each app's installer terms for the person. Off by default.
    /// Each app's own switch (<see cref="ThirdPartyAutoUpdateApps"/>) overrides it.
    /// </summary>
    public bool AutoUpdateThirdParty { get; set; }
    /// <summary>App id to the person's own choice for that app, kept only where it differs from <see cref="AutoUpdateThirdParty"/>.</summary>
    public Dictionary<string, bool> ThirdPartyAutoUpdateApps { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>App id to its failed automatic updates in a row; removed once an update of the app works.</summary>
    public Dictionary<string, AutoUpdateFailure> ThirdPartyAutoUpdateFailures { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Apps the person added from winget; they appear with the third-party apps.</summary>
    public List<CustomApp> CustomApps { get; set; } = new();
    /// <summary>App id to exact release version the person chose to skip.</summary>
    public Dictionary<string, string> SkippedUpdateVersions { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>App id to exact release version the person deferred.</summary>
    public Dictionary<string, string> DeferredUpdateVersions { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>When a deferred release should become visible again.</summary>
    public Dictionary<string, DateTimeOffset> DeferredUpdatesUntilUtc { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>
    /// Ids of apps kept on the version they have: no automatic update, no Update all, no update notification, until the
    /// person allows updates again. Updating one by hand still works, and it stays kept on the version it moved to.
    /// </summary>
    public List<string> KeptApps { get; set; } = new();
    public DateTimeOffset? LastCheckedUtc { get; set; }
}

/// <summary>Failed automatic updates of one third-party app in a row (ThirdPartyAutoUpdate).</summary>
public sealed class AutoUpdateFailure
{
    public int Count { get; set; }
    public DateTimeOffset LastAttemptUtc { get; set; }
    public string Version { get; set; } = "";
    public string Error { get; set; } = "";
}

/// <summary>An app the person added from winget's catalog.</summary>
public sealed class CustomApp
{
    public string WingetId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Publisher { get; set; } = "";
    public string Homepage { get; set; } = "";
    public string License { get; set; } = "";
}

/// <summary>An error whose message is already written for the person using the app.</summary>
public class UserFacingException : Exception
{
    public UserFacingException(string message) : base(message) { }
    public UserFacingException(string message, Exception inner) : base(message, inner) { }
}
