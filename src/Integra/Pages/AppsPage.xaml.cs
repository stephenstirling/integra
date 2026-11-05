using Integra.Models;
using Integra.Services;
using Integra.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Integra.Pages;

public sealed partial class AppsPage : Page
{
    public SuiteManager Suite => App.Suite;

    public AppsPage()
    {
        InitializeComponent();
    }

    private void Page_Loaded(object sender, RoutedEventArgs e)
    {
        SelectFirst();
        // The catalog loads just after the window opens, so the list can still be empty here.
        Suite.Apps.CollectionChanged += (_, _) => SelectFirst();
    }

    private void SelectFirst()
    {
        if (AppList.SelectedItem is null && Suite.Apps.Count > 0)
            AppList.SelectedIndex = 0;
    }

    private static AppItem? ItemOf(object sender) => (sender as FrameworkElement)?.DataContext as AppItem;

    private async void ListAction_Click(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { } item)
        {
            AppList.SelectedItem = item;
            if (!await ConfirmFirstThirdPartyInstallAsync(item)) return;
            await Suite.PerformListActionAsync(item);
        }
    }

    /// <summary>A third-party app is installed only after the person has read who made it and where it comes from.</summary>
    private async Task<bool> ConfirmFirstThirdPartyInstallAsync(AppItem item)
    {
        if (!item.IsThirdParty || item.Record is not null || item.Entry.IsWebOnly) return true;

        var size = InstallerService.PickAsset(item.Latest ?? new ReleaseInfo(), item.Entry.PreferExtension)?.Size ?? 0;
        var sizeText = size > 0 ? $"The download is about {size / 1_000_000} MB. " : "";
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = $"Install {item.Name}? It is a third-party app",
            Content = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 460,
                Text = item.ThirdPartyNotice + "\n\n" + sizeText + "Only install software you trust.",
            },
            PrimaryButtonText = "Install",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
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

        // Ticking an app that needs another (Vencord needs Discord) ticks the other one too, when it isn't installed.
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
        if (!await ConfirmFirstThirdPartyInstallAsync(item)) return;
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
