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
        InitializeComponent();

        Title = AppInfo.Name;
        SystemBackdrop = new MicaBackdrop();
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1180, 760));

        var icoPath = Path.Combine(AppPaths.AssetsDir, "integra.ico");
        if (File.Exists(icoPath)) AppWindow.SetIcon(icoPath);

        var png = AppPaths.ResolveAsset("Assets/Apps/integra-48.png");
        if (File.Exists(png)) HeaderIcon.Source = new BitmapImage(new Uri(png));

        // Theme: follow the system until the person picks Light or Dark.
        App.Suite.Settings.Changed += (_, _) => ApplyTheme();
        RootGrid.ActualThemeChanged += (_, _) => SyncToggle();
        ApplyTheme();

        // "Updates" shows how many apps have a newer release.
        App.Suite.Updatable.CollectionChanged += (_, _) => UpdateBadge();

        Nav.SelectedItem = AppsItem;
        ContentFrame.Navigate(typeof(AppsPage));

        // Load the catalog and check GitHub (if due) after the window is up.
        _ = StartAsync();
    }

    private async Task StartAsync()
    {
        try { await App.Suite.InitializeAsync(DispatcherQueue); }
        catch { /* the pages show per-app problems; a start-up failure must not close the window */ }

        await CheckSelfUpdateAsync();

        // Integra is often left running in the tray, so look again every few hours.
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromHours(6);
        timer.Tick += async (_, _) => { if (!_selfUpdating) await CheckSelfUpdateAsync(); };
        timer.Start();
    }

    private bool _selfUpdating;

    /// <summary>A copy run from a build folder (bin\x64\...) is a developer build; the installer would overwrite the build output.</summary>
    private static bool RunsFromBuildFolder() =>
        AppContext.BaseDirectory.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase);

    /// <summary>Independent of the app-catalog checks: a GitHub outage must never block startup.</summary>
    private async Task CheckSelfUpdateAsync()
    {
        try
        {
            _availableSelfUpdate = await _selfUpdate.CheckAsync();
            if (_availableSelfUpdate is null) return;

            if (App.Suite.Settings.Current.AutoUpdateIntegra && !RunsFromBuildFolder())
            {
                SelfUpdateInfoBar.Severity = InfoBarSeverity.Informational;
                SelfUpdateInfoBar.Title = $"Updating Integra to {_availableSelfUpdate.Release.Version}";
                SelfUpdateInfoBar.ActionButton = null;
                SelfUpdateInfoBar.IsOpen = true;
                await ApplySelfUpdateAsync();
                return;
            }

            SelfUpdateInfoBar.Severity = InfoBarSeverity.Informational;
            SelfUpdateInfoBar.Title = $"Integra {_availableSelfUpdate.Release.Version} is available";
            SelfUpdateInfoBar.Message = $"You're running {AppInfo.Version}. Download and verify the official GitHub installer, then install it.";
            var button = new Button { Content = "Download and install" };
            button.Click += SelfUpdate_Click;
            SelfUpdateInfoBar.ActionButton = button;
            SelfUpdateInfoBar.IsOpen = true;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Integra self-update check failed: {ex.Message}");
        }
    }

    private async void SelfUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button button) button.IsEnabled = false;
        await ApplySelfUpdateAsync();
    }

    private async Task ApplySelfUpdateAsync()
    {
        if (_availableSelfUpdate is null || _selfUpdating) return;
        _selfUpdating = true;

        try
        {
            SelfUpdateInfoBar.Message = "Downloading and verifying the installer…";
            var progress = new Progress<double>(value =>
                SelfUpdateInfoBar.Message = $"Downloading Integra {_availableSelfUpdate.Release.Version}: {value:P0}");
            var installer = await _selfUpdate.DownloadInstallerAsync(_availableSelfUpdate, progress);
            SelfUpdateInfoBar.Message = "Verified. Starting the Integra installer…";

            Process.Start(new ProcessStartInfo
            {
                FileName = installer,
                Arguments = $"/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP- /DIR=\"{AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar)}\"",
                UseShellExecute = true,
            });

            // Install into the directory this copy is running from, whether it came from the installer or the portable ZIP. Exit first to avoid locked binaries.
            Close();
            Application.Current.Exit();
        }
        catch (Exception ex)
        {
            SelfUpdateInfoBar.Severity = InfoBarSeverity.Error;
            SelfUpdateInfoBar.Title = "Integra couldn't update";
            SelfUpdateInfoBar.Message = ex is UserFacingException ? ex.Message : "The installer couldn't be started. Integra is still running.";
            SelfUpdateInfoBar.ActionButton = null;
            SelfUpdateInfoBar.IsOpen = true;
            _selfUpdating = false;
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
        RootGrid.RequestedTheme = theme;
        SyncToggle();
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
