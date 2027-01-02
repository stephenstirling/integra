using Integra.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Integra.Pages;

/// <summary>
/// Install or update after a click. A running app is only closed when the person agrees here, and never by force. A
/// background app such as Porta closes and comes back without a question.
/// </summary>
internal static class ClosePrompt
{
    public static async Task UpdateAsync(XamlRoot root, SuiteManager suite, AppItem item)
    {
        if (item.IsBusy) return;
        if (!await suite.MustAskToCloseAsync(item))
        {
            await suite.InstallOrUpdateAsync(item);
            if (!item.BlockedByRunning) return; // it wasn't opened meanwhile
        }

        if (!item.StayedOpen && !await AskAsync(root, $"Close {item.Name} and update it?",
                "Integra asks it to close, updates it, then opens it again. Save your work first.", AppItem.CloseAndUpdate, "Not now")) return;
        while (true)
        {
            await suite.InstallOrUpdateAsync(item, close: true);
            if (!item.BlockedByRunning) return;
            if (!await AskAsync(root, $"{item.Name} is still open",
                    "It may be asking you to save, or running by the clock. Close it there (right-click its icon, then Exit), then try again. Nothing was changed.",
                    "Try again", "Cancel")) return;
        }
    }

    private static async Task<bool> AskAsync(XamlRoot root, string title, string text, string yes, string no)
    {
        try
        {
            return await new ContentDialog
            {
                XamlRoot = root,
                Title = title,
                Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
                PrimaryButtonText = yes,
                CloseButtonText = no,
                DefaultButton = ContentDialogButton.Primary,
            }.ShowAsync() == ContentDialogResult.Primary;
        }
        catch (System.Runtime.InteropServices.COMException) { return false; } // another question is open already: this one counts as "no"
    }
}

/// <summary>While a page shows, notes every few seconds which apps with an update are open, so the button says what it will do.</summary>
internal sealed class RunningWatch
{
    public RunningWatch(FrameworkElement page, SuiteManager suite)
    {
        var timer = page.DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(4);
        timer.Tick += async (_, _) => { if (App.MainWindow?.AppWindow.IsVisible == true) await suite.RefreshRunningAsync(); };
        page.Loaded += (_, _) => { timer.Start(); _ = suite.RefreshRunningAsync(); };
        page.Unloaded += (_, _) => timer.Stop();
        if (page.IsLoaded) { timer.Start(); _ = suite.RefreshRunningAsync(); }
    }
}
