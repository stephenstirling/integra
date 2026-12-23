using System.Runtime.InteropServices;
using Integra.Services;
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
    private static readonly ReadinessSignal Readiness = new();

    public static void MarkReady() => Readiness.MarkReady();

    [DllImport("Microsoft.ui.xaml.dll")]
    private static extern void XamlCheckProcessRequirements();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool AllowSetForegroundWindow(uint processId);

    [STAThread]
    private static int Main(string[] args)
    {
        StartupDiagnostics.Initialize();
        try
        {
            StartupDiagnostics.Write("Initializing WinRT.");
            WinRT.ComWrappersSupport.InitializeComWrappers();

            // Run by the uninstaller; must not register as the running copy or reach the one it is closing.
            if (args.Any(a => a.Equals("--uninstall-cleanup", StringComparison.OrdinalIgnoreCase)))
                return Shell.UninstallCleanup.Run();

            StartupDiagnostics.Write("Registering single-instance application key.");
            var instance = AppInstance.FindOrRegisterForKey(InstanceKey);
            // "--quit" with nothing running has nothing to close; it must not start Integra.
            if (instance.IsCurrent && args.Any(a => a.Equals("--quit", StringComparison.OrdinalIgnoreCase))) return 0;
            if (!instance.IsCurrent)
            {
                StartupDiagnostics.Write("A previous Integra instance exists; forwarding activation.");
                // This copy was started by a click, so Windows lets it come to the front; the running copy may not,
                // unless it is given that right. Without it, its window opens behind the others.
                if (!AllowSetForegroundWindow(instance.ProcessId))
                    StartupDiagnostics.Write($"Couldn't pass the right to come to the front to PID {instance.ProcessId} (error {Marshal.GetLastWin32Error()}).");
                var activation = AppInstance.GetCurrent().GetActivatedEventArgs();
                // Redirect on a worker thread; waiting on the STA thread can deadlock.
                Task.Run(() => instance.RedirectActivationToAsync(activation).AsTask()).Wait();
                StartupDiagnostics.Write("Activation forwarded to the running Integra instance.");
                return 0;
            }

            // A quit request arriving as a redirected start ("Integra.exe --quit" from the installer) is answered in App.
            instance.Activated += (_, activation) => App.OnActivatedByAnotherStart(activation);

            StartupDiagnostics.Write("Checking XAML process requirements.");
            XamlCheckProcessRequirements();
            Readiness.Start();
            StartupDiagnostics.Write("Starting WinUI application.");
            Application.Start(_parameters =>
            {
                var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
                SynchronizationContext.SetSynchronizationContext(context);
                _ = new App();
            });
            StartupDiagnostics.Write("WinUI application loop exited.");
            return 0;
        }
        catch (Exception ex)
        {
            StartupDiagnostics.RecordException("Fatal entry-point startup failure", ex);
            return 1;
        }
    }
}
