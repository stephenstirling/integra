using System.ComponentModel;
using Integra.Models;
using Integra.Services;
using Integra.Shell;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Integra.ViewModels;

/// <summary>One catalog app as the UI sees it: its release, what is installed, and what it is doing right now.</summary>
public sealed class AppItem : INotifyPropertyChanged
{
    private InstallRecord? _record;
    private ReleaseInfo? _latest;
    private CheckState _check = CheckState.Unchecked;
    private bool _busy;
    private string _busyText = "";
    private double _progress = -1;
    private string? _actionError;
    private bool _isSelected;

    // Semi-transparent tints read well on both the light and dark theme.
    private static readonly Color GrayTint = Color.FromArgb(0x40, 0x80, 0x80, 0x80), GreenTint = Color.FromArgb(0x40, 0x2E, 0xA0, 0x43),
        AmberTint = Color.FromArgb(0x55, 0xF5, 0xA6, 0x23), RedTint = Color.FromArgb(0x50, 0xE8, 0x11, 0x23), SelectedTint = Color.FromArgb(0x24, 0x80, 0x80, 0x80);
    private static readonly SolidColorBrush Gray = new(GrayTint), Green = new(GreenTint), Amber = new(AmberTint), Red = new(RedTint), SelectedRow = new(SelectedTint);
    private static readonly SolidColorBrush UnselectedRow = new(Colors.Transparent);

