using System.Runtime.InteropServices;
using Integra.ViewModels;
using Microsoft.UI.Xaml;

namespace Integra;

public partial class App : Application
{
    /// <summary>The shared app list and settings. Created on first use, which happens on the UI thread.</summary>
    public static SuiteManager Suite { get; } = new();

    public static MainWindow? MainWindow { get; private set; }

    public App()
    {
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var window = new MainWindow();
        MainWindow = window;
        window.Activate();

        // Supplied by the Windows logon shortcut and by the installer after a silent update; normal launches remain visible.
        if (Environment.GetCommandLineArgs().Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase)))
            ShowWindow(WinRT.Interop.WindowNative.GetWindowHandle(window), 6); // SW_MINIMIZE
    }

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr windowHandle, int command);
}
