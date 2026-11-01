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
