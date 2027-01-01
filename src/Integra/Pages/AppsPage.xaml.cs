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
    private RunningWatch? _running;

    public AppsPage()
    {
        InitializeComponent();
    }

    private void AppWorkspaceGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // Keep the catalog usable without letting it consume the detail panel on compact windows.
        var width = e.NewSize.Width;
        AppListColumn.Width = new GridLength(width < 900 ? 310 : width < 1180 ? 370 : 410);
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
        RefreshVisibleApps(); // TextChanged only refreshes for typed text
        args.Handled = true;
    }

    private void SearchBox_SizeChanged(object sender, SizeChangedEventArgs e) => ShowSearchKeys();

    /// <summary>"Ctrl+F" shows faintly in the empty box, when there is room beside "Search apps…".</summary>
    private void ShowSearchKeys() =>
        SearchKeys.Visibility = string.IsNullOrEmpty(SearchBox.Text) && SearchBox.ActualWidth >= 180 ? Visibility.Visible : Visibility.Collapsed;

    private void Page_Loaded(object sender, RoutedEventArgs e)
    {
        if (!_observingApps)
        {
            Suite.Apps.CollectionChanged += Apps_CollectionChanged;
            _observingApps = true;
        }
        SyncItemSubscriptions();
        RefreshVisibleApps();
        _running ??= new RunningWatch(this, Suite);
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
        ShowSearchKeys();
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
        // Every app, not only the one just left: a choice made before the page was last closed would stay marked too.
        foreach (var item in Suite.Apps) item.SetSelected(item == AppList.SelectedItem);
    }

    private void MoreActions_Opening(object sender, object e)
    {
        if (sender is MenuFlyout { Target: { } more } menu && Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(more) is Integra.Shell.ButtonRow row) row.FillMenu(menu);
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
            if (item.CanRestartToFinish) await RestartPrompt.RestartIfConfirmedAsync(XamlRoot, Suite, item);
            else if (item.UpdateAvailable) await ClosePrompt.UpdateAsync(XamlRoot, Suite, item);
            else await Suite.PerformListActionAsync(item);
        }
    }

    private void CopyPath_Click(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is not { HasPath: true } item) return;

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
            Content = new ScrollViewer   // room for the scroll bar; the background lets the wheel work over empty space too
            {
                Content = panel, MaxHeight = 420, Padding = new Thickness(0, 0, 16, 0),
                Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent),
            },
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
        if (item.CanRestartToFinish) await RestartPrompt.RestartIfConfirmedAsync(XamlRoot, Suite, item);
        else if (item.UpdateReady || item.UpdatesItselfSoon) Suite.Open(item);
        else if (item.Record is { Kind: InstallKind.Tool } && !item.UpdateAvailable) await Suite.RepairAsync(item);
        else await ClosePrompt.UpdateAsync(XamlRoot, Suite, item);
    }

    private void Keep_Click(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { } item) Suite.SetKept(item, !item.IsKept);
    }

    private void AutoUpdate_Toggled(object sender, RoutedEventArgs e)
    {
        // The switch also fires when its binding shows the app's current state; only a change by the person is saved.
        if (sender is ToggleSwitch toggle && ItemOf(sender) is { } item && toggle.IsOn != item.AutoUpdateOn)
            Suite.SetThirdPartyAutoUpdate(item, toggle.IsOn);
    }

    private async void RepairInstallation_Click(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { } item)
            await Suite.RepairInstallationAsync(item);
    }

    /// <summary>Search winget's catalog and add a package to Integra's list as a third-party app.</summary>
    private async void AddFromWinget_Click(object sender, RoutedEventArgs e)
    {
        var query = new TextBox { PlaceholderText = "App name, for example 7-Zip or OBS", MinWidth = 380 };
        var searchButton = new Button { Content = "Search", Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
        var busy = new ProgressRing { IsActive = false, Width = 20, Height = 20 };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"] };
        var results = new ListView { SelectionMode = ListViewSelectionMode.Single, MaxHeight = 320, MinHeight = 60, Padding = new Thickness(0, 0, 16, 0) };
        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(query);
        Grid.SetColumn(searchButton, 1); row.Children.Add(searchButton);
        Grid.SetColumn(busy, 2); row.Children.Add(busy);
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Text = "Packages come from winget's community catalog, which checks each download against its published hash. " +
                   "Added apps are listed with the third-party apps; Integra installs, updates and removes them through winget, " +
                   "and never updates them by itself.",
        });
        panel.Children.Add(row);
        panel.Children.Add(status);
        panel.Children.Add(results);

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Add an app from winget",
            Content = panel,
            PrimaryButtonText = "Add",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false,
        };
        var hits = new List<Winget.SearchHit>();
        results.SelectionChanged += (_, _) => dialog.IsPrimaryButtonEnabled = results.SelectedIndex >= 0;

        async Task SearchAsync()
        {
            var text = query.Text.Trim();
            if (!Winget.IsValidQuery(text))
            {
                status.Text = "Type a name using letters, numbers and spaces.";
                return;
            }
            searchButton.IsEnabled = false;
            busy.IsActive = true;
            status.Text = "Searching winget…";
            results.Items.Clear();
            try
            {
                hits = (await Winget.SearchAsync(text, CancellationToken.None)).ToList();
                foreach (var h in hits)
                {
                    var already = Suite.Apps.Any(a => a.Entry.WingetId.Equals(h.Id, StringComparison.OrdinalIgnoreCase));
                    results.Items.Add(new TextBlock
                    {
                        Text = $"{h.Name}   ·   {h.Id}   ·   {h.Version}{(already ? "   (already listed)" : "")}",
                        TextWrapping = TextWrapping.Wrap,
                    });
                }
                status.Text = hits.Count == 0
                    ? (await Winget.IsAvailableAsync(CancellationToken.None)
                        ? "winget found nothing by that name. Try a shorter name."
                        : "winget isn't available on this PC. Install or update \"App Installer\" from the Microsoft Store.")
                    : $"{hits.Count} found. Pick one and click Add.";
            }
            catch (Exception ex)
            {
                status.Text = "winget couldn't search: " + ex.Message;
            }
            finally
            {
                searchButton.IsEnabled = true;
                busy.IsActive = false;
            }
        }
        searchButton.Click += async (_, _) => await SearchAsync();
        query.KeyDown += async (_, args) =>
        {
            if (args.Key != Windows.System.VirtualKey.Enter) return;
            args.Handled = true;
            await SearchAsync();
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary || results.SelectedIndex < 0) return;
        try
        {
            var added = await Suite.AddWingetAppAsync(hits[results.SelectedIndex]);
            AppList.SelectedItem = added;
        }
        catch (Exception ex)
        {
            await new ContentDialog { XamlRoot = XamlRoot, Title = "Couldn't add the app", Content = ex.Message, CloseButtonText = "OK" }.ShowAsync();
        }
    }

    private async void RemoveFromList_Click(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is not { } item) return;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = $"Remove {item.Name} from Integra's list?",
            Content = item.Record is null
                ? "You can add it again from winget at any time."
                : $"{item.Name} stays installed; Integra just stops showing and updating it. To remove the app itself, click Uninstall first.",
            PrimaryButtonText = "Remove from list",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary) Suite.RemoveAddedApp(item);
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
