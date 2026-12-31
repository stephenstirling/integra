using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text.Json;
using Integra.Models;
using Integra.Services;
using Microsoft.UI.Dispatching;

namespace Integra.ViewModels;

/// <summary>
/// The one object the pages share. Loads the catalog, remembers what is installed, checks GitHub for newer
/// releases, and runs installs, updates and removals one at a time.
/// Must be created and used on the UI thread.
/// </summary>
public sealed class SuiteManager : INotifyPropertyChanged
{
    private readonly SettingsService _settings = new();
    private readonly InstallStore _store = new();
    private readonly InstallerService _installer = new();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly List<AppItem> _allItems = new();
    private DispatcherQueue? _ui;
    private DispatcherQueueTimer? _timer;
    private UninstallWatcher? _uninstallWatcher;

    /// <summary>What Integra did to each app, and what the apps did themselves; shown on the Updates page.</summary>
    public ActivityLog Activity { get; } = new();

    private void Record(AppItem item, ActivityKind kind, string? from, string? to, bool automatic = false, string? error = null) =>
        Activity.Add(new ActivityEntry
        {
            AppId = item.Id, AppName = item.Name, Kind = kind, From = from, To = to, Automatic = automatic, Error = error,
        });

    /// <summary>Raised when the set of updates or repairs waiting on the person may have changed. UI thread.</summary>
    public event EventHandler? AttentionChanged;
    /// <summary>Raised after automatic updates ran, with what was updated and what failed. UI thread.</summary>
    public event EventHandler<AutoUpdateReport>? AutoUpdatesFinished;

    /// <summary>
    /// Updates Integra won't install by itself, so the person has to: all of them while automatic updates are off; otherwise
    /// apps with their own setup wizard, apps Integra only detected, and apps whose automatic update failed. A third-party
    /// app follows its own "Update automatically" switch: it needs the person while that is off, after three failed tries,
    /// or when its update needs an administrator prompt.
    /// </summary>
    public IReadOnlyList<AppItem> UpdatesNeedingYou =>
        UpdatableByIntegra.Where(item => item.IsThirdParty ? !item.AutoUpdateOn || item.AutoUpdateNeedsYou
            : !_settings.Current.AutoUpdate || !CanUpdateUnattended(item) || item.IsDetected || _autoFailed.Contains(AutoKey(item))).ToList();

    /// <summary>
    /// The updates Integra installs itself, with Update all and automatic updates. Apps that update themselves are listed on
    /// the Updates page too, but only updated, restarted or opened when the person clicks their own row.
    /// </summary>
    public List<AppItem> UpdatableByIntegra => Updatable.Where(a => a.UpdateAvailable && !a.Entry.SelfUpdates).ToList();

    /// <summary>Tools whose change the program they modify has undone (Vencord after a Discord update).</summary>
    public IReadOnlyList<AppItem> NeedingRepair => Apps.Where(a => a.NeedsRepair).ToList();

    /// <summary>True once the first detection and update check after start have run, so what needs attention is known.</summary>
    public bool StartupDone { get; private set; }

    // ---------- merged but not released (Stephen Stirling's apps) ----------

    /// <summary>Apps whose main branch has merged work that no release carries yet, for the Updates page.</summary>
    public ObservableCollection<AppItem> UnreleasedApps { get; } = new();
    public bool HasUnreleased => UnreleasedApps.Count > 0;

    /// <summary>Apps released from Stephen Stirling's own GitHub repositories, which carry the release-now workflow.</summary>
    private static bool OwnsRepository(CatalogEntry entry) =>
        !entry.IsThirdParty && entry.Owner.Equals("stephenstirling", StringComparison.OrdinalIgnoreCase) && entry.Repo.Length > 0;

    private void RebuildUnreleased()
    {
        var now = Apps.Where(a => a.Unreleased > 0 || a.HasReleaseNote).ToList();
        if (now.SequenceEqual(UnreleasedApps)) return;
        UnreleasedApps.Clear();
        foreach (var a in now) UnreleasedApps.Add(a);
        Notify();
    }

