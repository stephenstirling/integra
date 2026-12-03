using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace Integra;

/// <summary>
/// Custom entry point so only one copy of Integra runs: it lives on in the notification area, so starting it again
/// (Start menu, a notification, the installer) hands over to the running copy instead of opening a second one.
/// </summary>
public static class Program
{
    private const string InstanceKey = "Integra.Main";

    [DllImport("Microsoft.ui.xaml.dll")]
    private static extern void XamlCheckProcessRequirements();

    [STAThread]
    private static int Main(string[] args)
    {
        WinRT.ComWrappersSupport.InitializeComWrappers();

        // Run by the uninstaller; must not register as the running copy or reach the one it is closing.
        if (args.Any(a => a.Equals("--uninstall-cleanup", StringComparison.OrdinalIgnoreCase)))
            return Shell.UninstallCleanup.Run();

        var instance = AppInstance.FindOrRegisterForKey(InstanceKey);
        // "--quit" with nothing running has nothing to close; it must not start Integra.
        if (instance.IsCurrent && args.Any(a => a.Equals("--quit", StringComparison.OrdinalIgnoreCase))) return 0;
        if (!instance.IsCurrent)
        {
            var activation = AppInstance.GetCurrent().GetActivatedEventArgs();
            // Redirect on a worker thread; waiting on the STA thread can deadlock.
            Task.Run(() => instance.RedirectActivationToAsync(activation).AsTask()).Wait();
            return 0;
        }

        // A quit request arriving as a redirected start ("Integra.exe --quit" from the installer) is answered in App.
        instance.Activated += (_, activation) => App.OnActivatedByAnotherStart(activation);

        XamlCheckProcessRequirements();
        Application.Start(_parameters =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            _ = new App();
        });
        return 0;
    }
}
