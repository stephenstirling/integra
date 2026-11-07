using Integra.Models;
using Integra.Services;
using Integra.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace Integra.Pages;

public sealed partial class AppsPage : Page
{
    public SuiteManager Suite => App.Suite;
    private bool _observingApps;

    public AppsPage()
    {
        InitializeComponent();
    }

    private void Page_Loaded(object sender, RoutedEventArgs e)
    {
        if (!_observingApps)
        {
            Suite.Apps.CollectionChanged += Apps_CollectionChanged;
            _observingApps = true;
        }
        SelectFirst();
    }

    private void Page_Unloaded(object sender, RoutedEventArgs e)
    {
        if (!_observingApps) return;
        Suite.Apps.CollectionChanged -= Apps_CollectionChanged;
        _observingApps = false;
    }

    private void Apps_CollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        => SelectFirst();

    private void SelectFirst()
    {
        if (AppList.SelectedItem is null && Suite.Apps.Count > 0)
            AppList.SelectedIndex = 0;
    }

    private void AppList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        foreach (var oldItem in e.RemovedItems.OfType<AppItem>())
            oldItem.SetSelected(false);
        foreach (var newItem in e.AddedItems.OfType<AppItem>())
            newItem.SetSelected(true);
    }

    private static AppItem? ItemOf(object sender) => (sender as FrameworkElement)?.DataContext as AppItem;

    private async void ListAction_Click(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { } item)
        {
            AppList.SelectedItem = item;
            await Suite.PerformListActionAsync(item);
        }
    }

    private void CopyPath_Click(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is not { CanCopyPath: true } item) return;

        var package = new DataPackage();
        package.SetText(item.PathText);
        Clipboard.SetContent(package);
        Clipboard.Flush();
    }

    /// <summary>Pick several apps and install them one after another with no setup windows where the app allows it.</summary>
    private async void InstallSeveral_Click(object sender, RoutedEventArgs e)
    {
        var candidates = Suite.Apps.Where(a => !a.IsBusy && (a.Record is null ? !a.Entry.IsWebOnly && a.Check != CheckState.NoRelease : a.UpdateAvailable)).ToList();
        if (candidates.Count == 0)
        {
            await new ContentDialog { XamlRoot = XamlRoot, Title = "Nothing to install", Content = "Every app is installed and up to date, or has no release yet.", CloseButtonText = "OK" }.ShowAsync();
            return;
        }

        var boxes = new List<(AppItem Item, CheckBox Box)>();
        var panel = new StackPanel { Spacing = 4 };
        var all = new CheckBox { Content = "Select all", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
        panel.Children.Add(all);
        foreach (var item in candidates)
        {
            var label = item.Name
                + (item.Record is not null ? " (update)" : "")
                + (item.IsThirdParty ? " · third party" : "")
                + (item.InstallsSilently ? "" : " · opens its own setup window");
            var box = new CheckBox { Content = label };
            boxes.Add((item, box));
            panel.Children.Add(box);
        }
        var syncing = false;
        all.Click += (_, _) => { syncing = true; foreach (var b in boxes) b.Box.IsChecked = all.IsChecked; syncing = false; };
        foreach (var b in boxes) b.Box.Click += (_, _) => { if (!syncing) all.IsChecked = boxes.All(x => x.Box.IsChecked == true) ? true : boxes.Any(x => x.Box.IsChecked == true) ? null : false; };

        // Ticking an app that needs another (Discord for Vencord) ticks the other one too, when it isn't installed.
        foreach (var (item, box) in boxes)
        {
            if (item.Entry.Tool is not { RequiresApp.Length: > 0 } tool) continue;
            var needed = boxes.FirstOrDefault(b => b.Item.Id == tool.RequiresApp);
            if (needed.Box is null) continue;
            box.Content += $" · installs {needed.Item.Name} first";
            box.Click += (_, _) => { if (box.IsChecked == true) needed.Box.IsChecked = true; };
            needed.Box.Click += (_, _) => { if (needed.Box.IsChecked != true) box.IsChecked = false; };
        }

        var note = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 12, 0, 0),
            Text = "Apps install one after another without setup windows where the app allows it. Windows may still ask permission for some. "
                 + "Third-party apps are made by other people, not by Stephen Stirling; Integra installs them from winget or the maker's own release and doesn't vouch for them. Only select software you trust.",
        };
        panel.Children.Add(note);

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Install several apps",
            Content = new ScrollViewer { Content = panel, MaxHeight = 420 },
            PrimaryButtonText = "Install selected",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        var chosen = boxes.Where(b => b.Box.IsChecked == true).Select(b => b.Item).ToList();
        if (chosen.Count > 0) await Suite.InstallManyAsync(chosen);
    }

    private void SetDefault_Click(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is not { } item) return;
        try { InstallerService.OpenDefaultApps(item.Entry); item.ActionError = null; }
        catch { item.ActionError = "Couldn't open Windows Settings."; }
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { } item) Suite.Open(item);
    }

    private async void Primary_Click(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is not { } item) return;
        await Suite.InstallOrUpdateAsync(item);
    }

    private async void Uninstall_Click(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is not { } item) return;

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = $"Uninstall {item.Name}?",
            Content = "The app is removed. Its photos, documents and settings are not touched.",
            PrimaryButtonText = "Uninstall",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            await Suite.UninstallAsync(item);
    }
}
