using Integra.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Integra.Pages;

public sealed partial class UpdatesPage : Page
{
    public SuiteManager Suite => App.Suite;

    public UpdatesPage()
    {
        InitializeComponent();
    }

    private async void CheckNow_Click(object sender, RoutedEventArgs e) => await Suite.CheckNowAsync();

    private async void RetryFailedChecks_Click(object sender, RoutedEventArgs e) => await Suite.RetryFailedChecksAsync();

    private async void UpdateAll_Click(object sender, RoutedEventArgs e) => await Suite.UpdateAllAsync();

    private async void Update_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is AppItem item)
            await Suite.InstallOrUpdateAsync(item);
    }
}
