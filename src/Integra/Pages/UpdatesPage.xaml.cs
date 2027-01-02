using Integra.Services;
using Integra.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;

namespace Integra.Pages;

public sealed partial class UpdatesPage : Page
{
    public SuiteManager Suite => App.Suite;
    public ImageSource? IntegraIcon { get; } = Integra.Shell.SharpIcon.FromFile(AppPaths.ResolveAsset("Assets/Apps/integra.png"), 48);

    public UpdatesPage()
    {
        InitializeComponent();
        _ = new RunningWatch(this, Suite);
        // A look only: it installs nothing, and the regular check keeps its own time.
        Loaded += async (_, _) => await Suite.LookForUpdatesAsync();
    }

    /// <summary>The wheel over the header, or anywhere the scroll area didn't take it, scrolls the page.</summary>
    private void Page_PointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        var delta = e.GetCurrentPoint(PageScroller).Properties.MouseWheelDelta;
        PageScroller.ChangeView(null, PageScroller.VerticalOffset - delta, null);
        e.Handled = true;
    }

    private async void CheckNow_Click(object sender, RoutedEventArgs e) => await Suite.CheckEverythingNowAsync();

    private async void UpdateIntegra_Click(object sender, RoutedEventArgs e) => await Suite.InstallSelfUpdateAsync();

    private void ShowMoreActivity_Click(object sender, RoutedEventArgs e) => Suite.ShowMoreActivity();

    private async void UpdateAll_Click(object sender, RoutedEventArgs e) => await Suite.UpdateAllAsync();

    /// <summary>The only way Integra runs anything as administrator: the person clicks this button.</summary>
    private async void UpdateAllUsers_Click(object sender, RoutedEventArgs e) => await Suite.UpdateAllUsersAppsAsync();

    private void ClearActivity_Click(object sender, RoutedEventArgs e) => Suite.ClearActivity();

    private async void ReleaseNow_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is AppItem item) await Suite.ReleaseNowAsync(item);
    }

    private async void Update_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not AppItem item) return;
        if (item.CanRestartToFinish) await RestartPrompt.RestartIfConfirmedAsync(XamlRoot, Suite, item);
        else if (item.UpdateReady || item.UpdatesItselfSoon) Suite.Open(item);
        else await ClosePrompt.UpdateAsync(XamlRoot, Suite, item);
    }

    private void Defer_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is AppItem item)
            Suite.DeferUpdate(item);
    }

    private void Skip_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is AppItem item)
            Suite.SkipUpdate(item);
    }

    private void Keep_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is AppItem item)
            Suite.SetKept(item, keep: true);
    }

    private async void Rollback_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: VersionHistoryItem history } || !history.CanRollback) return;

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = $"Roll back {history.Name} to v{history.Version.Version}?",
            Content = "Integra will switch to the retained version after checking its publisher signature. Your app data and settings are not changed.",
            PrimaryButtonText = "Roll back",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            await Suite.RollbackAsync(history);
    }

    private void Restore_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is AppItem item)
            Suite.RestoreUpdate(item);
    }

    private void CopyDiagnostics_Click(object sender, RoutedEventArgs e)
    {
        var package = new DataPackage();
        package.SetText(Suite.CreateDiagnosticReport());
        Clipboard.SetContent(package);
        Clipboard.Flush();
    }
}
