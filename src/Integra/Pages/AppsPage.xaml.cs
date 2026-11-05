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
        if (!item.IsThirdParty || item.Record is not null) return true;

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
