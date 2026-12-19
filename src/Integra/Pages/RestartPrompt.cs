using Integra.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Integra.Pages;

/// <summary>Asks before Integra closes a running app to finish the update it downloaded itself (Discord's "Update Ready!").</summary>
internal static class RestartPrompt
{
    public static async Task RestartIfConfirmedAsync(XamlRoot root, SuiteManager suite, AppItem item)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = $"Restart {item.Name}?",
            Content = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Text = $"{item.Name} has downloaded v{item.StagedVersion} and finishes installing it when it starts again. " +
                       $"Integra asks {item.Name} to close, the way its window's close button does, then opens it again. " +
                       $"If {item.Name} only hides in the notification area, quit it from there and Integra opens it once it has closed. " +
                       $"Anything you haven't sent or saved in {item.Name} may be lost.",
            },
            PrimaryButtonText = $"Restart {item.Name}",
            CloseButtonText = "Not now",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary) await suite.RestartToFinishUpdateAsync(item);
    }
}
