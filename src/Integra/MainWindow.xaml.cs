using System.Diagnostics;
using Integra.Models;
using Integra.Pages;
using Integra.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Integra;

public sealed partial class MainWindow : Window
{
    private bool _syncingToggle;
    private readonly SelfUpdateService _selfUpdate = new();
    private IntegraUpdate? _availableSelfUpdate;

    public MainWindow()
    {
        StartupDiagnostics.Write("Constructing MainWindow.");
        InitializeComponent();

        Title = AppInfo.Name;
        SystemBackdrop = new MicaBackdrop();
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1180, 760));

        var icoPath = Path.Combine(AppPaths.AssetsDir, "integra.ico");
        if (File.Exists(icoPath)) AppWindow.SetIcon(icoPath);

        HeaderIcon.Source = Integra.Shell.SharpIcon.FromFile(AppPaths.ResolveAsset("Assets/Apps/integra.png"), 24);
        TitleIcon.Source = Integra.Shell.SharpIcon.FromFile(AppPaths.ResolveAsset("Assets/Apps/integra.png"), 16);
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleRow);
        Activated += (_, e) => TitleText.Opacity = e.WindowActivationState == WindowActivationState.Deactivated ? 0.6 : 1;
        // Windows' accent color or high contrast changed while Integra is open.
        _windowsColors.ColorValuesChanged += (_, _) => DispatcherQueue.TryEnqueue(ApplyTheme);

        // Theme: follow the system until the person picks Light or Dark.
        App.Suite.Settings.Changed += (_, _) => ApplyTheme();
        RootGrid.ActualThemeChanged += (_, _) => { SyncToggle(); ColorCaptionButtons(); };
        ApplyTheme();

        // "Updates" shows how many apps have a newer release.
        App.Suite.Updatable.CollectionChanged += (_, _) => UpdateBadge();

        // A failed check (no internet, DNS, GitHub's limit) is said on every page, not only on Updates.
        App.Suite.PropertyChanged += (_, _) =>
        {
            if (DispatcherQueue.HasThreadAccess) ShowCheckProblem();
            else DispatcherQueue.TryEnqueue(ShowCheckProblem);
        };

        Nav.SelectedItem = AppsItem;
        ContentFrame.Navigate(typeof(AppsPage));

        // Closing the window keeps Integra running in the notification area, unless that is switched off or Integra is exiting.
        AppWindow.Closing += (_, args) =>
        {
            if (App.IsExiting || !App.Suite.Settings.Current.KeepRunningInTray) return;
            args.Cancel = true;
            AppWindow.Hide();
            // A waiting automatic update installs now that the window is closed, and Integra starts back in the tray.
            if (_availableSelfUpdate is not null && AutoApplies) DispatcherQueue.TryEnqueue(async () => await TryAutoApplyAsync());
        };
        SelfUpdateInfoBar.Closed += (_, e) => { if (_showingWait && e.Reason == InfoBarCloseReason.CloseButton) _waitBarHidden = true; };
        ShowUpdatedLine();
        Closed += (_, _) => { if (!App.IsExiting) App.Quit(); };

        // Load the catalog and check GitHub (if due) after the window is up.
        StartupDiagnostics.Write("MainWindow constructor completed; starting background initialization.");
        _ = StartAsync();
    }

    private string? _shownCheckProblem;

    private void ShowCheckProblem()
    {
        var suite = App.Suite;
        var text = suite.HasCheckMessage ? suite.CheckProblemTitle + "|" + suite.CheckMessage : null;
        if (text == _shownCheckProblem) return;
        _shownCheckProblem = text;
        if (text is null)
        {
            CheckProblemBar.IsOpen = false;
            return;
        }
        CheckProblemBar.Title = suite.CheckProblemTitle;
        CheckProblemBar.Message = suite.CheckMessage;
        var tokenProblem = suite.CheckMessage!.Contains("Settings > GitHub access", StringComparison.Ordinal);
        var button = new Button { Content = tokenProblem ? "Open Settings" : "Try again" };
        button.Click += async (_, _) =>
        {
            if (tokenProblem)
            {
                Nav.SelectedItem = Nav.SettingsItem;
                return;
            }
            button.IsEnabled = false;
            await Task.WhenAll(suite.RetryFailedChecksAsync(), suite.SelfCheckError is null ? Task.CompletedTask : CheckSelfUpdateAsync());
            button.IsEnabled = true;
        };
        CheckProblemBar.ActionButton = button;
        CheckProblemBar.IsOpen = true;
    }

    /// <summary>Started at sign-in or after a quiet update: the window is never shown; only the tray icon appears.</summary>
    public void StartHidden() => AppWindow.Hide();

    /// <summary>
    /// Brings the window back from the tray or the taskbar and puts it in front. Activate() alone can leave it behind
    /// other windows, so it asks Windows directly; that works when the click came to Integra (tray icon, notification)
    /// or the start that was handed over passed on the right (Program.cs). Otherwise Windows flashes its taskbar button.
    /// </summary>
    public void ShowAndFocus()
    {
        _signInWait.End();
        AppWindow.Show();
        if (AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter { State: Microsoft.UI.Windowing.OverlappedPresenterState.Minimized } presenter)
            presenter.Restore();
        Activate();
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        bool front = SetForegroundWindow(hwnd) || GetForegroundWindow() == hwnd;
        StartupDiagnostics.Write(front ? "Window shown in front." : "Window shown, but Windows kept it behind other windows.");
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    // ----- "Updated to 0.5.x" -----

    private void ShowUpdatedLine()
    {
        var settings = App.Suite.Settings;
        var line = SelfUpdateTiming.UpdatedLine(settings.Current.LastSeenVersion, AppInfo.Version, settings.StartupDefaultJustApplied);
        if (line is null)
        {
            if (settings.Current.LastSeenVersion != AppInfo.Version) settings.Update(s => s.LastSeenVersion = AppInfo.Version); // a first install
            return;
        }
        StartupDiagnostics.Write($"{line} (last seen {settings.Current.LastSeenVersion ?? "before this was recorded"}).");
        UpdatedText.Text = line;
        UpdatedWhatsNew.NavigateUri = new Uri(SelfUpdateTiming.ReleasePage(AppInfo.Version));
        UpdatedLine.Visibility = Visibility.Visible;
        // Shown once: counted as seen when the window first comes up, so the next start doesn't say it again.
        void Seen(object sender, WindowActivatedEventArgs e)
        {
            if (e.WindowActivationState == WindowActivationState.Deactivated) return;
            Activated -= Seen;
            settings.Update(s => s.LastSeenVersion = AppInfo.Version);
        }
        Activated += Seen;
    }

    private void DismissUpdatedLine_Click(object sender, RoutedEventArgs e)
    {
        UpdatedLine.Visibility = Visibility.Collapsed;
        App.Suite.Settings.Update(s => s.LastSeenVersion = AppInfo.Version);
    }

    /// <summary>Opens the built-in update center, including when Integra was already running in the tray.</summary>
    public void ShowUpdates()
    {
        ShowAndFocus();
        Nav.SelectedItem = UpdatesItem;
    }

    // Decided while the window is built, before App uses up the note that reopens the Updates page.
    private readonly SignInWait _signInWait = SignInWait.For(Environment.GetCommandLineArgs(),
        SelfUpdateTiming.ReopenOnUpdates(App.Suite.Settings.Current.ReopenOnUpdatesNoteUtc, DateTimeOffset.UtcNow));

    private async Task WaitAtSignInAsync()
    {
        if (_signInWait.Length > TimeSpan.Zero)
            StartupDiagnostics.Write($"Quiet start: update checks wait {_signInWait.Length.TotalSeconds:0} s, or until the window is opened.");
        await _signInWait.WaitAsync();
        StartupDiagnostics.Write("Update checks starting.");
    }

    private async Task StartAsync()
    {
        StartupDiagnostics.Write("Main window startup tasks beginning.");
        App.Suite.CheckSelf = () => _selfUpdating ? Task.CompletedTask : CheckSelfUpdateAsync();
        App.Suite.LookSelf = LookForSelfUpdateAsync;
        App.Suite.InstallSelf = () =>
        {
            _availableSelfUpdate ??= App.Suite.SelfUpdate;
            return ApplySelfUpdateAsync(automatic: false);
        };
        try
        {
            await App.Suite.InitializeAsync(DispatcherQueue, WaitAtSignInAsync);
            StartupDiagnostics.Write("Suite initialization completed.");
        }
        catch (Exception ex)
        {
            StartupDiagnostics.RecordException("Suite initialization failed; keeping the window open", ex);
        }

        await CheckSelfUpdateAsync();
        StartupDiagnostics.Write("Initial self-update check completed; main window startup is ready.");

        // Integra is often left running in the tray. Look again at the configured interval, and retry a held-back
        // automatic update every few minutes so it lands soon after the suite goes idle.
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMinutes(5);
        timer.Tick += async (_, _) => await SelfUpdateTickAsync();
        timer.Start();
    }

    private bool _selfUpdating;
    private DateTimeOffset _nextSelfCheck = DateTimeOffset.UtcNow.AddHours(App.Suite.Settings.Current.CheckIntervalHours);
    private int _consecutiveCheckFailures;
    private readonly SelfUpdateBackoff _backoff = new();

    private const int CheckFailuresBeforeWarning = 3;

    /// <summary>A copy run from a build folder (bin\x64\...) is a developer build; the installer would overwrite the build output.</summary>
    private static bool RunsFromBuildFolder() =>
        AppContext.BaseDirectory.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase);

    private bool AutoApplies => App.Suite.Settings.Current.AutoUpdateIntegra && !RunsFromBuildFolder();

    private async Task SelfUpdateTickAsync()
    {
        if (_selfUpdating) return;
        if (_availableSelfUpdate is not null && AutoApplies)
            await TryAutoApplyAsync();
        else if (DateTimeOffset.UtcNow >= _nextSelfCheck)
            await CheckSelfUpdateAsync();
    }

    /// <summary>Independent of the app-catalog checks: a GitHub outage must never block startup.</summary>
    private async Task CheckSelfUpdateAsync()
    {
        _nextSelfCheck = DateTimeOffset.UtcNow.AddHours(App.Suite.Settings.Current.CheckIntervalHours);
        try
        {
            _availableSelfUpdate = await _selfUpdate.CheckAsync();
            _consecutiveCheckFailures = 0;
            App.Suite.SelfCheckError = null;
            App.Suite.SelfUpdate = _availableSelfUpdate;
            StartupDiagnostics.Write(_availableSelfUpdate is { } found
                ? $"Self-update check: Integra {found.Release.Version} is available (running {AppInfo.Version})."
                : $"Self-update check: no release newer than {AppInfo.Version}. Next check after {_nextSelfCheck.ToLocalTime():g}.");
            if (_availableSelfUpdate is null)
            {
                if (!_selfUpdating) SelfUpdateInfoBar.IsOpen = false;
                return;
            }

            if (AutoApplies)
            {
                await TryAutoApplyAsync();
                return;
            }

            ShowManualOffer();
        }
        catch (CheckFailedException ex)
        {
            // Network, DNS and GitHub-limit problems go in the shared "can't check" banner, said at once, retried soon.
            App.Suite.SelfCheckError = ex;
            if (App.Suite.RetryChecksAt is { } retry) _nextSelfCheck = retry;
            StartupDiagnostics.Write($"Self-update check failed: {ex.Message} Next try after {_nextSelfCheck.ToLocalTime():g}.");
        }
        catch (Exception ex)
        {
            _consecutiveCheckFailures++;
            StartupDiagnostics.Write($"Self-update check failed ({ex.GetType().Name}): {ex.Message}");

            // A missing asset or digest won't fix itself and says what is wrong; a network blip is only worth showing if it persists.
            if (ex is UserFacingException || _consecutiveCheckFailures >= CheckFailuresBeforeWarning)
                ShowError("Integra can't check for updates",
                    ex is UserFacingException ? ex.Message : "GitHub couldn't be reached, or the saved GitHub token no longer works. Integra will keep trying.");
        }
    }

    /// <summary>The Updates page opened: only shows what is new. The regular check keeps its time, and it alone starts an automatic update.</summary>
    private async Task LookForSelfUpdateAsync()
    {
        if (_selfUpdating || _availableSelfUpdate is not null) return;
        try
        {
            if (await _selfUpdate.CheckAsync() is { } found) App.Suite.SelfUpdate = found;
        }
        catch (Exception ex) { StartupDiagnostics.Write($"Looking for a newer Integra failed ({ex.GetType().Name}): {ex.Message}"); }
    }

    private void ShowManualOffer()
    {
        var update = _availableSelfUpdate!;
        NotWaiting();
        SelfUpdateInfoBar.Severity = InfoBarSeverity.Informational;
        SelfUpdateInfoBar.Title = $"Integra {update.Release.Version} is available";
        SelfUpdateInfoBar.Message = $"You're running {AppInfo.Version}. Download and verify the official GitHub installer, then install it.";
        var button = new Button { Content = "Download and install" };
        button.Click += SelfUpdate_Click;
        SelfUpdateInfoBar.ActionButton = button;
        SelfUpdateInfoBar.IsOpen = true;
    }

    private void ShowError(string title, string message, bool offerRetry = false)
    {
        NotWaiting();
        SelfUpdateInfoBar.Severity = InfoBarSeverity.Error;
        SelfUpdateInfoBar.Title = title;
        SelfUpdateInfoBar.Message = message;
        if (offerRetry)
        {
            var retry = new Button { Content = "Try again" };
            retry.Click += async (_, _) =>
            {
                _backoff.Reset();
                retry.IsEnabled = false;
                await ApplySelfUpdateAsync(automatic: false);
            };
            SelfUpdateInfoBar.ActionButton = retry;
        }
        else
        {
            SelfUpdateInfoBar.ActionButton = null;
        }
        SelfUpdateInfoBar.IsOpen = true;
    }

    /// <summary>Applies a pending update only when no install is running and the version isn't in a failure back-off.</summary>
    private async Task TryAutoApplyAsync()
    {
        var update = _availableSelfUpdate;
        if (update is null || _selfUpdating) return;

        if (!_backoff.ShouldAttempt(update.Release.Version, DateTimeOffset.UtcNow)) return;

        // Same hours and metered-connection rule as app updates. The offer stays, so a click still installs it now.
        if (App.Suite.AutomaticUpdatesWaitReason() is { } wait)
        {
            ShowManualOffer();
            SelfUpdateInfoBar.Message += " " + wait;
            return;
        }

        // With the tray off, closing the window ends Integra, so there is no close to wait for.
        bool windowOpen = AppWindow.IsVisible && App.Suite.Settings.Current.KeepRunningInTray;
        var now = DateTimeOffset.UtcNow;
        switch (SelfUpdateTiming.Decide(windowOpen, App.Suite.IsBusy, _waitingSince, now))
        {
            case SelfUpdateStep.WaitForInstalls:
                NotWaiting();
                SelfUpdateInfoBar.Severity = InfoBarSeverity.Informational;
                SelfUpdateInfoBar.Title = $"Integra {update.Release.Version} will install when updates finish";
                SelfUpdateInfoBar.Message = windowOpen
                    ? "An install is running. After it, Integra's update installs when you close this window."
                    : "Integra is busy installing apps and will restart afterwards.";
                SelfUpdateInfoBar.ActionButton = null;
                SelfUpdateInfoBar.IsOpen = true;
                return;
            case SelfUpdateStep.WaitForWindow:
                if (_waitingSince is null) StartupDiagnostics.Write($"Self-update: Integra {update.Release.Version} waits until the window is closed.");
                _waitingSince ??= now;
                ShowWaiting(update, offeredAgain: false);
                return;
            case SelfUpdateStep.OfferAgain:
                StartupDiagnostics.Write($"Self-update: Integra {update.Release.Version} has waited {SelfUpdateTiming.OfferAgainAfter.TotalDays:0} days for the window to close; offering it again.");
                _waitingSince = now; // and again after as long, if it's still open
                _waitBarHidden = false;
                ShowWaiting(update, offeredAgain: true);
                return;
        }

        _waitingSince = null;
        NotWaiting();
        SelfUpdateInfoBar.Severity = InfoBarSeverity.Informational;
        SelfUpdateInfoBar.Title = $"Updating Integra to {update.Release.Version}";
        SelfUpdateInfoBar.ActionButton = null;
        SelfUpdateInfoBar.IsOpen = true;
        await ApplySelfUpdateAsync(automatic: true);
    }

    private DateTimeOffset? _waitingSince;
    private bool _showingWait;
    private bool _waitBarHidden;

    /// <summary>"Installs when you close this window", with "Install now". Its ✕ hides it until it's offered again.</summary>
    private void ShowWaiting(IntegraUpdate update, bool offeredAgain)
    {
        _showingWait = true;
        App.Suite.SelfUpdateWaiting = true;
        SelfUpdateInfoBar.Severity = InfoBarSeverity.Informational;
        SelfUpdateInfoBar.Title = offeredAgain
            ? $"Integra {update.Release.Version} has been waiting {SelfUpdateTiming.OfferAgainAfter.TotalDays:0} days"
            : $"Integra {update.Release.Version} is ready";
        SelfUpdateInfoBar.Message = SelfUpdateTiming.WaitingMessage;
        var button = new Button { Content = "Install now" };
        button.Click += SelfUpdate_Click;
        SelfUpdateInfoBar.ActionButton = button;
        SelfUpdateInfoBar.IsClosable = true;
        if (!_waitBarHidden) SelfUpdateInfoBar.IsOpen = true;
    }

    private void NotWaiting()
    {
        _showingWait = false;
        App.Suite.SelfUpdateWaiting = false;
        SelfUpdateInfoBar.IsClosable = false;
    }

    private async void SelfUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button button) button.IsEnabled = false;
        await ApplySelfUpdateAsync(automatic: false);
    }

    private async Task ApplySelfUpdateAsync(bool automatic)
    {
        if (_availableSelfUpdate is null || _selfUpdating) return;
        var update = _availableSelfUpdate;

        if (!automatic && App.Suite.IsBusy)
        {
            ShowError("Integra is busy", "Wait for the running install or update to finish, then try again.", offerRetry: true);
            return;
        }

        _selfUpdating = true;
        _waitingSince = null;
        NotWaiting();
        StartupDiagnostics.Write($"Self-update: installing Integra {update.Release.Version} ({(automatic ? "automatic" : "chosen by the user")}).");
        try
        {
            SelfUpdateInfoBar.Message = "Downloading and verifying the installer…";
            var progress = new Progress<double>(value =>
                SelfUpdateInfoBar.Message = $"Downloading Integra {update.Release.Version}: {value:P0}");
            var installer = await _selfUpdate.DownloadInstallerAsync(update, progress);
            SelfUpdateInfoBar.Message = "Verified. Starting the Integra installer…";

            // An update the person started opens again on the Updates page; an automatic one starts back in the tray.
            App.Suite.Settings.Update(s => s.ReopenOnUpdatesNoteUtc = automatic ? null : DateTimeOffset.UtcNow);
            Process.Start(new ProcessStartInfo
            {
                FileName = installer,
                Arguments = $"/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP- /DIR=\"{AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar)}\"",
                UseShellExecute = true,
            });

            // Install into the directory this copy is running from, whether it came from the installer or the portable ZIP. Exit first to avoid locked binaries.
            App.Quit();
        }
        catch (Exception ex)
        {
            _selfUpdating = false;
            if (App.Suite.Settings.Current.ReopenOnUpdatesNoteUtc is not null) App.Suite.Settings.Update(s => s.ReopenOnUpdatesNoteUtc = null);
            StartupDiagnostics.Write($"Self-update of Integra {update.Release.Version} failed ({ex.GetType().Name}): {ex.Message}");
            if (automatic) _backoff.RecordFailure(update.Release.Version, DateTimeOffset.UtcNow);
            var reason = ex is UserFacingException ? ex.Message : "The installer couldn't be downloaded or started. Integra is still running.";
            ShowError("Integra couldn't update",
                automatic ? reason + " Integra will try again later." : reason,
                offerRetry: true);
        }
    }

    private void Nav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.IsSettingsSelected)
        {
            ContentFrame.Navigate(typeof(SettingsPage));
            return;
        }

        switch ((args.SelectedItem as NavigationViewItem)?.Tag as string)
        {
            case "apps": ContentFrame.Navigate(typeof(AppsPage)); break;
            case "updates": ContentFrame.Navigate(typeof(UpdatesPage)); break;
        }
    }

    // ----- theme -----

    private void ApplyTheme()
    {
        var theme = App.Suite.Settings.Current.Theme switch
        {
            ThemeChoice.Light => ElementTheme.Light,
            ThemeChoice.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };
        Integra.Shell.Accent.Apply(App.Suite.Settings.Current.AccentColor);
        RootGrid.RequestedTheme = theme;
        SyncToggle();
        ColorCaptionButtons();
    }

    private readonly Windows.UI.ViewManagement.UISettings _windowsColors = new();

    /// <summary>Minimize, Maximize and Close in the window's own dark or light. High contrast keeps Windows' colors.</summary>
    private void ColorCaptionButtons()
    {
        var bar = AppWindow.TitleBar;
        if (new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast)
        {
            bar.ButtonBackgroundColor = bar.ButtonInactiveBackgroundColor = bar.ButtonForegroundColor = bar.ButtonInactiveForegroundColor = null;
            bar.ButtonHoverBackgroundColor = bar.ButtonHoverForegroundColor = bar.ButtonPressedBackgroundColor = bar.ButtonPressedForegroundColor = null;
            return;
        }
        var ink = RootGrid.ActualTheme == ElementTheme.Dark ? Microsoft.UI.Colors.White : Microsoft.UI.Colors.Black;
        Windows.UI.Color Ink(byte strength) => Windows.UI.Color.FromArgb(strength, ink.R, ink.G, ink.B);
        bar.ButtonBackgroundColor = bar.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
        bar.ButtonForegroundColor = bar.ButtonHoverForegroundColor = bar.ButtonPressedForegroundColor = ink;
        bar.ButtonInactiveForegroundColor = RootGrid.ActualTheme == ElementTheme.Dark ? Windows.UI.Color.FromArgb(255, 150, 150, 150) : Windows.UI.Color.FromArgb(255, 110, 110, 110);
        bar.ButtonHoverBackgroundColor = Ink(0x18);
        bar.ButtonPressedBackgroundColor = Ink(0x10);
    }

    /// <summary>Shows the theme in effect (even when it comes from the system) without changing the saved choice.</summary>
    private void SyncToggle()
    {
        var dark = RootGrid.ActualTheme == ElementTheme.Dark;
        _syncingToggle = true;
        ThemeToggle.IsOn = dark;
        _syncingToggle = false;
        ThemeGlyph.Glyph = dark ? "\uE708" : "\uE706"; // moon : sun (Segoe Fluent Icons)
    }

    private void ThemeToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_syncingToggle) return;
        var choice = ThemeToggle.IsOn ? ThemeChoice.Dark : ThemeChoice.Light;
        App.Suite.Settings.Update(s => s.Theme = choice);
    }

    private void UpdateBadge()
    {
        var count = App.Suite.Updatable.Count;
        UpdatesItem.InfoBadge = count > 0 ? new InfoBadge { Value = count } : null;
    }
}
