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
        MainWindow = new MainWindow();
        MainWindow.Activate();
    }
}
