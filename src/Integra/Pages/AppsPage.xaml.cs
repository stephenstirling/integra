using System.Collections.ObjectModel;
using System.ComponentModel;
using Integra.Models;
using Integra.Services;
using Integra.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;

namespace Integra.Pages;

public sealed partial class AppsPage : Page
{
    public SuiteManager Suite => App.Suite;
    public ObservableCollection<AppItem> VisibleApps { get; } = new();
    private readonly HashSet<AppItem> _observedItems = new();
    private bool _observingApps;
    private bool _refreshing;

    public AppsPage()
    {
        InitializeComponent();
    }

    private void AppWorkspaceGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // Keep the catalog usable without letting it consume the detail panel on compact windows.
        var width = e.NewSize.Width;
        AppListColumn.Width = new GridLength(width < 900 ? 300 : width < 1180 ? 360 : 400);
    }

    private void FocusSearch_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        SearchBox.Focus(FocusState.Keyboard);
        args.Handled = true;
    }

    private void ClearSearch_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (string.IsNullOrEmpty(SearchBox.Text)) return;
        SearchBox.Text = "";
        args.Handled = true;
    }

    private void Page_Loaded(object sender, RoutedEventArgs e)
    {
        if (!_observingApps)
        {
            Suite.Apps.CollectionChanged += Apps_CollectionChanged;
            _observingApps = true;
        }
        SyncItemSubscriptions();
        RefreshVisibleApps();
    }

    private void Page_Unloaded(object sender, RoutedEventArgs e)
    {
        if (!_observingApps) return;
        Suite.Apps.CollectionChanged -= Apps_CollectionChanged;
        _observingApps = false;
        foreach (var item in _observedItems)
            item.PropertyChanged -= AppItem_PropertyChanged;
        _observedItems.Clear();
    }

    private void Apps_CollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        SyncItemSubscriptions();
        RefreshVisibleApps();
    }

    private void SyncItemSubscriptions()
    {
        var current = Suite.Apps.ToHashSet();
        foreach (var removed in _observedItems.Except(current).ToList())
        {
            removed.PropertyChanged -= AppItem_PropertyChanged;
            _observedItems.Remove(removed);
        }
        foreach (var added in current.Except(_observedItems))
        {
            added.PropertyChanged += AppItem_PropertyChanged;
            _observedItems.Add(added);
        }
    }

    private void AppItem_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_refreshing || e.PropertyName is nameof(AppItem.SectionTitle) or nameof(AppItem.HasSectionTitle))
            return;
        RefreshVisibleApps();
    }

    private void SearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
            RefreshVisibleApps();
    }

    private void FilterBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded) RefreshVisibleApps();
    }

    private void RefreshVisibleApps()
    {
        if (_refreshing) return;
        _refreshing = true;
        try
        {
            var selectedId = (AppList.SelectedItem as AppItem)?.Id;
            var filter = (AppFilter)Math.Max(0, FilterBox.SelectedIndex);
            var query = SearchBox.Text ?? "";
            var matches = Suite.Apps.Where(item => AppCatalogFilter.Matches(
                query, filter, item.Name, item.Description, item.PublisherText,
                item.IsThirdParty, item.Record is not null, item.UpdateAvailable)).ToList();

            var firstSuite = matches.FirstOrDefault(a => !a.IsThirdParty);
            var firstThirdParty = matches.FirstOrDefault(a => a.IsThirdParty);
            foreach (var item in matches)
                item.SectionTitle = ReferenceEquals(item, firstSuite) && matches.Any(a => a.IsThirdParty)
                    ? "Stephen Stirling's apps"
                    : ReferenceEquals(item, firstThirdParty)
                        ? "Third-party apps (not made by Integra's author)"
                        : "";

            VisibleApps.Clear();
            foreach (var item in matches) VisibleApps.Add(item);

            ResultCount.Text = matches.Count == 1 ? "1 app" : $"{matches.Count} apps";
            EmptyResults.Visibility = matches.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            var selection = matches.FirstOrDefault(a => a.Id == selectedId) ?? matches.FirstOrDefault();
            AppList.SelectedItem = selection;
        }
        finally { _refreshing = false; }
    }

    private void AppList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        foreach (var oldItem in e.RemovedItems.OfType<AppItem>())
            oldItem.SetSelected(false);
        foreach (var newItem in e.AddedItems.OfType<AppItem>())
            newItem.SetSelected(true);
    }

    private static AppItem? ItemOf(object sender) => (sender as FrameworkElement)?.DataContext as AppItem;

    private void DismissError_Click(InfoBar sender, object args)
    {
        if (ItemOf(sender) is { } item) item.ActionError = null;
    }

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
        if (item.Record is { Kind: InstallKind.Tool } && !item.UpdateAvailable) await Suite.RepairAsync(item);
        else await Suite.InstallOrUpdateAsync(item);
    }

    private async void RepairInstallation_Click(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { } item)
            await Suite.RepairInstallationAsync(item);
    }

    private async void Uninstall_Click(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is not { } item) return;

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = item.IsDetected ? $"Manage {item.Name} in Windows?" : $"Uninstall {item.Name}?",
            Content = item.IsDetected
                ? "Integra didn't install this copy. Windows Settings will open so you can decide whether to remove it."
                : "Integra removes only the app files it installed. The app's photos, documents and settings are not touched.",
            PrimaryButtonText = item.IsDetected ? "Open Windows Settings" : "Uninstall",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            await Suite.UninstallAsync(item);
    }
}
