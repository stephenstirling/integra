using System.Runtime.InteropServices;
using Integra.Services;
using Integra.Shell;
using Integra.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Microsoft.Windows.AppNotifications;
using Windows.ApplicationModel.Activation;

namespace Integra;

public partial class App : Application
{
    /// <summary>The shared app list and settings. Created on first use, which happens on the UI thread.</summary>
    public static SuiteManager Suite { get; } = new();

    public static MainWindow? MainWindow { get; private set; }

    /// <summary>Set once Integra is really closing, so closing the window no longer just hides it.</summary>
    public static bool IsExiting { get; private set; }

    private static App? _current;
    private static readonly StartupActivationQueue<AppActivationArguments> PendingActivations = new();
    private TrayIcon? _tray;
    private Notifications? _notifications;

    public App()
    {
        StartupDiagnostics.Write("Constructing WinUI App.");
        _current = this;
        UnhandledException += (_, args) =>
            StartupDiagnostics.RecordException("Unhandled WinUI exception", args.Exception);
        InitializeComponent();
        // Otherwise high contrast paints a box behind every text. Integra's texts use Windows' own pairs of colors
        // (HighContrastTests). WinUI ignores this when it is written in App.xaml.
        HighContrastAdjustment = ApplicationHighContrastAdjustment.None;
        StartupDiagnostics.Write("WinUI App constructed.");
    }

    protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
        StartupDiagnostics.Write("OnLaunched entered; creating main window.");
        var window = new MainWindow();
        MainWindow = window;
        StartupDiagnostics.Write("Main window created.");
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);

        var icon = Path.Combine(AppPaths.AssetsDir, "integra.ico");
        _tray = new TrayIcon(hwnd, icon, AppInfo.Name);
        _tray.Clicked += (_, _) => ShowWindow();
        _tray.MenuItems = TrayMenu;
        Suite.AttentionChanged += (_, _) => UpdateTrayTip();

        if (Suite.Settings.StartupDefaultJustApplied)
        {
            // A missing exe (a build folder) or a locked registry leaves the setting on for the Settings page to retry.
            try { StartupService.Apply(true, true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { }
        }

        _notifications = new Notifications(Suite, window.DispatcherQueue);
        _notifications.Invoked += Act;

        var activation = AppInstance.GetCurrent().GetActivatedEventArgs();
        var startArgs = Environment.GetCommandLineArgs();
        if (activation.Kind == ExtendedActivationKind.AppNotification &&
            activation.Data is AppNotificationActivatedEventArgs clicked &&
            Notifications.Parse(clicked.Arguments) is { } choice)
        {
            ShowWindow();
            Act(choice.Action, choice.AppId);
        }
        else if (AppLaunchArguments.RequestsUpdates(string.Join(" ", startArgs)))
        {
            // Apps such as Arca can send users straight to Integra's built-in update center.
            window.ShowUpdates();
        }
        else if (startArgs.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase)) &&
                 SelfUpdateTiming.ReopenOnUpdates(Suite.Settings.Current.ReopenOnUpdatesNoteUtc, DateTimeOffset.UtcNow))
        {
            // The installer's restart after an update the person started: back on the Updates page.
            Suite.Settings.Update(s => s.ReopenOnUpdatesNoteUtc = null);
            StartupDiagnostics.Write("Started after an update you chose; opening the Updates page.");
            window.ShowUpdates();
        }
        else if (startArgs.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase)))
        {
            // Windows sign-in and the installer after a quiet update: stay out of the way.
            if (Suite.Settings.Current.KeepRunningInTray) window.StartHidden();
            else
            {
                window.Activate();
                ShowWindowNative(hwnd, 6); // SW_MINIMIZE
            }
        }
        else
        {
            window.Activate();
        }

        // The main window, tray icon, notifications, and activation handlers are now initialized.
        Program.MarkReady();
        StartupDiagnostics.Write("Main window launch handling completed; readiness announced.");

        // Drain forwarded starts only after the window, dispatcher, tray, and notification handlers are ready.
        // MarkReadyAndDrain is atomic with TryQueue, so a concurrent activation is either in this batch or
        // observes the ready state and is dispatched directly. Nothing can fall into the gap between them.
        PendingActivations.MarkReadyAndProcess(
            pending =>
            {
                if (!IsExiting) ProcessActivation(this, pending);
            },
            (pending, exception) =>
                StartupDiagnostics.RecordException($"A queued startup activation failed. Kind={pending.Kind}.", exception));
    }

    /// <summary>Another start of Integra.exe was handed to this copy. Arrives on a background thread.</summary>
    public static void OnActivatedByAnotherStart(AppActivationArguments activation)
    {
        if (PendingActivations.TryQueue(activation))
        {
            StartupDiagnostics.Write($"Activation received during startup; queued until the main window is ready. Kind={activation.Kind}.");
            return;
        }

        var app = _current;
        var window = MainWindow;
        if (app is null || window is null)
        {
            // The queue is marked ready only after both are initialized. Keep this defensive fallback
            // rather than silently dropping an activation if startup invariants ever change.
            StartupDiagnostics.Write($"Activation could not be dispatched because the application shell is unavailable. Kind={activation.Kind}.");
            return;
        }

        StartupDiagnostics.Write($"Activation received by running instance. Kind={activation.Kind}.");
        DispatcherActivationDispatch.TryEnqueue(
            callback => window.DispatcherQueue.TryEnqueue(() => callback()),
            () => ProcessActivation(app, activation),
            (message, exception) =>
            {
                if (exception is null) StartupDiagnostics.Write(message);
                else StartupDiagnostics.RecordException(message, exception);
            });
    }

    /// <summary>Processes a forwarded activation on the UI thread after the shell is initialized.</summary>
    private static void ProcessActivation(App app, AppActivationArguments activation)
    {
        switch (activation.Kind)
        {
            case ExtendedActivationKind.AppNotification when activation.Data is AppNotificationActivatedEventArgs clicked:
                app.ShowWindow();
                if (Notifications.Parse(clicked.Arguments) is { } choice) app.Act(choice.Action, choice.AppId);
                break;
            case ExtendedActivationKind.Launch when activation.Data is ILaunchActivatedEventArgs launch &&
                                                      HasSwitch(launch.Arguments, "--quit"):
                app.ExitIntegra();
                break;
            case ExtendedActivationKind.Launch when activation.Data is ILaunchActivatedEventArgs launch &&
                                                      AppLaunchArguments.RequestsUpdates(launch.Arguments):
                MainWindow?.ShowUpdates();
                break;
            case ExtendedActivationKind.Launch when activation.Data is ILaunchActivatedEventArgs launch &&
                                                      HasSwitch(launch.Arguments, "--minimized"):
                break; // a sign-in start while already running changes nothing
            default:
                app.ShowWindow();
                break;
        }
    }

    private static bool HasSwitch(string? arguments, string name) =>
        (arguments ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Any(a => a.Trim('"').Equals(name, StringComparison.OrdinalIgnoreCase));

    public void ShowWindow() => MainWindow?.ShowAndFocus();

    private IReadOnlyList<TrayMenuItem> TrayMenu()
    {
        var updates = Suite.UpdatableByIntegra.Count;
        var repairs = Suite.NeedingRepair;
        var items = new List<TrayMenuItem> { new("Open Integra", ShowWindow) };
        items.Add(new TrayMenuItem("", null));
        items.Add(new TrayMenuItem(Suite.IsChecking ? "Checking for updates…" : "Check for updates now",
            () => _ = Suite.CheckEverythingNowAsync(), Enabled: !Suite.IsChecking));
        items.Add(new TrayMenuItem(updates switch { 0 => "No updates waiting", 1 => "Install 1 update", _ => $"Install {updates} updates" },
            () => _ = Suite.UpdateAllAsync(), Enabled: updates > 0));
        foreach (var item in repairs)
            items.Add(new TrayMenuItem($"Repair {item.Name}", () => _ = Suite.RepairAsync(item)));
        items.Add(new TrayMenuItem("", null));
        items.Add(new TrayMenuItem("Exit Integra", ExitIntegra));
        return items;
    }

    private void UpdateTrayTip()
    {
        if (_tray is null) return;
        var updates = Suite.Updatable.Count;
        var repairs = Suite.NeedingRepair.Count;
        var parts = new List<string>();
        if (updates > 0) parts.Add(updates == 1 ? "1 update" : $"{updates} updates");
        if (repairs > 0) parts.Add(repairs == 1 ? "1 app needs repair" : $"{repairs} apps need repair");
        if (Suite.HasCheckMessage) parts.Add("can't check for updates");
        var tip = parts.Count == 0 ? AppInfo.Name : $"{AppInfo.Name}: {string.Join(", ", parts)}";
        if (tip != _tray.ToolTip) _tray.ToolTip = tip;
    }

    /// <summary>Carries out what a notification's button (or a click on it) asked for.</summary>
    private void Act(string action, string appId)
    {
        var item = appId.Length > 0 ? Suite.Find(appId) : null;
        switch (action)
        {
            case "update" when item is not null:
                ShowWindow();
                _ = Suite.InstallOrUpdateAsync(item);
                break;
            case "updateall":
                ShowWindow();
                _ = Suite.UpdateAllAsync();
                break;
            case "repair" when item is not null:
                _ = Suite.RepairAsync(item);
                break;
            default:
                ShowWindow();
                break;
        }
    }

    /// <summary>Removes the tray icon and closes Integra for real. Also used before a self-update installs.</summary>
    public void ExitIntegra()
    {
        IsExiting = true;
        _notifications?.Dispose();
        _tray?.Dispose();
        _tray = null;
        MainWindow?.Close();
        JsonFile.Flush(); // an install or setting still waiting to be saved
        Exit();
    }

    public static void Quit() => _current?.ExitIntegra();

    [DllImport("user32.dll", EntryPoint = "ShowWindow")]
    private static extern bool ShowWindowNative(IntPtr windowHandle, int command);
}