    /// <summary>
    /// Starts the app's release workflow now. When the saved token may not run workflows, opens the workflow's page instead
    /// so the person can click Run workflow there. Integra looks for the new release again after the usual build time.
    /// </summary>
    public async Task ReleaseNowAsync(AppItem item)
    {
        if (!item.CanReleaseNow) return;
        item.IsReleasing = true;
        try
        {
            if (!await GitHubReleaseClient.CanReleaseAsync(item.Entry))
            {
                item.Unreleased = null;   // the token changed or lost its rights: hide the row, start nothing
                return;
            }
            var result = await GitHubReleaseClient.StartReleaseAsync(item.Entry);
            if (result == GitHubReleaseClient.ReleaseStart.Started)
            {
                item.ReleaseNote = $"Release started at {DateTime.Now:t}. Integra offers it once it's built, usually within 15 minutes.";
                Record(item, ActivityKind.ReleaseStarted, item.Latest?.Version, null);
                ScheduleRecheck(item, TimeSpan.FromMinutes(12));
                ScheduleRecheck(item, TimeSpan.FromMinutes(25));
                return;
            }
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(GitHubReleaseClient.ReleaseWorkflowPage(item.Entry)) { UseShellExecute = true });
            item.ReleaseNote = result switch
            {
                GitHubReleaseClient.ReleaseStart.NeedsToken =>
                    "Opened the release page: click Run workflow there. To start it from Integra, save a GitHub token with \"Actions: Read and write\" in Settings.",
                GitHubReleaseClient.ReleaseStart.NoPermission =>
                    "Opened the release page: click Run workflow there. The saved token can't start it; give it \"Actions: Read and write\" on this repository (or the app doesn't have the release workflow yet).",
                GitHubReleaseClient.ReleaseStart.NoWorkflow =>
                    "Opened the release page: this app's release workflow can't be started from Integra. If GitHub shows it as disabled, enable it there first.",
                _ => "Couldn't reach GitHub, so the release page was opened instead: click Run workflow there.",
            };
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            item.ReleaseNote = "Couldn't start the release or open its page: " + ex.Message;
        }
        finally
        {
            item.IsReleasing = false;
            RebuildUnreleased();
        }
    }

    private void ScheduleRecheck(AppItem item, TimeSpan after)
    {
        if (_ui is null) return;
        var timer = _ui.CreateTimer();
        timer.Interval = after;
        timer.IsRepeating = false;
        timer.Tick += async (_, _) =>
        {
            timer.Stop();
            var before = item.Latest?.Version;
            await CheckItemsAsync(new List<AppItem> { item }, updateLastChecked: false);
            if (item.Latest?.Version != before) item.ReleaseNote = "";
            RebuildUnreleased();
            if (_settings.Current.AutoUpdate && item.UpdateAvailable) await UpdateAllAsync(automatic: true);
        };
        timer.Start();
    }

    // ---------- apps added from winget ----------

    /// <summary>Adds a winget package as a third-party app, with its full name and publisher from winget. Returns the new row.</summary>
    public async Task<AppItem> AddWingetAppAsync(Winget.SearchHit hit)
    {
        if (!Winget.IsValidId(hit.Id)) throw new UserFacingException("That isn't a winget package id Integra can use.");
        if (_allItems.FirstOrDefault(a => a.Entry.WingetId.Equals(hit.Id, StringComparison.OrdinalIgnoreCase)) is { } existing)
            return existing;

        var info = await Winget.ShowAsync(hit.Id, CancellationToken.None);
        var app = new CustomApp
        {
            WingetId = hit.Id,
            Name = info?.Name is { Length: > 0 } full ? full : hit.Name.TrimEnd('…'),
            Publisher = info?.Publisher ?? "",
            Homepage = info?.Homepage ?? "",
            License = info?.License ?? "",
        };
        _settings.Update(s => s.CustomApps.Add(app));
        if (!_settings.Current.ShowThirdParty) _settings.Update(s => s.ShowThirdParty = true); // otherwise it would vanish at once

        var order = _allItems.Count == 0 ? 1000 : Math.Max(1000, _allItems.Max(a => a.Entry.Order) + 1);
        var item = new AppItem(CustomApps.ToEntry(app, order)) { Record = _store.Get(CustomApps.IdFor(app.WingetId)) };
        _allItems.Add(item);
        RefillApps();
        await DetectInstalledAsync();
        await CheckItemsAsync(new List<AppItem> { item }, updateLastChecked: false);
        return item;
    }

    /// <summary>Takes an app the person added off Integra's list. It stays installed; Windows Settings can remove it.</summary>
    public void RemoveAddedApp(AppItem item)
    {
        if (!item.Entry.AddedByUser || item.IsBusy) return;
        _settings.Update(s => s.CustomApps.RemoveAll(a => a.WingetId.Equals(item.Entry.WingetId, StringComparison.OrdinalIgnoreCase)));
        if (item.Record is { IsDetected: false }) _store.Remove(item.Id);
        _allItems.Remove(item);
        RefillApps();
    }

    public AppItem? Find(string id) => _allItems.FirstOrDefault(a => a.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
    private bool _detecting;
    private bool _checking;
    private string? _checkMessage;
    private bool _updatingAll;
    /// <summary>"id@version" of releases an unattended install already failed on; retried only by the person.</summary>
    private readonly HashSet<string> _autoFailed = new(StringComparer.OrdinalIgnoreCase);
    private int _batchCurrent;
    private int _batchTotal;
    private int _batchCompleted;
    private int _batchSucceeded;
    private int _batchFailed;
    private string? _updateBatchMessage;
    private string _currentBatchName = "";

    public event PropertyChangedEventHandler? PropertyChanged;

    public SettingsService Settings => _settings;
    public ObservableCollection<AppItem> Apps { get; } = new();
    /// <summary>Apps with a newer release than the installed version (the Updates page list).</summary>
    public ObservableCollection<AppItem> Updatable { get; } = new();
    /// <summary>Updates temporarily deferred or skipped for their current release.</summary>
    public ObservableCollection<AppItem> SuppressedUpdates { get; } = new();
    public ObservableCollection<VersionHistoryItem> HistoryItems { get; } = new();

    /// <summary>The newest activity entries, for the Updates page.</summary>
    public ObservableCollection<ActivityItem> ActivityItems { get; } = new();
    public bool HasActivity => ActivityItems.Count > 0;

    /// <summary>Recent activity shows this many entries at first; each Show more adds as many again.</summary>
    public const int ActivityPage = 20;
    private int _activityShown = ActivityPage;
    public bool CanShowMoreActivity => Activity.Count > ActivityItems.Count;

    public void ShowMoreActivity()
    {
        _activityShown += ActivityPage;
        RebuildActivity();
    }

    /// <summary>The dates, the last few entries and who updates each app, for its details panel.</summary>
    private void RefreshDetails()
    {
        var all = Activity.Recent(ActivityLog.MaxEntries);
        foreach (var item in _allItems)
        {
            var own = all.Where(e => e.AppId.Equals(item.Id, StringComparison.OrdinalIgnoreCase)).Take(3).Select(e => new ActivityItem(e));
            item.SetDetails(AppFacts.FirstInstalled(item.Record, all), _settings.Current.AutoUpdate && CanUpdateUnattended(item),
                string.Join("\n", own.Select(a => $"{a.WhenText} · {a.PanelText}")));
        }
    }

    private void RebuildActivity()
    {
        RefreshDetails();
        var recent = Activity.Recent(_activityShown);
        if (recent.SequenceEqual(ActivityItems.Select(a => a.Entry))) { Notify(); return; }
        ActivityItems.Clear();
        foreach (var entry in recent) ActivityItems.Add(new ActivityItem(entry));
        Notify();
    }

    public void ClearActivity()
    {
        _activityShown = ActivityPage;
        Activity.Clear();
    }

    private IntegraUpdate? _selfUpdate;
    private bool _installingSelf;

    /// <summary>A newer Integra, found by the main window's self-update check; shown as a row on the Updates page.</summary>
    public IntegraUpdate? SelfUpdate { get => _selfUpdate; set { _selfUpdate = value; Notify(); } }
    public bool HasSelfUpdate => _selfUpdate is not null;
    public bool CanInstallSelfUpdate => _selfUpdate is not null && !_installingSelf;
    public string SelfUpdateTitle => _selfUpdate is null ? "" : $"{AppInfo.Name} {_selfUpdate.Release.Version}";
    public string SelfUpdateSummary => _selfUpdate is null ? "" : _selfUpdateWaiting
        ? $"You have {AppInfo.Version}. {SelfUpdateTiming.WaitingMessage}"
        : $"You have {AppInfo.Version}. Integra closes, installs the update and opens again.";
    public string SelfUpdateButtonText => _selfUpdateWaiting ? "Install now" : "Update";

    private bool _selfUpdateWaiting;

    /// <summary>An automatic update is waiting for the window to close (set by the main window).</summary>
    public bool SelfUpdateWaiting { get => _selfUpdateWaiting; set { if (_selfUpdateWaiting == value) return; _selfUpdateWaiting = value; Notify(); } }
    public string SelfReleaseNotes => _selfUpdate?.Release.Body ?? "";
    public Uri? SelfReleaseUri => Uri.TryCreate(_selfUpdate?.Release.HtmlUrl, UriKind.Absolute, out var u) ? u : null;

    /// <summary>Set by the main window: its self-update check, and its install (download, same-signer check, installer).</summary>
    public Func<Task>? CheckSelf { get; set; }
    /// <summary>Looks for a newer Integra without ever starting its update (LookForUpdatesAsync).</summary>
    public Func<Task>? LookSelf { get; set; }
    public Func<Task>? InstallSelf { get; set; }

    /// <summary>Check now: the apps and Integra itself.</summary>
    public Task CheckEverythingNowAsync() => Task.WhenAll(CheckNowAsync(), CheckSelf?.Invoke() ?? Task.CompletedTask);

    public async Task InstallSelfUpdateAsync()
    {
        if (InstallSelf is null || !CanInstallSelfUpdate) return;
        _installingSelf = true;
        Notify();
        try { await InstallSelf(); }
        finally { _installingSelf = false; Notify(); }
    }
    public bool HasSuppressedUpdates => SuppressedUpdates.Count > 0;
    public bool HasHistory => HistoryItems.Count > 0;

    // ----- values the Updates page binds to -----

    public bool IsChecking { get => _checking; private set { _checking = value; Notify(); } }
    public bool CanCheck => !_checking;
    public string CheckReason => _checking ? ButtonReasons.AlreadyChecking : "";
    public string UpdateAllReason => ButtonReasons.UpdateAll(CanUpdateAll, _updatingAll || Updatable.Any(a => a.IsBusy));
    public string AllUsersReason => ButtonReasons.UpdateAll(CanUpdateAllUsers, _updatingAllUsers || _updatingAll || AllUsersUpdates.Any(a => a.IsBusy));
    public string SelfUpdateReason => CanInstallSelfUpdate ? "" : ButtonReasons.WaitForUpdates;

    /// <summary>True while any install, update or rollback is running; Integra must not restart itself then.</summary>
    public bool IsBusy => _updatingAll || _gate.CurrentCount == 0 || Apps.Any(a => a.IsBusy);
    public bool HasUpdates => Updatable.Count > 0;
    public bool NoUpdates => Updatable.Count == 0 && SuppressedUpdates.Count == 0 && _selfUpdate is null && _settings.Current.LastCheckedUtc is not null && !Apps.Any(a => a.Check == CheckState.Failed);
    public bool CanUpdateAll => !_updatingAll && UpdatableByIntegra.Count > 0 && !Updatable.Any(a => a.IsBusy);
    public string UpdateAllText => _updatingAll ? "Updating…" : UpdatableByIntegra.Count is > 1 and var n ? $"Update all ({n})" : "Update all";
    public string? CheckMessage => _checkMessage;
    public string CheckProblemTitle => _checkTitle ?? "";
    public bool HasCheckMessage => _checkMessage is not null;
    public bool CanRetryFailedChecks => !_checking && Apps.Any(a => a.Check == CheckState.Failed);
    public string FailedCheckNames => string.Join(", ", Apps.Where(a => a.Check == CheckState.Failed).Select(a => a.Name));
    public bool IsUpdatingAll => _updatingAll;
    public string UpdateBatchText => _updatingAll ? $"Updating {_batchCurrent} of {_batchTotal}: {_currentBatchName}" : _updateBatchMessage ?? "";
    public double UpdateBatchPercent => _batchTotal == 0 ? 0 : (double)_batchCompleted / _batchTotal * 100;
    public bool HasUpdateBatchMessage => _updatingAll || _updateBatchMessage is not null;

    public string LastCheckedText
    {
        get
        {
            if (_checking) return "Checking GitHub…";
            if ((_lastLook > _settings.Current.LastCheckedUtc || _settings.Current.LastCheckedUtc is null ? _lastLook : _settings.Current.LastCheckedUtc) is not { } t) return "Not checked yet";
            var local = t.ToLocalTime();
            return "Last checked " + (local.Date == DateTime.Today ? "today at " + local.ToString("t") : local.ToString("g"));
        }
    }

    // ---------- start-up ----------

    /// <summary>
    /// Keeps Start menu shortcuts in step with what is installed (StartMenuShortcuts), off the UI thread. A developer
    /// build (run from bin\) adds no Integra shortcut of its own.
    /// </summary>
    private void SyncStartMenu()
    {
        var apps = _allItems.Select(item => (item.Name, _store.Get(item.Id))).ToList();
        var exe = Environment.ProcessPath;
        _ = Task.Run(() =>
        {
            StartMenuShortcuts.Sync(apps);
            if (exe is not null && !exe.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
                StartMenuShortcuts.EnsureIntegra(exe);
        });
    }

    /// <param name="beforeChecks">Awaited after the app list is shown and before the first update check (the wait at sign-in).</param>
    public async Task InitializeAsync(DispatcherQueue ui, Func<Task> beforeChecks)
    {
        _ui = ui;
        Activity.Changed += (_, _) => { if (ui.HasThreadAccess) RebuildActivity(); else ui.TryEnqueue(RebuildActivity); };
        RebuildActivity();

        foreach (var entry in CustomApps.Merge(LoadCatalog(), _settings.Current.CustomApps).OrderBy(e => e.IsThirdParty).ThenBy(e => e.Order))
            _allItems.Add(new AppItem(entry) { Record = _store.Get(entry.Id) });
        RefillApps();
        _settings.Changed += (_, _) => { if (ThirdPartyVisibilityChanged()) { RefillApps(); _ = CheckNowAsync(); } else { RefreshAutoStates(); RefreshDetails(); } };

        await ValidateRecordsAsync();
        await DetectInstalledAsync();

        _store.Changed += (_, _) => SyncStartMenu();
        SyncStartMenu();

        // An app that updated itself rewrites its entry in Windows' installed-programs list; look again when that happens.
        _uninstallWatcher = new UninstallWatcher();
        _uninstallWatcher.Changed += (_, _) => _ui?.TryEnqueue(async () => await DetectInstalledAsync());

        await beforeChecks();
        // Latest versions live only in memory, so every launch checks; the interval governs re-checks while open.
        await CheckNowAsync();
        StartupDone = true;
        AttentionChanged?.Invoke(this, EventArgs.Empty);

        // Re-check while the window stays open (cheap: just compares timestamps).
        _timer = ui.CreateTimer();
        _timer.Interval = TimeSpan.FromMinutes(15);
        _timer.Tick += async (_, _) =>
        {
            if (_checking) return;
            RefreshToolStates();
            if (IsCheckDue()) await CheckNowAsync();
            else if (_retryChecksAt is { } retry && DateTimeOffset.UtcNow >= retry && CanRetryFailedChecks) await RetryFailedChecksAsync();
            else if (_settings.Current.AutoUpdate && UpdatableByIntegra.Any(a => !a.IsThirdParty && !_seenOnlyByLook.Contains(AutoKey(a)))) await UpdateAllAsync(automatic: true); // picks up apps that have since closed
        };
        _timer.Start();
    }

    private bool _shownThirdParty = true;

    private bool ThirdPartyVisibilityChanged() => _shownThirdParty != _settings.Current.ShowThirdParty;

    /// <summary>Rebuilds the visible list: the suite's own apps first, then third-party apps (unless hidden), each group titled.</summary>
    private void RefillApps()
    {
        _shownThirdParty = _settings.Current.ShowThirdParty;
        var visible = _allItems.Where(a => !a.IsThirdParty || _shownThirdParty).ToList();
        var seenSuite = false;
        var seenThird = false;
        foreach (var a in visible)
        {
            a.SectionTitle = "";
            if (!a.IsThirdParty && !seenSuite) { a.SectionTitle = _shownThirdParty && visible.Any(v => v.IsThirdParty) ? "Stephen Stirling's apps" : ""; seenSuite = true; }
            if (a.IsThirdParty && !seenThird) { a.SectionTitle = "Third-party apps (not made by Integra's author)"; seenThird = true; }
        }
        Apps.Clear();
        foreach (var a in visible) Apps.Add(a);
        RebuildUpdatable();
    }

    private bool IsCheckDue()
    {
        var last = _settings.Current.LastCheckedUtc;
        return last is null || DateTimeOffset.UtcNow - last >= TimeSpan.FromHours(_settings.Current.CheckIntervalHours);
    }

    private static List<CatalogEntry> LoadCatalog()
    {
        var path = Path.Combine(AppPaths.AssetsDir, "catalog.json");
        var list = JsonFile.Load(path, () => new List<CatalogEntry>());
        return list.Count > 0 ? list : BuiltInCatalog();
    }

    /// <summary>Used only if Assets/catalog.json is missing or unreadable.</summary>
    private static List<CatalogEntry> BuiltInCatalog() => new()
    {
        Make("capta", "Capta", "HDR screen capture", 2),
        Make("porta", "Porta", "System search and launcher", 3),
        Make("scripta", "Scripta", "Documents and PDF", 4),
        Make("arca", "Arca", "Archive manager: ZIP, 7z, RAR and more", 5),
    };

    private static CatalogEntry Make(string id, string name, string description, int order) => new()
    {
        Id = id, Name = name, Description = description, Owner = "stephenstirling", Repo = id, Order = order,
        Icon = $"ms-appx:///Assets/Apps/{id}.png",
    };

    /// <summary>Drops records whose app was removed outside Integra, and refreshes the version Windows reports for MSIX apps.</summary>
    private async Task ValidateRecordsAsync()
    {
        try
        {
            var msix = Apps.Where(a => a.Record is { Kind: InstallKind.Msix, PackageName: not null }).ToList();
            var packages = await InstallerService.QueryPackagesAsync(msix.Select(a => a.Record!.PackageName!), CancellationToken.None);

            foreach (var item in Apps.ToList())
            {
                var r = item.Record;
                if (r is null) continue;

                if (r.Kind == InstallKind.Msix && r.PackageName is not null)
                {
                    if (packages.TryGetValue(r.PackageName, out var info))
                    {
                        r.Version = info.Version;
                        r.PackageFullName = info.FullName;
                        r.Path = info.Location;
                        _store.Set(r);
                        item.Record = r;
                    }
                    else { _store.Remove(item.Id); item.Record = null; }
                }
                else if (r.Kind == InstallKind.Portable && (r.Path is null || !File.Exists(r.Path)))
                {
                    _store.Remove(item.Id);
                    item.Record = null;
                }
            }
        }
        catch
        {
            // If PowerShell can't be asked, keep what was remembered rather than forgetting installs.
        }
        RebuildUpdatable();
    }

    /// <summary>
    /// Brings Integra's picture in line with what Windows has: apps installed outside Integra are marked installed (in memory
    /// only), and apps that update themselves (Steam, Discord, Chrome) get the version and program file Windows now lists for
    /// them, so Integra neither shows a stale version nor offers an update the app already took. Also notices a tool whose
    /// change was undone (Vencord after a Discord update).
    /// </summary>
    private async Task DetectInstalledAsync()
    {
        if (_detecting) return;
        _detecting = true;
        try
        {
            // An app being installed, updated or removed right now gets its record from that work instead.
            var idle = _allItems.Where(a => !a.IsBusy).ToList();
            var missing = idle.Where(a => a.Record is null).ToList();
            var detected = idle.Where(a => a.Record is { IsDetected: true }).ToList();
            var owned = idle.Where(a => a.Record is { Kind: InstallKind.Installer, IsDetected: false }).ToList();
            var ask = missing.Concat(detected).Concat(owned).ToList();
            if (ask.Count > 0)
            {
                var found = await InstalledAppDetector.DetectAsync(ask.Select(a => a.Entry), CancellationToken.None);
                foreach (var item in missing.Concat(detected))
                {
                    found.TryGetValue(item.Id, out var record);
                    if (record?.Version != item.Record?.Version || record?.Path != item.Record?.Path)
                    {
                        if (item.Record is { Version.Length: > 0 } was && record is { Version.Length: > 0 } now && was.Version != now.Version)
                            Record(item, ActivityKind.UpdatedItself, was.Version, now.Version);
                        item.Record = record;
                    }
                }
                foreach (var item in owned)
                {
                    var before = item.Record?.Version;
                    if (found.TryGetValue(item.Id, out var seen) && item.Record is { } own && RecordRefresh.Apply(own, seen, item.Entry.SelfUpdates))
                    {
                        _store.Set(own);
                        item.Record = own;
                        // Right after Integra installs, Windows may just spell the same version differently; that isn't news.
                        if (before is { Length: > 0 } && own.Version != before && DateTimeOffset.UtcNow - own.InstalledAt > TimeSpan.FromMinutes(10))
                            Record(item, ActivityKind.UpdatedItself, before, own.Version);
                    }
                }
            }
        }
        catch
        {
            // Detection is a convenience; if Windows can't be asked, the apps simply show as not installed.
        }
        finally { _detecting = false; }
        RefreshToolStates();
        RebuildUpdatable();
    }

    /// <summary>Marks each installed tool whose change has been undone (Discord updated and dropped Vencord).</summary>
    private void RefreshToolStates()
    {
        foreach (var item in _allItems)
        {
            var needs = item.Record is { Kind: InstallKind.Tool } && item.Entry.Tool?.IsApplied() == false;
            // Logged once each time it happens, not again at every start while it lasts.
            if (needs && !item.NeedsRepair &&
                Activity.Recent(ActivityLog.MaxEntries).FirstOrDefault(e => e.AppId == item.Id) is not { Kind: ActivityKind.NeedsRepair })
                Record(item, ActivityKind.NeedsRepair, null, null, automatic: true);
            item.NeedsRepair = needs;
        }
        // An app that updates itself may have downloaded its update since: Discord's newer app folder, Chrome's new_chrome.exe.
        var stagedChanged = false;
        foreach (var item in _allItems.Where(a => a.Entry.PendingUpdate.Length > 0))
        {
            var staged = item.Record is null ? null : SelfUpdatingApps.FindStaged(item.Entry);
            if (staged == item.StagedVersion) continue;
            item.StagedVersion = staged;
            stagedChanged = true;
        }
        if (stagedChanged) RebuildUpdatable();
        Notify();
        AttentionChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Finishes an update the app downloaded itself (Discord's "Update Ready!"): asks it to close, waits, and opens it again.
    /// The page asks the person first. Nothing is force-closed: an app that stays in the notification area gets two minutes
    /// to be quit from there, and is otherwise left running as it was.
    /// </summary>
    public async Task RestartToFinishUpdateAsync(AppItem item)
    {
        if (!item.CanRestartToFinish || item.IsBusy || item.Record is not { } record) return;
        var folder = SelfUpdatingApps.InstallFolder(item.Entry);
        var exe = SelfUpdatingApps.ExeName(item.Entry);
        item.BeginWork($"Closing {item.Name}…");
        try
        {
            if (!await SelfUpdatingApps.CloseAsync(exe, folder, TimeSpan.FromSeconds(15)))
            {
                item.SetStage($"{item.Name} is still open in the notification area. Right-click its icon there and choose Quit; Integra then opens it again.");
                if (!await SelfUpdatingApps.WaitForExitAsync(exe, folder, TimeSpan.FromMinutes(2)))
                {
                    item.ActionError = $"{item.Name} is still running, so Integra left it open. To finish its update, quit {item.Name} from its icon in the notification area, then open it again.";
                    return;
                }
            }
            item.SetStage($"Starting {item.Name}…");
            InstallerService.Open(item.Entry, record);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            item.ActionError = $"Couldn't open {item.Name} again: {ex.Message}";
        }
        finally
        {
            item.EndWork();
        }
        // Once the new copy is running, its folder is the newest, and the row goes back to its usual state.
        await Task.Delay(TimeSpan.FromSeconds(8));
        await DetectInstalledAsync();
    }

    // ---------- checking for updates ----------

    private string? _checkTitle;
    private readonly Dictionary<string, Exception> _checkErrors = new(StringComparer.OrdinalIgnoreCase);
    private Exception? _selfCheckError;
    private bool _selfChecked;
    private DateTimeOffset? _retryChecksAt;

    /// <summary>Why Integra's check for its own newer version failed, set by the window; null when it worked.</summary>
    public Exception? SelfCheckError
    {
        get => _selfCheckError;
        set { _selfCheckError = value; _selfChecked = true; ExplainCheckProblems(); }
    }

    /// <summary>When failed checks are tried again (the rate-limit reset, or 15 minutes after a network failure); null when nothing failed.</summary>
    public DateTimeOffset? RetryChecksAt => _retryChecksAt;

    /// <summary>One explanation of every failed check, for the banner, the Updates page and the tray tip.</summary>
    private void ExplainCheckProblems()
    {
        var failures = Apps.Where(a => a.Check == CheckState.Failed && _checkErrors.ContainsKey(a.Id))
            .Select(a => (a.Name, _checkErrors[a.Id])).ToList();
        if (_selfCheckError is not null) failures.Add(("Integra itself", _selfCheckError));
        var summary = CheckProblems.Summarize(failures, Apps.Count(a => a.Check != CheckState.Unchecked) + (_selfChecked ? 1 : 0), GitHubAccess.HasToken, DateTimeOffset.UtcNow);
        _checkTitle = summary?.Title;
        _checkMessage = summary?.Message;
        _retryChecksAt = failures.Count == 0 ? null : CheckProblems.RetryAt(failures.Select(f => f.Item2), DateTimeOffset.UtcNow);
        foreach (var item in Apps)
            item.CheckError = _checkErrors.TryGetValue(item.Id, out var e) && item.Check == CheckState.Failed ? e.Message : null;
        Notify();
        AttentionChanged?.Invoke(this, EventArgs.Empty);
    }

    public Task CheckNowAsync() => CheckItemsAsync(Apps.ToList(), updateLastChecked: true);

    private DateTimeOffset? _lastLook;
    /// <summary>Updates that only a look has seen so far: shown, but left out of automatic updates until the regular check finds them too.</summary>
    private readonly HashSet<string> _seenOnlyByLook = new();

    /// <summary>
    /// The Updates page opened: looks for new versions when nobody has for 15 minutes. It installs nothing and doesn't count
    /// as the regular check, whose time decides when automatic updates run.
    /// </summary>
    public async Task LookForUpdatesAsync()
    {
        if (!StartupDone || _checking || !PageCheck.IsDue(_settings.Current.LastCheckedUtc, _lastLook, DateTimeOffset.UtcNow)) return;
        await Task.WhenAll(CheckItemsAsync(Apps.ToList(), updateLastChecked: false, lookOnly: true), LookSelf?.Invoke() ?? Task.CompletedTask);
    }

    /// <summary>Retries only apps whose previous release lookup failed; successful release results are retained.</summary>
    public Task RetryFailedChecksAsync() =>
        CheckItemsAsync(Apps.Where(a => a.Check == CheckState.Failed).ToList(), updateLastChecked: false);

    private async Task CheckItemsAsync(List<AppItem> items, bool updateLastChecked, bool lookOnly = false)
    {
        if (_checking || items.Count == 0) return;
        IsChecking = true;
        Notify();

        try
        {
            var tasks = items.Select(async item =>
            {
                try
                {
                    var release = await ReleaseSource.GetLatestAsync(item.Entry);
                    // Compare like with like: winget's idea of the installed version against winget's newest.
                    item.WingetInstalledVersion = release?.Provider == "winget" && item.IsThirdParty && item.Record is not null
                        ? (await Winget.GetInstalledAsync(item.Entry.WingetId, CancellationToken.None))?.Version
                        : null;
                    var known = item.Latest?.Version;
                    item.Latest = release;
                    if (!lookOnly) _seenOnlyByLook.Remove(AutoKey(item));
                    else if (release is not null && release.Version != known) _seenOnlyByLook.Add(AutoKey(item));
                    item.Check = release is null ? CheckState.NoRelease : CheckState.Ok;
                    _checkErrors.Remove(item.Id);
                    // Merged-not-released and Release now are for the repository's owner only: anyone without a token
                    // that may push there never sees them (the repositories are public, so the count alone isn't enough).
                    item.Unreleased = release is not null && OwnsRepository(item.Entry) && await GitHubReleaseClient.CanReleaseAsync(item.Entry)
                        ? await GitHubReleaseClient.GetUnreleasedCountAsync(item.Entry, release.Tag)
                        : null;
                }
                catch (Exception ex)
                {
                    // Keep any previously retrieved release so one transient failure cannot erase good information.
                    item.Check = CheckState.Failed;
                    _checkErrors[item.Id] = ex;
                }
            }).ToList();
            await Task.WhenAll(tasks);

            // A skip or defer applies to one exact release only. A newer release is surfaced normally.
            var changedPreferences = false;
            foreach (var item in items.Where(a => a.Latest is not null))
            {
                var version = item.Latest!.Version;
                if (_settings.Current.SkippedUpdateVersions.TryGetValue(item.Id, out var skipped) &&
                    !string.Equals(skipped, version, StringComparison.OrdinalIgnoreCase))
                    changedPreferences |= _settings.Current.SkippedUpdateVersions.Remove(item.Id);
                if (_settings.Current.DeferredUpdateVersions.TryGetValue(item.Id, out var deferred) &&
                    !string.Equals(deferred, version, StringComparison.OrdinalIgnoreCase))
                {
                    changedPreferences |= _settings.Current.DeferredUpdateVersions.Remove(item.Id);
                    changedPreferences |= _settings.Current.DeferredUpdatesUntilUtc.Remove(item.Id);
                }
            }
            if (changedPreferences)
                _settings.Update(s => { /* persist cleaned release preferences */ });

            if (lookOnly) _lastLook = DateTimeOffset.UtcNow;
            else if (items.Any(a => a.Check != CheckState.Failed))
                _settings.Update(s => s.LastCheckedUtc = DateTimeOffset.UtcNow);

            ExplainCheckProblems();
            RebuildUnreleased();
        }
        finally
        {
            IsChecking = false;
            RebuildUpdatable();
        }

        if (updateLastChecked && _settings.Current.AutoUpdate && UpdatableByIntegra.Any(a => !a.IsThirdParty))
            await UpdateAllAsync(automatic: true);
        if (updateLastChecked) await UpdateThirdPartyAutomaticallyAsync();
    }

    /// <summary>Reinstalls a damaged portable app from its latest verified release.</summary>
    public Task RepairInstallationAsync(AppItem item) =>
        item.CanRepairInstallation ? InstallOrUpdateAsync(item) : Task.CompletedTask;

    public void DeferUpdate(AppItem item)
    {
        if (item.Latest is null || !item.HasWaitingUpdate) return;
        _settings.Update(s =>
        {
            s.SkippedUpdateVersions.Remove(item.Id);
            s.DeferredUpdateVersions[item.Id] = item.Latest.Version;
            s.DeferredUpdatesUntilUtc[item.Id] = DateTimeOffset.UtcNow.AddDays(7);
        });
        RebuildUpdatable();
    }

    public void SkipUpdate(AppItem item)
    {
        if (item.Latest is null || !item.HasWaitingUpdate) return;
        _settings.Update(s =>
        {
            s.DeferredUpdateVersions.Remove(item.Id);
            s.DeferredUpdatesUntilUtc.Remove(item.Id);
            s.SkippedUpdateVersions[item.Id] = item.Latest.Version;
        });
        RebuildUpdatable();
    }

    /// <summary>Keeps the app on the version it has, or lets Integra update it again.</summary>
    public void SetKept(AppItem item, bool keep)
    {
        if (keep && !item.CanKeep) return;
        _settings.Update(s =>
        {
            s.KeptApps.RemoveAll(id => id.Equals(item.Id, StringComparison.OrdinalIgnoreCase));
            if (keep) s.KeptApps.Add(item.Id);
        });
        RebuildUpdatable();
        if (!keep && _settings.Current.AutoUpdate && Updatable.Contains(item)) _ = UpdateAllAsync(automatic: true);
    }

    public void RestoreUpdate(AppItem item)
    {
        _settings.Update(s =>
        {
            s.KeptApps.RemoveAll(id => id.Equals(item.Id, StringComparison.OrdinalIgnoreCase));
            s.SkippedUpdateVersions.Remove(item.Id);
            s.DeferredUpdateVersions.Remove(item.Id);
            s.DeferredUpdatesUntilUtc.Remove(item.Id);
        });
        RebuildUpdatable();
    }

    /// <summary>Builds a support report without copying credentials or machine-specific paths.</summary>
    public string CreateDiagnosticReport()
    {
        var diagnostics = _allItems.Select(item =>
        {
            var record = item.Record;
            var integrity = record switch
            {
                { Kind: InstallKind.Portable or InstallKind.Tool, Path: { Length: > 0 } path } when File.Exists(path)
                    => "Executable exists",
                { Kind: InstallKind.Portable or InstallKind.Tool } => "Executable missing",
                { Kind: InstallKind.Msix } => "Windows package registration recorded; files not scanned",
                { Kind: InstallKind.Installer } => "External installer; file-level verification unavailable",
                _ => "Not installed"
            };
            return new DiagnosticApp(
                item.Name,
                item.Entry.IsThirdParty ? "Third party" : item.Entry.RepoSlug,
                item.Check.ToString(),
                record is null ? "Not installed" : "v" + record.Version,
                item.Latest?.Tag ?? "Unknown",
                record is null ? "—" : record.Kind.ToString(),
                integrity);
        });
        return DiagnosticReport.Build(AppInfo.Version, DateTimeOffset.Now,
            _settings.Current.LastCheckedUtc, diagnostics, Activity.Recent(20));
    }

    // ---------- install / update / uninstall / open ----------

    /// <summary>The button on a list row: Install, Update or Open.</summary>
    public Task PerformListActionAsync(AppItem item)
    {
        if (item.Record is { Kind: InstallKind.Tool } && !item.UpdateAvailable)
            return RepairAsync(item);
        if (item.Record is not null && !item.UpdateAvailable)
        {
            Open(item);
            return Task.CompletedTask;
        }
        return InstallOrUpdateAsync(item);
    }

    /// <summary>Installs or updates the chosen apps one after another, with no setup windows where the app allows it.</summary>
    public async Task InstallManyAsync(IEnumerable<AppItem> items)
    {
        foreach (var item in OrderWithDependencies(items))
            await InstallOrUpdateAsync(item, silent: true);
    }

    /// <summary>The chosen apps with any app they need (Discord for Vencord) added first when it isn't installed.</summary>
    internal List<AppItem> OrderWithDependencies(IEnumerable<AppItem> chosen)
    {
        var list = chosen.ToList();
        var ordered = new List<AppItem>();
        void Add(AppItem item)
        {
            if (ordered.Contains(item)) return;
            if (item.Entry.Tool is { RequiresApp.Length: > 0 } t &&
                _allItems.FirstOrDefault(a => a.Id == t.RequiresApp) is { Record: null } needed)
                Add(needed);
            ordered.Add(item);
        }
        foreach (var item in list) Add(item);
        return ordered;
    }

    public async Task RepairAsync(AppItem item)
    {
        if (item.IsBusy || item.Record is null) return;
        // A newer tool release replaces the saved copy and applies itself, which is a repair with the current tool.
        if (item.Latest is { } latest && VersionUtil.IsNewer(latest.Version, item.Record.Version))
        {
            await InstallOrUpdateAsync(item);
            RefreshToolStates();
            return;
        }
        item.BeginWork("Repairing…");
        RebuildUpdatable();
        await _gate.WaitAsync();
        try
        {
            await InstallerService.RepairToolAsync(item.Entry, item.Record, CancellationToken.None);
            Record(item, ActivityKind.Repaired, null, item.Record.Version);
        }
        catch (Exception ex)
        {
            item.ActionError = ex is UserFacingException ? ex.Message : "Something went wrong: " + ex.Message;
            Record(item, ActivityKind.Repaired, null, item.Record.Version, error: item.ActionError);
        }
        finally { item.EndWork(); _gate.Release(); RefreshToolStates(); RebuildUpdatable(); }
    }

    /// <summary>
    /// Installs or updates one app. A running app is left alone (<see cref="AppItem.BlockedByRunning"/>) unless the person
    /// agreed to have it closed, or it is a background app such as Porta, which closes and comes back by itself.
    /// </summary>
    public async Task InstallOrUpdateAsync(AppItem item, bool silent = false, bool automatic = false, bool close = false)
    {
        if (item.Entry.IsWebOnly && item.Record is null)
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(item.Entry.RepoUrl) { UseShellExecute = true }); item.ActionError = null; }
            catch { item.ActionError = "Couldn't open the download page."; }
            return;
        }

        if (item.IsBusy) return;
        item.BeginWork("Waiting…");
        RebuildUpdatable();

        var kind = item.Record is null ? ActivityKind.Installed : ActivityKind.Updated;
        var fromVersion = item.Record?.Version;
        var present = item.Record;
        var background = CanRestartForUpdate(item);
        var wasRunning = false;
        item.BlockedByRunning = false;
        await _gate.WaitAsync();
        try
        {
            wasRunning = present is not null && await Task.Run(() => RunningApps.IsRunning(item.Entry, present));
            StartupDiagnostics.Write($"{(present is null ? "Install" : "Update")} of {item.Name} ({(automatic ? "automatic" : "chosen by the user")}): {(wasRunning ? "it is running" : "it isn't running")}.");
            // Agreed to by the person a moment ago, so it closes now, while they are there to save. A background app closes last.
            if (wasRunning && !background) await InstallerService.EnsureClosedAsync(item.Entry, present, close, StageFor(item), CancellationToken.None);

            item.SetStage("Looking up the latest release…");
            var release = item.Latest ?? await ReleaseSource.GetLatestAsync(item.Entry);
            if (release is null)
            {
                item.Check = CheckState.NoRelease;
                throw new UserFacingException($"{item.Name} has no published release on {item.Entry.SourceName} yet.");
            }
            item.Latest = release;
            item.Check = CheckState.Ok;

            var progress = new Progress<double>(p => item.SetProgress(p)); // created on the UI thread
            var previous = item.IsDetected ? null : item.Record;
            var record = await _installer.InstallAsync(item.Entry, release, previous, progress, StageFor(item), CancellationToken.None, silent,
                present, mayClose: close || background);
            record.History = InstallerService.HistoryAfterInstall(previous, record);
            record.FirstInstalledAt = AppFacts.FirstInstalledAfter(present, record, Activity.Recent(ActivityLog.MaxEntries));

            await AppRegistration.SaveAndRegisterAsync(_store, record, StageFor(item));
            item.Record = record;
            Record(item, kind, fromVersion, record.Version, automatic);
            ForgetAutoFailures(item);

            var runsNow = await Task.Run(() => RunningApps.IsRunning(item.Entry, record));
            // Capta's setup starts it again itself; Scripta's never does, so there it was opened while its files changed.
            if (runsNow && !item.IsThirdParty && record is { Kind: InstallKind.Installer, Path: { } exe } && File.Exists(exe))
                item.ActionError = $"{item.Name} was updated, but it was opened while its files were being replaced. Close it and open it again.";
            else if (wasRunning && !runsNow) Reopen(item, record);
        }
        catch (AppRunningException ex)
        {
            // Not a failure: nothing was touched, and the row says the app is running.
            item.BlockedByRunning = true;
            item.StayedOpen = ex.AskedToClose;
            item.RunningNow = true;
        }
        catch (Exception ex)
        {
            // Closed for an update that then failed: the version that was there comes back.
            if (wasRunning && present is not null && !await Task.Run(() => RunningApps.IsRunning(item.Entry, present))) Reopen(item, present);
            item.ActionError = ex is UserFacingException ? ex.Message : "Something went wrong: " + ex.Message;
            Record(item, kind, fromVersion, item.Latest?.Version, automatic, item.ActionError);
        }
        finally
        {
            item.EndWork();
            _gate.Release();
            RebuildUpdatable();
        }
    }

    private static void Reopen(AppItem item, InstallRecord record)
    {
        try { InstallerService.Open(item.Entry, record, item.Entry.BackgroundLaunchArgs); }
        catch (Exception ex) { StartupDiagnostics.Write($"{item.Name} couldn't be opened again: {ex.Message}"); }
    }

    /// <summary>True when updating the app means asking the person first: it is running, and it isn't a background app.</summary>
    public async Task<bool> MustAskToCloseAsync(AppItem item) =>
        item.Record is { } record && !CanRestartForUpdate(item) && await Task.Run(() => RunningApps.IsRunning(item.Entry, record));

    private bool _lookingAtRunning;

    /// <summary>Notes which apps with an update are open now, for "Close it and update". The pages call it while they show.</summary>
    public async Task RefreshRunningAsync()
    {
        if (_lookingAtRunning) return;
        _lookingAtRunning = true;
        try
        {
            var items = _allItems.Where(a => a is { IsBusy: false, UpdateAvailable: true, Record: not null } && !CanRestartForUpdate(a)).ToList();
            var open = await Task.Run(() => items.Where(a => a.Record is { } record && RunningApps.IsRunning(a.Entry, record)).ToHashSet());
            foreach (var item in _allItems) item.RunningNow = open.Contains(item);
        }
        finally { _lookingAtRunning = false; }
    }

    /// <summary>A setup program only runs unattended when the catalog knows its silent switches; otherwise it needs the person.</summary>
    private static bool CanUpdateUnattended(AppItem item) =>
        item.Record?.Kind != InstallKind.Installer || item.Entry.SilentArgs.Length > 0;

    /// <summary>Why automatic updates must wait right now (outside the chosen hours, or a metered connection); null when they may run.</summary>
    public string? AutomaticUpdatesWaitReason() => UpdateWindow.WhyWait(DateTime.Now,
        _settings.Current.UpdateWindowStart, _settings.Current.UpdateWindowEnd,
        _settings.Current.AvoidMeteredConnections && Integra.Shell.NetworkCost.IsMetered(), _settings.Current.AvoidMeteredConnections,
        _settings.Current.UpdatesWaitingSince);

    public async Task UpdateAllAsync(bool automatic = false)
    {
        if (_updatingAll) return;
        if (automatic && UpdatableByIntegra.Any(a => !a.IsThirdParty) && AutomaticUpdatesWaitReason() is { } wait)
        {
            if (_settings.Current.UpdatesWaitingSince is null)
                _settings.Update(s => s.UpdatesWaitingSince = DateTime.Now);
            if (_updateBatchMessage != wait) { _updateBatchMessage = wait; Notify(); }
            return;
        }
        if (_settings.Current.UpdatesWaitingSince is not null)
            _settings.Update(s => s.UpdatesWaitingSince = null);
        // Third-party apps are updated automatically only by their own switch (UpdateThirdPartyAutomaticallyAsync).
        var eligible = UpdatableByIntegra
            .Where(item => !automatic || (!item.IsThirdParty && CanUpdateUnattended(item) && !item.IsDetected && !_autoFailed.Contains(AutoKey(item)) && !_seenOnlyByLook.Contains(AutoKey(item))))
            .ToList();
        // An open app is left alone, also after a click on Update all: its own row offers to close it.
        await RefreshRunningAsync();
        if (_updatingAll) return;
        var waiting = eligible.Where(item => item.RunningNow).ToList();
        var candidates = eligible.Except(waiting).ToList();
        if (waiting.Count > 0) _updateBatchMessage = WaitingText(waiting, automatic);
        if (candidates.Count == 0) { if (waiting.Count > 0) Notify(); return; }

        _updatingAll = true;
        var updated = new List<(string Name, string Version)>();
        var failed = new List<(string Name, string Error)>();
        _batchCurrent = 0;
        _batchTotal = candidates.Count;
        _batchCompleted = 0;
        _batchSucceeded = 0;
        _batchFailed = 0;
        _updateBatchMessage = null;
        Notify();

        try
        {
            foreach (var item in candidates)
            {
                _batchCurrent++;
                _currentBatchName = item.Name;
                Notify();
                await InstallOrUpdateAsync(item, silent: automatic, automatic: automatic);
                if (item.BlockedByRunning) waiting.Add(item); // opened, or wouldn't close, since
                else if (item.ActionError is null)
                {
                    _batchSucceeded++;
                    updated.Add((item.Name, item.Record?.Version ?? ""));
                }
                else
                {
                    _batchFailed++;
                    failed.Add((item.Name, item.ActionError));
                    if (automatic)
                        _autoFailed.Add(AutoKey(item));
                }
                _batchCompleted++;
                Notify();
            }
        }
        finally
        {
            _updatingAll = false;
            _updateBatchMessage = UpdateBatchSummary.Format(_batchSucceeded, _batchFailed);
            if (waiting.Count > 0)
                _updateBatchMessage = (_batchSucceeded + _batchFailed > 0 ? _updateBatchMessage + " " : "") + WaitingText(waiting, automatic);
            Notify();
            if (automatic && updated.Count + failed.Count > 0) AutoUpdatesFinished?.Invoke(this, new AutoUpdateReport(updated, failed));
        }
    }

    private static string WaitingText(List<AppItem> open, bool automatic)
    {
        var names = NotificationPlanner.JoinNames(open.Select(a => a.Name).ToList());
        return automatic ? $"Will update {names} once closed."
            : $"{names} {(open.Count == 1 ? "is" : "are")} running, so {(open.Count == 1 ? "it was" : "they were")} left alone. \"{AppItem.CloseAndUpdate}\" closes and updates {(open.Count == 1 ? "it" : "each")}.";
    }

    // ---------- automatic updates of third-party apps ----------

    private bool _updatingThirdParty;

    /// <summary>Sets an app's own "Update automatically" switch; kept only where it differs from the setting for all third-party apps.</summary>
    public void SetThirdPartyAutoUpdate(AppItem item, bool on)
    {
        if (!item.CanChooseAutoUpdate) return;
        _settings.Update(s => ThirdPartyAutoUpdate.SetForApp(item.Id, on, s.AutoUpdateThirdParty, s.ThirdPartyAutoUpdateApps));
        RebuildUpdatable();
    }

    private AutoUpdateCandidate CandidateFor(AppItem item)
    {
        var s = _settings.Current;
        var on = item.CanChooseAutoUpdate && ThirdPartyAutoUpdate.IsOn(item.Id, s.AutoUpdateThirdParty, s.ThirdPartyAutoUpdateApps);
        var available = item.UpdateAvailable && !IsUpdateSuppressed(item) && !item.IsKept;
        s.ThirdPartyAutoUpdateFailures.TryGetValue(item.Id, out var failure);
        return new AutoUpdateCandidate(on, item.Entry.HasWinget, available, item.UpdateReady,
            Running: on && available && IsRunning(item),
            NeedsAdministrator: ThirdPartyAutoUpdate.NeedsAdministrator(item.Record?.Path), failure);
    }

    /// <summary>True when the app's program is running, or Integra can't tell which program it is.</summary>
    private static bool IsRunning(AppItem item)
    {
        var names = new[] { SelfUpdatingApps.ExeName(item.Entry), item.Record?.ExeName ?? "" }
            .Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return names.Count == 0 || names.Any(AppStopper.IsRunning);
    }

    /// <summary>Works out what each third-party app's automatic update does now, for its notes and for UpdatesNeedingYou.</summary>
    private void RefreshAutoStates()
    {
        var s = _settings.Current;
        foreach (var item in _allItems.Where(a => a.IsThirdParty))
        {
            var candidate = CandidateFor(item);
            item.SetAutoUpdate(candidate.On, !s.ThirdPartyAutoUpdateApps.ContainsKey(item.Id),
                ThirdPartyAutoUpdate.Decide(candidate, DateTimeOffset.UtcNow), candidate.Failure);
        }
    }

    private void ForgetAutoFailures(AppItem item)
    {
        if (_settings.Current.ThirdPartyAutoUpdateFailures.ContainsKey(item.Id))
            _settings.Update(s => s.ThirdPartyAutoUpdateFailures.Remove(item.Id));
    }

    /// <summary>
    /// Updates, silently with winget, each third-party app whose "Update automatically" switch is on and that isn't running;
    /// run after the regular check, so a running app is tried again at the next check or the next sign-in. Waits while the
    /// connection is metered, outside the chosen hours and while battery saver is on. Each update, and each failure, goes
    /// into Recent activity and the log, and one notification follows.
    /// </summary>
    public async Task UpdateThirdPartyAutomaticallyAsync()
    {
        if (_updatingThirdParty || _updatingAll) return;
        RefreshAutoStates();
        var due = Apps.Where(a => a.AutoDecision == AutoUpdateDecision.Update && !a.IsBusy).ToList();
        if (due.Count == 0) return;

        var wait = AutomaticUpdatesWaitReason() ?? (Integra.Shell.BatterySaver.IsOn() ? "Automatic updates wait while battery saver is on." : null);
        if (wait is not null)
        {
            StartupDiagnostics.Write($"Automatic updates of {string.Join(", ", due.Select(a => a.Name))} wait: {wait}");
            if (_updateBatchMessage != wait) { _updateBatchMessage = wait; Notify(); }
            return;
        }

        _updatingThirdParty = true;
        var updated = new List<(string Name, string Version)>();
        var failed = new List<(string Name, string Error)>();
        try
        {
            foreach (var item in due)
            {
                // Looked at again just before, since the person may have opened it meanwhile.
                if (ThirdPartyAutoUpdate.Decide(CandidateFor(item), DateTimeOffset.UtcNow) != AutoUpdateDecision.Update) continue;
                var error = await AutoUpdateThirdPartyAsync(item);
                if (item.BlockedByRunning) continue; // opened meanwhile; tried again at the next check
                if (error is not null) failed.Add((item.Name, error));
                else updated.Add((item.Name, item.ComparedInstalledVersion ?? item.Latest?.Version ?? ""));
            }
        }
        finally
        {
            _updatingThirdParty = false;
            RebuildUpdatable();
        }
        if (updated.Count + failed.Count > 0) AutoUpdatesFinished?.Invoke(this, new AutoUpdateReport(updated, failed));
    }

    /// <summary>One automatic winget upgrade; returns the error for the person, or null when it worked.</summary>
    private async Task<string?> AutoUpdateThirdPartyAsync(AppItem item)
    {
        var from = item.ComparedInstalledVersion;
        var to = item.Latest?.Version;
        string? error = null;
        item.BeginWork("Updating automatically…");
        RebuildUpdatable();
        item.BlockedByRunning = false;
        await _gate.WaitAsync();
        try
        {
            if (await Task.Run(() => IsRunning(item))) { item.BlockedByRunning = true; return null; }
            StartupDiagnostics.Write($"Automatic update of {item.Name} from {from} to {to} with winget");
            // The agreements are accepted only because the person turned automatic updates on for this app.
            await Winget.UpgradeSilentlyAsync(item.Entry.WingetId, item.Name, acceptAgreements: CandidateFor(item).On, CancellationToken.None);

            var found = await InstalledAppDetector.DetectAsync(new[] { item.Entry }, CancellationToken.None);
            if (found.TryGetValue(item.Id, out var seen))
            {
                if (item.Record is { IsDetected: false } own) { if (RecordRefresh.Apply(own, seen, item.Entry.SelfUpdates)) _store.Set(own); item.Record = own; }
                else item.Record = seen;
            }
            item.WingetInstalledVersion = (await Winget.GetInstalledAsync(item.Entry.WingetId, CancellationToken.None))?.Version;
            Record(item, ActivityKind.Updated, from, item.ComparedInstalledVersion ?? to, automatic: true);
            StartupDiagnostics.Write($"Automatic update of {item.Name} finished: now {item.ComparedInstalledVersion}");
            ForgetAutoFailures(item);
        }
        catch (Exception ex)
        {
            error = ex is UserFacingException ? ex.Message : "Something went wrong: " + ex.Message;
            Record(item, ActivityKind.Updated, from, to, automatic: true, error: error);
            StartupDiagnostics.Write($"Automatic update of {item.Name} failed: {error}");
            _settings.Update(s => s.ThirdPartyAutoUpdateFailures[item.Id] =
                ThirdPartyAutoUpdate.Failed(s.ThirdPartyAutoUpdateFailures.GetValueOrDefault(item.Id), to ?? "", error, DateTimeOffset.UtcNow));
        }
        finally
        {
            item.EndWork();
            _gate.Release();
        }
        if (error is not null) item.ActionError = error;
        return error;
    }

    // ---------- apps installed for all users: one administrator prompt for all of them ----------

    private bool _updatingAllUsers;
    private string? _allUsersMessage;

    /// <summary>Third-party apps in Program Files with an update winget can install; updating them needs administrator rights.</summary>
    public List<AppItem> AllUsersUpdates => Updatable
        .Where(a => a.IsThirdParty && a.Entry.HasWinget && a.UpdateAvailable && ThirdPartyAutoUpdate.NeedsAdministrator(a.Record?.Path))
        .ToList();
    public bool HasAllUsersUpdates => AllUsersUpdates.Count > 0 || _allUsersMessage is not null;
    public bool CanUpdateAllUsers => !_updatingAllUsers && !_updatingAll && AllUsersUpdates.Any(a => !a.IsBusy);
    public string AllUsersButtonText => _updatingAllUsers ? "Updating…" : AllUsersUpdates.Count is > 1 and var n ? $"Update all-users apps ({n})" : "Update all-users apps";
    public string AllUsersText => AllUsersUpdates.Count == 0 ? "" :
        $"{NotificationPlanner.JoinNames(AllUsersUpdates.Select(a => a.Name).ToList())} {(AllUsersUpdates.Count == 1 ? "is" : "are")} installed for all users, " +
        "so updating needs administrator rights. One Windows prompt covers all of them; apps that are running are skipped.";
    public string AllUsersMessage => _allUsersMessage ?? "";
    public bool HasAllUsersMessage => _allUsersMessage is not null;

    /// <summary>
    /// The Updates page's "Update all-users apps" button, and nothing else, calls this: it updates every app installed for
    /// all users that isn't running, in one elevated winget run under a single administrator prompt, and says which were
    /// skipped. Integra never closes an app for it.
    /// </summary>
    public async Task UpdateAllUsersAppsAsync()
    {
        if (!CanUpdateAllUsers) return;
        var apps = AllUsersUpdates.Where(a => !a.IsBusy).ToList();
        var skipped = apps.Where(IsRunning).ToList();
        var due = apps.Except(skipped).ToList();
        var skippedText = skipped.Count == 0 ? "" :
            $" Skipped {NotificationPlanner.JoinNames(skipped.Select(a => a.Name).ToList())}: {(skipped.Count == 1 ? "it is" : "they are")} running. Close {(skipped.Count == 1 ? "it" : "them")} and click the button again.";
        if (due.Count == 0)
        {
            _allUsersMessage = "Nothing was updated." + skippedText;
            Notify();
            return;
        }

        _updatingAllUsers = true;
        _allUsersMessage = null;
        var from = due.ToDictionary(a => a.Id, a => a.ComparedInstalledVersion);
        foreach (var item in due) item.BeginWork("Updating, after the administrator prompt…");
        RebuildUpdatable();
        await _gate.WaitAsync();
        var updated = new List<AppItem>();
        var failed = new List<AppItem>();
        try
        {
            StartupDiagnostics.Write($"Updating all-users apps with one administrator prompt: {string.Join(", ", due.Select(a => a.Name))}" +
                (skipped.Count > 0 ? $"; skipped while running: {string.Join(", ", skipped.Select(a => a.Name))}" : ""));
            var results = await AllUsersUpdate.RunAsync(due.Select(a => a.Entry.WingetId).ToList(), CancellationToken.None);
            var found = await InstalledAppDetector.DetectAsync(due.Select(a => a.Entry), CancellationToken.None);
            foreach (var item in due)
            {
                var ok = results.TryGetValue(item.Entry.WingetId, out var code) && Winget.Succeeded(code);
                if (found.TryGetValue(item.Id, out var seen))
                {
                    if (item.Record is { IsDetected: false } own) { if (RecordRefresh.Apply(own, seen, item.Entry.SelfUpdates)) _store.Set(own); item.Record = own; }
                    else item.Record = seen;
                }
                item.WingetInstalledVersion = (await Winget.GetInstalledAsync(item.Entry.WingetId, CancellationToken.None))?.Version;
                if (ok)
                {
                    updated.Add(item);
                    Record(item, ActivityKind.Updated, from[item.Id], item.ComparedInstalledVersion);
                    ForgetAutoFailures(item);
                }
                else
                {
                    var error = results.ContainsKey(item.Entry.WingetId)
                        ? $"winget couldn't update {item.Name} (code 0x{code:X8})."
                        : $"The update of {item.Name} didn't finish.";
                    failed.Add(item);
                    item.ActionError = error;
                    Record(item, ActivityKind.Updated, from[item.Id], item.Latest?.Version, error: error);
                }
                StartupDiagnostics.Write($"All-users update of {item.Name}: {(ok ? "done" : "failed")}{(results.ContainsKey(item.Entry.WingetId) ? $" (code {code})" : "")}");
            }
            _allUsersMessage = (updated.Count > 0 ? $"Updated {NotificationPlanner.JoinNames(updated.Select(a => a.Name).ToList())}." : "") +
                (failed.Count > 0 ? $"{(updated.Count > 0 ? " " : "")}Couldn't update {NotificationPlanner.JoinNames(failed.Select(a => a.Name).ToList())}." : "") +
                skippedText;
        }
        catch (OperationCanceledException)
        {
            _allUsersMessage = "Nothing was updated: the administrator prompt was declined." + skippedText;
            StartupDiagnostics.Write("All-users update: the administrator prompt was declined");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            _allUsersMessage = "Couldn't start the update: " + ex.Message + skippedText;
            StartupDiagnostics.Write("All-users update couldn't start: " + ex.Message);
        }
        finally
        {
            foreach (var item in due) item.EndWork();
            _gate.Release();
            _updatingAllUsers = false;
            RebuildUpdatable();
        }
    }

    private static bool CanRestartForUpdate(AppItem item) => AutoUpdateGate.ClosesAndReturns(item.Entry, item.Record);

    private static string AutoKey(AppItem item) => item.Id + "@" + item.Latest?.Version;

    public async Task RollbackAsync(VersionHistoryItem historyItem)
    {
        var item = historyItem.App;
        if (item.IsBusy || item.Record is not { Kind: InstallKind.Portable } current || !historyItem.CanRollback) return;
        item.BeginWork("Preparing rollback…");
        RebuildUpdatable();
        await _gate.WaitAsync();
        try
        {
            var restored = await _installer.RestorePortableAsync(item.Entry, current, historyItem.Version, StageFor(item), CancellationToken.None);
            restored.FirstInstalledAt = AppFacts.FirstInstalled(current, Activity.Recent(ActivityLog.MaxEntries));
            await AppRegistration.SaveAndRegisterAsync(_store, restored, StageFor(item));
            item.Record = restored;
            item.ActionError = null;
            Record(item, ActivityKind.RolledBack, current.Version, restored.Version);
        }
        catch (Exception ex)
        {
            item.ActionError = ex is UserFacingException ? ex.Message : "Rollback failed: " + ex.Message;
            Record(item, ActivityKind.RolledBack, current.Version, historyItem.Version.Version, error: item.ActionError);
        }
        finally
        {
            item.EndWork();
            _gate.Release();
            RebuildUpdatable();
        }
    }

    public async Task UninstallAsync(AppItem item)
    {
        if (item.IsBusy || item.Record is null) return;
        item.BeginWork("Waiting…");
        RebuildUpdatable();

        await _gate.WaitAsync();
        try
        {
            var version = item.Record.Version;
            await _installer.UninstallAsync(item.Entry, item.Record, StageFor(item), CancellationToken.None);
            _store.Remove(item.Id);
            item.Record = null;
            Record(item, ActivityKind.Uninstalled, version, null);
        }
        catch (Exception ex)
        {
            item.ActionError = ex is UserFacingException ? ex.Message : "Something went wrong: " + ex.Message;
            Record(item, ActivityKind.Uninstalled, item.Record?.Version, null, error: item.ActionError);
        }
        finally
        {
            item.EndWork();
            _gate.Release();
            RebuildUpdatable();
        }
    }

    public void Open(AppItem item)
    {
        if (item.Record is null) return;
        try
        {
            InstallerService.Open(item.Entry, item.Record);
            item.ActionError = null;
        }
        catch (Exception ex)
        {
            item.ActionError = ex is UserFacingException ? ex.Message : "Couldn't open " + item.Name + ".";
        }
    }

    // ---------- helpers ----------

    /// <summary>Installer code reports stages from background threads; hop back to the UI thread.</summary>
    private Action<string> StageFor(AppItem item) => text =>
    {
        if (_ui is null || _ui.HasThreadAccess) item.SetStage(text);
        else _ui.TryEnqueue(() => item.SetStage(text));
    };

    private void RebuildUpdatable()
    {
        foreach (var item in Apps) item.IsKept = UpdateVisibility.IsKept(item.Id, _settings.Current.KeptApps);
        RefreshAutoStates();
        RefreshDetails();
        var candidates = Apps.Where(a => a.HasWaitingUpdate).ToList();
        var visible = candidates.Where(a => !IsUpdateSuppressed(a)).ToList();
        var suppressed = candidates.Except(visible).ToList();

        foreach (var item in candidates)
            item.SuppressionLabel = item.IsKept
                ? UpdateVisibility.KeptLabel(item.Record!.Version, item.Latest?.Version ?? item.StagedVersion ?? "")
                : IsUpdateSuppressed(item)
                ? UpdateVisibility.SuppressionLabel(item.Id, item.Latest!.Version,
                    _settings.Current.SkippedUpdateVersions,
                    _settings.Current.DeferredUpdateVersions,
                    _settings.Current.DeferredUpdatesUntilUtc)
                : "";

        if (!visible.SequenceEqual(Updatable))
        {
            Updatable.Clear();
            foreach (var a in visible) Updatable.Add(a);
        }
        if (!suppressed.SequenceEqual(SuppressedUpdates))
        {
            SuppressedUpdates.Clear();
            foreach (var a in suppressed) SuppressedUpdates.Add(a);
        }
        RebuildHistory();
        Notify();
        AttentionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RebuildHistory()
    {
        var entries = Apps
            .Where(a => a.Record is not null)
            .SelectMany(a =>
            {
                var record = a.Record!;
                var current = new InstallHistoryEntry
                {
                    Version = record.Version, Path = record.Path ?? "", ExeName = record.ExeName ?? "",
                    AssetName = record.AssetName, StopCommand = record.StopCommand,
                    SignerThumbprint = record.SignerThumbprint ?? "", InstalledAt = record.InstalledAt,
                };
                var rows = new List<VersionHistoryItem> { new(a, current, isCurrent: true) };
                if (record.Kind == InstallKind.Portable)
                    rows.AddRange(record.History
                        .Where(h => !string.IsNullOrWhiteSpace(h.SignerThumbprint) && File.Exists(h.Path))
                        .Select(h => new VersionHistoryItem(a, h)));
                return rows;
            })
            .ToList();
        HistoryItems.Clear();
        foreach (var entry in entries) HistoryItems.Add(entry);
        Notify();
    }

    private bool IsUpdateSuppressed(AppItem item) =>
        item.Latest is not null && (item.IsKept || UpdateVisibility.IsSuppressed(
            item.Id, item.Latest.Version,
            _settings.Current.SkippedUpdateVersions,
            _settings.Current.DeferredUpdateVersions,
            _settings.Current.DeferredUpdatesUntilUtc,
            DateTimeOffset.UtcNow));

    private void Notify() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
}

/// <summary>What one round of automatic updates did.</summary>
public sealed record AutoUpdateReport(
    IReadOnlyList<(string Name, string Version)> Updated, IReadOnlyList<(string Name, string Error)> Failed);