    public AppItem(CatalogEntry entry)
    {
        Entry = entry;
        _neutral = AppPicture.FromFile(AppPaths.ResolveAsset(entry.Icon));
        Picture = _neutral;
        _ = ShowThirdPartyPictureAsync();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public CatalogEntry Entry { get; }
    public string Id => Entry.Id;
    public string Name => Entry.Name;
    public string Description => Entry.Description;
    private readonly AppPicture _neutral;
    /// <summary>The app's picture; each page draws it at its own size (AppIcon).</summary>
    public AppPicture Picture { get; private set; }

    public string ProjectLinkText => Entry.IsVideoLan || Entry.IsWingetOnly || Entry.IsWebOnly ? "Website" : "View on GitHub";
    public Uri RepoUri => new(Entry.RepoUrl);

    // ----- third-party labelling -----

    public bool IsThirdParty => Entry.IsThirdParty;
    public string PublisherText => Entry.Publisher.Length > 0 ? Entry.Publisher : Entry.Owner;
    /// <summary>Shown under the name of a third-party app everywhere it appears.</summary>
    public string ThirdPartyLine => $"Third-party app by {PublisherText}";
    public string ThirdPartyNotice =>
        $"{Name} is made by {PublisherText}, not by Stephen Stirling. " + HowItIsInstalled +
        " Integra doesn't review, support or vouch for the app." +
        (Entry.License.Length > 0 ? $" License: {Entry.License}." : "") +
        (Entry.Warning.Length > 0 ? " " + Entry.Warning : "");

    private string HowItIsInstalled
    {
        get
        {
            const string winget = "with winget (Windows Package Manager), which checks the installer against its published manifest";
            if (Entry.IsWebOnly) return "Integra can't install it: the maker doesn't offer a package source. Get it opens their download page, and Integra shows and opens it once it's installed.";
            if (Entry.IsWingetOnly) return $"Integra installs it {winget}.";
            var from = Entry.IsVideoLan ? "VideoLAN's download server (get.videolan.org)" : $"the GitHub releases of {Entry.RepoSlug}";
            var download = $"downloading it from {from} and checking the file's checksum when {Entry.SourceName} publishes one";
            return Entry.HasWinget ? $"Integra installs it {winget}, or, if winget isn't available, by {download}." : $"Integra installs it by {download}.";
        }
    }

    /// <summary>Set by SuiteManager on the first app of each group in the list; empty on the others.</summary>
    private string _sectionTitle = "";
    public string SectionTitle
    {
        get => _sectionTitle;
        set
        {
            if (_sectionTitle == value) return;
            _sectionTitle = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SectionTitle)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasSectionTitle)));
        }
    }
    public bool HasSectionTitle => SectionTitle.Length > 0;
    public Uri? ReleaseUri => ReleaseLinks.Address(_latest);
    /// <summary>"View release on GitHub", "Release notes" or "Visit website", as fits where the link goes; empty when there's none.</summary>
    public string ReleaseLinkText => ReleaseLinks.Text(_latest);
    public bool HasReleaseLink => ReleaseLinkText.Length > 0;
    public bool ShowReleaseLinkForUpdate => UpdateAvailable && HasReleaseLink;
    public string ReleaseNotesText => string.IsNullOrWhiteSpace(_latest?.Body)
        ? "No release notes were published for this version."
        : _latest.Body.Trim();
    public bool HasReleaseNotes => !string.IsNullOrWhiteSpace(_latest?.Body);
    private string _suppressionLabel = "";
    private bool _isKept;
    public string SuppressionLabel
    {
        get => _suppressionLabel;
        set
        {
            if (_suppressionLabel == value) return;
            _suppressionLabel = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SuppressionLabel)));
        }
    }

    /// <summary>The person chose to keep this app on its current version (see AppSettings.KeptApps).</summary>
    public bool IsKept
    {
        get => _isKept;
        set
        {
            if (_isKept == value) return;
            _isKept = value;
            Changed();
        }
    }

    /// <summary>Only apps Integra updates can be kept; an app that updates itself would ignore it.</summary>
    public bool CanKeep => _record is not null && !Entry.SelfUpdates;
    public string KeepText => _isKept ? "Allow updates" : "Keep this version";
    public string KeepTip => _isKept
        ? $"Integra updates {Name} again, automatically if automatic updates are on."
        : $"Integra leaves {Name} on the version it has: no automatic updates and no update reminders. You can still update it here by hand.";
    public bool HasKeptNote => _isKept && _record is not null;
    public string KeptNote => _record is null ? "" : UpdateAvailable
        ? $"{Name} stays on v{_record.Version.TrimStart('v', 'V')}. v{_latest!.Version.TrimStart('v', 'V')} is available; Integra won't install it until you allow updates or click Update."
        : $"{Name} stays on v{_record.Version.TrimStart('v', 'V')}. Integra won't install newer versions until you allow updates.";
    /// <summary>The button beside a row in the Updates page's set-aside list.</summary>
    public string RestoreText => _isKept ? "Allow updates" : "Restore";

    /// <summary>In high contrast nothing is tinted: text stands on Windows' own colors, and the words say the status.</summary>
    public static void UseTints(bool on)
    {
        foreach (var (brush, tint) in new[] { (Gray, GrayTint), (Green, GreenTint), (Amber, AmberTint), (Red, RedTint), (SelectedRow, SelectedTint) })
            brush.Color = on ? tint : Colors.Transparent;
    }

    /// <summary>Tracks the active list selection so the row can use a subtle highlight and accent bar.</summary>
    public bool IsSelected => _isSelected;
    public Brush RowBackground => _isSelected ? SelectedRow : UnselectedRow;
    public Visibility SelectionAccentVisibility => _isSelected ? Visibility.Visible : Visibility.Collapsed;
    public void SetSelected(bool selected)
    {
        if (_isSelected == selected) return;
        _isSelected = selected;
        Changed();
    }

    // ----- state set by SuiteManager -----

    public InstallRecord? Record { get => _record; set { _record = value; Changed(); _ = ShowThirdPartyPictureAsync(); } }

    private bool _needsRepair;
    /// <summary>A tool's change was undone by the program it modifies (Discord updated and dropped Vencord). Set by the suite manager.</summary>
    public bool NeedsRepair
    {
        get => _needsRepair;
        set { if (_needsRepair == value) return; _needsRepair = value; Changed(); }
    }

    private (string? Logo, string? Exe, DateTime Changed)? _pictureFrom;

    /// <summary>
    /// A third-party app's own logo: a logo file (the person's own, or a bundled one), or the icon inside its installed
    /// program. Until one is found, and again once the app is uninstalled, the neutral icon shows.
    /// </summary>
    private async Task ShowThirdPartyPictureAsync()
    {
        if (!Entry.IsThirdParty) return;
        var logo = IconFinder.Find(Entry, AppPaths.Icons, AppPaths.ResolveAsset("Assets/Apps/brand"));
        var exe = _record?.Path is { Length: > 0 } path && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(path) ? path : null;
        var from = (logo, exe, exe is null ? default : File.GetLastWriteTimeUtc(exe));
        if (_pictureFrom == from) return; // the same files as last time
        _pictureFrom = from;
        var picture = logo is null && exe is null ? null : await Task.Run(() => AppPicture.ThirdPartyAsync(logo, exe));
        if (_pictureFrom != from) return; // a newer look has started
        Picture = picture ?? _neutral;
        Changed();
    }

    public ReleaseInfo? Latest { get => _latest; set { _latest = value; Changed(); } }

    private int? _unreleased;
    /// <summary>Commits merged on main since the newest release (Stephen Stirling's apps only); null when not known.</summary>
    public int? Unreleased { get => _unreleased; set { if (_unreleased == value) return; _unreleased = value; Changed(); } }

    private string _releaseNote = "";
    /// <summary>What happened after Release now ("Release started at 11:10…"), shown under the row.</summary>
    public string ReleaseNote { get => _releaseNote; set { _releaseNote = value; Changed(); } }
    public bool HasReleaseNote => _releaseNote.Length > 0;

    public string UnreleasedText => _unreleased switch
    {
        null => "",
        1 => $"1 change merged since {_latest?.Tag}, not released yet",
        var n => $"{n} changes merged since {_latest?.Tag}, not released yet",
    };

    private bool _releasing;
    public bool IsReleasing { get => _releasing; set { _releasing = value; Changed(); } }
    public bool CanReleaseNow => !_releasing && _unreleased > 0;
    public CheckState Check { get => _check; set { _check = value; Changed(); } }

    private string? _checkError;
    /// <summary>Why the last check of this app failed; null unless <see cref="Check"/> is Failed.</summary>
    public string? CheckError { get => _checkError; set { if (_checkError == value) return; _checkError = value; Changed(); } }
    public string? ActionError { get => _actionError; set { _actionError = value; Changed(); } }

    public bool IsBusy => _busy;
    public string BusyText => _busyText;

    public void BeginWork(string text)
    {
        _busy = true; _busyText = text; _progress = -1; _actionError = null;
        Changed();
    }

    public void SetStage(string text) { _busyText = text; _progress = -1; Changed(); }

    public void SetProgress(double fraction) { _progress = fraction; Changed(); }

    public void EndWork() { _busy = false; _busyText = ""; _progress = -1; Changed(); }

    // ----- a running app is never updated underneath itself (RunningApps) -----

    public const string CloseAndUpdate = "Close it and update";
    /// <summary>The last install or update left the app alone because it was running.</summary>
    public bool BlockedByRunning { get; set; }
    /// <summary>It was running and stayed open after Integra asked it to close.</summary>
    public bool StayedOpen { get; set; }

    private bool _runningNow;
    /// <summary>Open now, so updating means closing it first. Never set for a background app, which closes and returns by itself.</summary>
    public bool RunningNow { get => _runningNow; set { if (_runningNow == value) return; _runningNow = value; Changed(); } }
    public bool MustCloseFirst => _runningNow && !_busy && UpdateAvailable;
    public string RunningNote => MustCloseFirst ? $"{Name} is running. Integra can ask it to close, then update it." : "";

    // ----- derived values the XAML binds to -----

    /// <summary>Integra can install a newer version: its usual updates, or winget's for an app that updates itself but hasn't yet.</summary>
    public bool UpdateAvailable =>
        Entry.SelfUpdates ? SelfState == SelfUpdateState.UpdateAvailable
        : _record is not null && _latest is not null && (Entry.IsThirdParty ? Verdict == VersionVerdict.Newer   // like with like, or not at all
        : !(_record.IsDetected && !VersionUtil.TryParse(_record.Version, out _)) // an unreadable version on a found copy isn't a reason to claim an update
        && VersionUtil.IsNewer(_latest.Version, _record.Version));

    private string? _wingetInstalledVersion;
    private string? _wingetReadFor;
    /// <summary>
    /// The installed version as winget numbers it (`winget list`), when the newest version came from winget too. Setting it
    /// remembers which installed version Windows listed then, so the reading is dropped once that changes.
    /// </summary>
    public string? WingetInstalledVersion
    {
        get => _wingetInstalledVersion;
        set { _wingetInstalledVersion = value; _wingetReadFor = _record?.Version; Changed(); }
    }

    /// <summary>
    /// The installed version compared with the newest, and the one shown: winget's own when both come from winget and its
    /// reading is still current, otherwise the version Windows lists now.
    /// </summary>
    public string? ComparedInstalledVersion => _latest?.Provider == "winget"
        ? VersionMatch.Installed(_record?.Version, _wingetInstalledVersion, _wingetReadFor)
        : _record?.Version;

    /// <summary>How a third-party app's installed version stands against the newest (VersionMatch).</summary>
    public VersionVerdict Verdict => VersionMatch.Compare(ComparedInstalledVersion, _latest?.Version);

    /// <summary>An installed third-party app whose version Integra can't compare with the newest, so it offers no update.</summary>
    public bool CantCompareVersions => Entry.IsThirdParty && _record is not null && _record.Kind != InstallKind.Tool && _latest is not null
        && _stagedVersion is null && Verdict is VersionVerdict.NotComparable or VersionVerdict.Unknown;

    public string VersionMismatchNote => !CantCompareVersions ? "" :
        (Verdict == VersionVerdict.Unknown
            ? $"Windows doesn't say which version of {Name} is installed, so Integra can't tell whether it's up to date."
            : $"{Name} numbers its installed version (v{VersionUtil.Clean(ComparedInstalledVersion ?? "")}) differently from {(_latest!.Provider == "winget" ? "winget" : Entry.SourceName)}'s newest " +
              $"(v{VersionUtil.Clean(_latest!.Version)}), so Integra can't tell whether it's up to date.") +
        " It doesn't offer an update or update it automatically." + (Entry.SelfUpdates ? $" {Name} keeps itself up to date." : "");

    // ----- automatic updates of a third-party app (set by SuiteManager) -----

    private bool _autoUpdateOn;
    private bool _autoUpdateFollowsAll = true;
    private AutoUpdateDecision _autoDecision;
    private AutoUpdateFailure? _autoFailure;

    /// <summary>True when the app's "Update automatically" switch is on, whether by its own choice or the setting for all.</summary>
    public bool AutoUpdateOn => _autoUpdateOn;
    public AutoUpdateDecision AutoDecision => _autoDecision;
    public AutoUpdateFailure? AutoFailure => _autoFailure;

    public void SetAutoUpdate(bool on, bool followsAll, AutoUpdateDecision decision, AutoUpdateFailure? failure)
    {
        if (_autoUpdateOn == on && _autoUpdateFollowsAll == followsAll && _autoDecision == decision && ReferenceEquals(_autoFailure, failure)) return;
        _autoUpdateOn = on;
        _autoUpdateFollowsAll = followsAll;
        _autoDecision = decision;
        _autoFailure = failure;
        Changed();
    }

    /// <summary>The details page shows the app's own switch: installed third-party apps winget can update.</summary>
    public bool CanChooseAutoUpdate => Entry.IsThirdParty && Entry.HasWinget && _record is not null && _record.Kind != InstallKind.Tool;
    public string AutoUpdateSwitchNote =>
        (_autoUpdateOn
            ? $"Integra updates {Name} silently with winget when it isn't running, accepting its installer's terms for you."
            : $"Integra tells you about {Name}'s updates and installs them when you click Update.") +
        (_autoUpdateFollowsAll ? " Follows \"Update third-party apps automatically\" in Settings." : " Set for this app only.");
    public string AutoUpdateNote => _autoUpdateOn ? ThirdPartyAutoUpdate.Note(_autoDecision, Name, _autoFailure) : "";
    public bool HasAutoUpdateNote => AutoUpdateNote.Length > 0;
    /// <summary>Automatic updates of the app stopped after three failures, or can't run without an administrator prompt.</summary>
    public bool AutoUpdateNeedsYou => _autoUpdateOn && _autoDecision is AutoUpdateDecision.Stopped or AutoUpdateDecision.NeedsAdministrator;

    private string? _stagedVersion;
    /// <summary>For an app that updates itself: the version it has downloaded but isn't running yet (SelfUpdatingApps.FindStaged).</summary>
    public string? StagedVersion { get => _stagedVersion; set { if (_stagedVersion == value) return; _stagedVersion = value; Changed(); } }

    /// <summary>Where an app that updates itself stands; None for every other app and for tools such as Vencord.</summary>
    public SelfUpdateState SelfState => Entry.SelfUpdates && _record is not null && _record.Kind != InstallKind.Tool
        ? SelfUpdatingApps.Decide(ComparedInstalledVersion, _latest?.Version, _stagedVersion, Entry.HasWinget)
        : SelfUpdateState.None;
    public bool UpdateReady => SelfState == SelfUpdateState.UpdateReady;
    public bool UpdatesItselfSoon => SelfState == SelfUpdateState.WillUpdateItself;
    /// <summary>Listed on the Updates page: Integra can update it, the app has downloaded its own update, or it will update itself.</summary>
    public bool HasWaitingUpdate => UpdateAvailable || UpdateReady || UpdatesItselfSoon;
    /// <summary>Integra can close and reopen the app to finish its downloaded update (Discord, through Update.exe).</summary>
    public bool CanRestartToFinish => UpdateReady && Entry.PendingUpdate == SelfUpdatingApps.AppFolders && Entry.LaunchPath.Length > 0;

    public string SelfUpdateNote => SelfState switch
    {
        SelfUpdateState.UpdateReady => CanRestartToFinish
            ? $"Update ready: restart {Name} to finish. It has downloaded v{_stagedVersion}."
            : $"Update ready: restart {Name} to finish. It has downloaded v{_stagedVersion}; use {Name}'s own relaunch option, or close every {Name} window and open it again.",
        SelfUpdateState.UpdateAvailable => $"Update available: {Name} updates itself but hasn't downloaded v{VersionUtil.Clean(_latest!.Version)} yet. Update installs it now with winget.",
        SelfUpdateState.WillUpdateItself => $"{Name} will update itself to v{VersionUtil.Clean(_latest!.Version)}. Open it to let it update.",
        _ => "",
    };
    public bool HasSelfUpdateNote => SelfUpdateNote.Length > 0;

    /// <summary>True when installing this app shows no setup window: winget, packages, zips, tools, and setup programs with known silent switches.</summary>
    public bool InstallsSilently =>
        Entry.HasWinget || Entry.Tool is not null || Entry.IsWingetOnly || Entry.SilentArgs.Length > 0 ||
        (_latest?.Assets.Any(a => !(a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))) ?? false);

    public bool CanSetDefault => !_busy && _record is not null && Entry.DefaultFor.Length > 0;
    public string SetDefaultTip => $"Opens Windows Settings, where you choose {Name} as the default for {Entry.DefaultFor}.";

    public bool IsDetected => _record?.IsDetected == true;
    public string DetectedNote => IsDetected
        ? "Installed outside Integra, so its dates aren't known. Integra only changes this copy when you click Update."
        : "";

    public AppStatus Status =>
        _busy ? AppStatus.Working :
        _actionError is not null ? AppStatus.Error :
        _record is null ? AppStatus.NotInstalled :
        HasWaitingUpdate && !_isKept ? AppStatus.UpdateAvailable :
        _needsRepair ? AppStatus.NeedsRepair : AppStatus.Installed;

    public string StatusText => Status switch
    {
        AppStatus.NotInstalled => "Not installed",
        AppStatus.Installed => _isKept ? "Kept on this version" : "Installed",
        AppStatus.UpdateAvailable => UpdateReady ? "Update ready" : "Update available",
        AppStatus.NeedsRepair => "Needs repair",
        AppStatus.Working => "Working…",
        _ => "Error",
    };

    public Brush ChipBrush => Status switch
    {
        AppStatus.Installed => Green,
        AppStatus.UpdateAvailable or AppStatus.NeedsRepair => Amber,
        AppStatus.Error => Red,
        _ => Gray,
    };

    /// <summary>For a third-party app, the very number its update is judged by (ComparedInstalledVersion), so the two never disagree.</summary>
    private string ShownVersion => _record is null ? "" : Entry.IsThirdParty && _record.Kind != InstallKind.Tool
        ? VersionUtil.Clean(ComparedInstalledVersion ?? _record.Version)
        : _record.Version;

    public string InstalledVersionText => _record is null ? "—"
        : Entry.SelfUpdates && _record.Kind != InstallKind.Tool
            ? (ShownVersion.Length > 0 ? $"v{ShownVersion} (updates itself)" : "Updates itself")
            : "v" + ShownVersion;

    public string LatestVersionText => _latest is not null ? _latest.Tag :
        _check switch
        {
            // GitHub answers a private repository the same way as one with no releases, so without a token say both.
            CheckState.NoRelease when !IsThirdParty && !GitHubAccess.HasToken => "No release found. If the repository is private, save a GitHub token in Settings > GitHub access",
            CheckState.NoRelease => "No release published yet",
            CheckState.Failed when !IsThirdParty && !GitHubAccess.HasToken => "Couldn't check. If the repository is private, save a GitHub token in Settings > GitHub access",
            CheckState.Failed => _checkError is { Length: > 0 } why ? "Couldn't check: " + why : "Couldn't check",
            _ => "Not checked yet",
        };

    public string PathText => _record switch
    {
        null => "",
        var r => r.Path ?? "",
    };
    public bool HasPath => PathText.Length > 0;

    // ----- the details panel -----

    public bool IsInstalled => _record is not null;

    private DateTimeOffset? _firstInstalled;
    private bool _automaticUpdates;
    private string _recentActivity = "";

    /// <summary>What the panel needs from the activity list and the settings; set by SuiteManager.</summary>
    public void SetDetails(DateTimeOffset? firstInstalled, bool automaticUpdates, string recentActivity)
    {
        if (_firstInstalled == firstInstalled && _automaticUpdates == automaticUpdates && _recentActivity == recentActivity) return;
        (_firstInstalled, _automaticUpdates, _recentActivity) = (firstInstalled, automaticUpdates, recentActivity);
        Changed();
    }

    public string RecentActivity => _recentActivity;
    public bool HasRecentActivity => _recentActivity.Length > 0;

    private IReadOnlyList<Fact> _facts = Array.Empty<Fact>();

    /// <summary>Only what Integra knows. The same list as before while nothing in it changed, so the panel isn't rebuilt.</summary>
    public IReadOnlyList<Fact> Facts
    {
        get
        {
            var facts = new List<Fact>();
            if (_record is not null && ShownVersion.Length > 0) facts.Add(new("Installed version", ShownVersion.TrimStart('v', 'V')));
            facts.Add(new("Latest version", _latest is null ? LatestVersionText : _latest.Version.TrimStart('v', 'V')));
            if (PublisherText.Length > 0) facts.Add(new("Publisher", IsThirdParty ? PublisherText + " · third party" : PublisherName));
            if (_record is not null && _record.Kind != InstallKind.Tool)
                facts.Add(new("Updates handled by", AppFacts.UpdatesHandledBy(_isKept, Entry.SelfUpdates, IsThirdParty ? _autoUpdateOn : _automaticUpdates && !IsDetected)));
            if (_firstInstalled is { } first) facts.Add(new("Installed on", AppFacts.Day(first)));
            if (AppFacts.LastUpdated(_record, _firstInstalled) is { } last) facts.Add(new("Last updated", AppFacts.Day(last)));
            if (!facts.SequenceEqual(_facts)) _facts = facts;
            return _facts;
        }
    }

    /// <summary>Stephen Stirling's apps name the GitHub account as their owner; the panel shows the person.</summary>
    private string PublisherName => Entry.Publisher.Length > 0 ? Entry.Publisher
        : Entry.Owner.Equals("stephenstirling", StringComparison.OrdinalIgnoreCase) ? "Stephen Stirling" : Entry.Owner;

    public bool HasNews => _latest is not null && (HasReleaseNotes || HasReleaseLink);
    public string NewsTitle => _latest is null ? "" : $"New in {_latest.Version.TrimStart('v', 'V')}";

    /// <summary>Open is the main button of an installed app with nothing waiting; otherwise the install or update is.</summary>
    public bool OpenIsMain => _record is not null && _record.Kind != InstallKind.Tool && !HasWaitingUpdate;
    public bool OpenIsSecond => _record is not null && _record.Kind != InstallKind.Tool && HasWaitingUpdate;
    public Style PrimaryStyle => (Style)Application.Current.Resources[OpenIsMain ? "DefaultButtonStyle" : "AccentButtonStyle"];
    public string DetailPrimaryText => UpdateAvailable && !MustCloseFirst && !CanRestartToFinish ? $"Update to {_latest!.Version.TrimStart('v', 'V')}" : PrimaryText;

    // ----- why a button can't be used (ButtonReasons) -----

    public string PrimaryReason => ButtonReasons.Primary(CanPrimary, _busy, _record is not null, CantCompareVersions, Entry.SelfUpdates, SelfState == SelfUpdateState.Unknown);
    public string OpenReason => ButtonReasons.Open(CanOpen, _busy, _record is not null);
    public string UninstallReason => ButtonReasons.Remove(CanUninstall, _busy);
    public string RemoveReason => ButtonReasons.Remove(CanRemoveFromList, _busy);
    public string KeepReason => ButtonReasons.Keep(CanKeepFromUpdates, _busy);
    public string ListActionReason => ListActionEnabled ? "" : _record is null ? PrimaryReason : OpenReason;
    public string ReleaseReason => _releasing ? "The release is being started." : "";

    public string BusyLabel => !_busy ? "" : _progress >= 0 ? $"{_busyText.TrimEnd('…', '.', ' ')}… {Math.Round(_progress * 100)}%" : _busyText;
    public bool ProgressVisible => _busy;
    public bool ProgressIndeterminate => _progress < 0;
    public double ProgressPercent => Math.Max(0, _progress) * 100;

    public bool HasError => _actionError is not null;
    public string ErrorText => _actionError ?? "";

    public bool CanOpen => !_busy && _record is not null && InstallerService.CanOpen(Entry, _record);
    public bool CanUninstall => !_busy && _record is not null;
    public bool CanRemoveFromList => !_busy && Entry.AddedByUser;
    public string UninstallText => IsDetected ? "Manage in Windows" : "Uninstall";
    /// <summary>A missing portable executable can be repaired by safely downloading and reinstalling its latest release.</summary>
    public bool CanRepairInstallation => !_busy &&
        _record is { Kind: InstallKind.Portable } && (_record.Path is null || !File.Exists(_record.Path));

    /// <summary>Install, Update or (for a tool) Repair button in the detail panel.</summary>
    public string PrimaryText => CanRestartToFinish ? $"Restart {Name}" : UpdateReady || UpdatesItselfSoon ? $"Open {Name}"
        : UpdateAvailable ? (MustCloseFirst ? CloseAndUpdate : "Update") : _record is null ? (Entry.IsWebOnly ? "Get from website" : "Install")
        : _record.Kind == InstallKind.Tool ? "Repair" : CantCompareVersions && !Entry.SelfUpdates ? "Can't compare versions"
        : SelfState == SelfUpdateState.Unknown ? "Updates itself" : "Up to date";
    public bool CanPrimary => !_busy && (UpdateAvailable || CanRestartToFinish || (UpdateReady || UpdatesItselfSoon) && CanOpen ||
        _record is { Kind: InstallKind.Tool } || (_record is null && (Entry.IsWebOnly || _check != CheckState.NoRelease)));
    /// <summary>The first button on an Updates page row.</summary>
    public string UpdateButtonText => CanRestartToFinish ? "Restart" : UpdateReady || UpdatesItselfSoon ? "Open" : MustCloseFirst ? CloseAndUpdate : "Update";
    public bool CanKeepFromUpdates => CanPrimary && CanKeep;

    public string RepairNote => $"{Entry.Tool?.RequiresProgram} updated itself and removed {Name}. Repair puts it back; " +
        $"{Entry.Tool?.RequiresProgram} closes and reopens while it does.";

    /// <summary>The single button on a list row: Install, Update, or Open.</summary>
    public string ListActionText => _record is null ? (Entry.IsWebOnly ? "Get" : "Install") : CanRestartToFinish ? "Restart" : UpdateAvailable ? "Update" : _record.Kind == InstallKind.Tool ? "Repair" : "Open";
    public bool ListActionEnabled => !_busy && (_record is null ? (Entry.IsWebOnly || _check != CheckState.NoRelease) : UpdateAvailable || CanRestartToFinish || CanOpen || _record.Kind == InstallKind.Tool);
    public string ListActionAutomationName => $"{ListActionText} {Name}";

    public string UpdateSummary => _record is null ? ""
        : UpdateReady ? $"v{_stagedVersion} downloaded, waiting for {Name} to restart"   // Windows may already list it as installed
        : _latest is null ? "" : $"{InstalledVersionText}  →  {_latest.Tag}";

    // ----- plumbing -----

    private void Changed() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));

}
