using System.Diagnostics;
using Integra.Models;
using Integra.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Integra.Pages;

public sealed partial class SettingsPage : Page
{
    private bool _loading;

    public SettingsPage()
    {
        InitializeComponent();
        foreach (var section in AllSections)
        {
            Sections.Items.Add(section.Tag);
            SectionBox.Items.Add(section.Tag);
        }
        Sections.SelectedIndex = 0;
        // A status line takes no room until it says something.
        foreach (var status in new[] { StartupStatus, TokenStatus, DiagnosticsStatus })
            status.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) => ShowSettings());
    }

    // ----- sections and search -----

    private const double NarrowBelow = 700;
    private IEnumerable<StackPanel> AllSections => SectionStack.Children.OfType<StackPanel>();

    private void Sections_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Sections.SelectedIndex < 0) return;
        SectionBox.SelectedIndex = Sections.SelectedIndex;
        if (SearchBox.Text.Length > 0) SearchBox.Text = ""; // shows the section through TextChanged
        ShowSettings();
        Scroller.ChangeView(null, 0, null, disableAnimation: true);
    }

    private void SectionBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SectionBox.SelectedIndex >= 0) Sections.SelectedIndex = SectionBox.SelectedIndex;
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => ShowSettings();

    private void SearchBox_KeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Escape || SearchBox.Text.Length == 0) return;
        SearchBox.Text = "";
        e.Handled = true;
    }

    private void Find_Invoked(Microsoft.UI.Xaml.Input.KeyboardAccelerator sender, Microsoft.UI.Xaml.Input.KeyboardAcceleratorInvokedEventArgs args)
    {
        SearchBox.Focus(FocusState.Keyboard);
        SearchBox.SelectAll();
        args.Handled = true;
    }

    /// <summary>The chosen section, or every setting that matches the search under its section's name.</summary>
    private void ShowSettings()
    {
        var query = SearchBox.Text.Trim();
        int found = 0, index = 0;
        foreach (var section in AllSections)
        {
            bool any = false;
            foreach (var child in section.Children.Skip(1))
            {
                bool show = child is not Integra.Shell.SettingLine line ? query.Length == 0 && child is TextBlock { Text.Length: > 0 }
                    : (query.Length == 0 || line.Matches(query, (string)section.Tag)) && (line != WindowHours || WindowSwitch.IsOn);
                child.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                if (show && query.Length > 0) { any = true; found++; }
            }
            section.Visibility = (query.Length > 0 ? any : index == Sections.SelectedIndex) ? Visibility.Visible : Visibility.Collapsed;
            index++;
        }
        SearchKeys.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        SearchSummary.Visibility = query.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (query.Length > 0) SearchSummary.Text = SettingsSearch.Summary(found, query);
    }

    private void Page_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        bool narrow = e.NewSize.Width < NarrowBelow;
        SideColumn.Width = new GridLength(narrow ? 0 : e.NewSize.Width < 900 ? 215 : 230);
        Sections.Visibility = SideLine.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        SectionBox.Visibility = narrow ? Visibility.Visible : Visibility.Collapsed;
    }

    // ----- the settings -----

    private void Page_Loaded(object sender, RoutedEventArgs e)
    {
        var s = App.Suite.Settings.Current;
        _loading = true;
        ThemeBox.SelectedIndex = (int)s.Theme;
        AccentBox.SelectedIndex = (int)s.AccentColor;
        AutoSwitch.IsOn = s.AutoUpdate;
        AutoSelfSwitch.IsOn = s.AutoUpdateIntegra;
        IntervalBox.SelectedIndex = s.CheckIntervalHours == 12 ? 0 : 1;
        ThirdPartySwitch.IsOn = s.ShowThirdParty;
        AutoThirdPartySwitch.IsOn = s.AutoUpdateThirdParty;
        StartupSwitch.IsOn = s.StartWithWindows;
        MinimizedSwitch.IsOn = s.StartMinimized;
        TraySwitch.IsOn = s.KeepRunningInTray;
        if (WindowStartBox.Items.Count == 0)
            for (var h = 0; h < 24; h++)
            {
                WindowStartBox.Items.Add(UpdateWindow.HourText(h));
                WindowEndBox.Items.Add(UpdateWindow.HourText(h));
            }
        WindowSwitch.IsOn = s.UpdateWindowStart is not null && s.UpdateWindowEnd is not null;
        WindowStartBox.SelectedIndex = s.UpdateWindowStart ?? 1;
        WindowEndBox.SelectedIndex = s.UpdateWindowEnd ?? 6;
        MeteredSwitch.IsOn = s.AvoidMeteredConnections;
        NotifySwitch.IsOn = s.ShowNotifications;
        try { StartupService.Apply(s.StartWithWindows, s.StartMinimized); StartupStatus.Text = ""; }
        catch (Exception ex) { StartupStatus.Text = ex.Message; }
        ShowTokenState();
        AboutLine.Title = $"{AppInfo.Name} {AppInfo.Version} · © Stephen Stirling";
        _loading = false;
        ShowSettings();
    }

    private void OpenStartupLog_Click(object sender, RoutedEventArgs e)
    {
        var path = StartupDiagnostics.LogPath;
        if (!File.Exists(path))
        {
            DiagnosticsStatus.Text = "No startup log has been written yet. If you are investigating a failed launch, try reproducing it and check here again.";
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            DiagnosticsStatus.Text = "Opened the local startup log.";
        }
        catch (Exception ex)
        {
            DiagnosticsStatus.Text = "Couldn't open the startup log: " + ex.Message;
        }
    }

    private void ShowTokenState()
    {
        var has = GitHubAccess.HasToken;
        RemoveTokenButton.IsEnabled = has;
        RemoveTokenWhy.Reason = has ? "" : "No token is saved.";
        TokenStatus.Text = has ? "A token is saved. Private repositories you gave it access to can be checked and downloaded." : "No token saved.";
    }

    private async void SaveToken_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            GitHubAccess.Save(TokenBox.Password);
            TokenBox.Password = "";
            ShowTokenState();
            await App.Suite.CheckNowAsync();
        }
        catch (UserFacingException ex) { TokenStatus.Text = ex.Message; }
    }

    private async void RemoveToken_Click(object sender, RoutedEventArgs e)
    {
        GitHubAccess.Remove();
        ShowTokenState();
        await App.Suite.CheckNowAsync();
    }

    private void ThemeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ThemeBox.SelectedIndex < 0) return;
        var choice = (ThemeChoice)ThemeBox.SelectedIndex;
        App.Suite.Settings.Update(s => s.Theme = choice);
    }

    private void AccentBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || AccentBox.SelectedIndex < 0) return;
        var choice = (AccentChoice)AccentBox.SelectedIndex;
        App.Suite.Settings.Update(s => s.AccentColor = choice);
    }

    private void AutoSelfSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var on = AutoSelfSwitch.IsOn;
        App.Suite.Settings.Update(s => s.AutoUpdateIntegra = on);
    }

    private void AutoSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var on = AutoSwitch.IsOn;
        App.Suite.Settings.Update(s => s.AutoUpdate = on);
    }

    private void StartupSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var enabled = StartupSwitch.IsOn;
        App.Suite.Settings.Update(s => s.StartWithWindows = enabled);
        ApplyStartupSettings();
    }

    private void MinimizedSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var minimized = MinimizedSwitch.IsOn;
        App.Suite.Settings.Update(s => s.StartMinimized = minimized);
        ApplyStartupSettings();
    }

    private void WindowSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        ShowSettings();
        SaveWindow();
    }

    private void WindowHours_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        SaveWindow();
    }

    private void SaveWindow()
    {
        var on = WindowSwitch.IsOn && WindowStartBox.SelectedIndex >= 0 && WindowEndBox.SelectedIndex >= 0;
        int? start = on ? WindowStartBox.SelectedIndex : null;
        int? end = on ? WindowEndBox.SelectedIndex : null;
        App.Suite.Settings.Update(s => { s.UpdateWindowStart = start; s.UpdateWindowEnd = end; });
    }

    private void MeteredSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var on = MeteredSwitch.IsOn;
        App.Suite.Settings.Update(s => s.AvoidMeteredConnections = on);
    }

    private void TraySwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var on = TraySwitch.IsOn;
        App.Suite.Settings.Update(s => s.KeepRunningInTray = on);
    }

    private void NotifySwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var on = NotifySwitch.IsOn;
        App.Suite.Settings.Update(s => s.ShowNotifications = on);
    }

    private void ApplyStartupSettings()
    {
        var settings = App.Suite.Settings.Current;
        try
        {
            StartupService.Apply(settings.StartWithWindows, settings.StartMinimized);
            StartupStatus.Text = settings.StartWithWindows
                ? settings.StartMinimized
                    ? settings.KeepRunningInTray ? "Integra will start in the notification area when you sign in." : "Integra will start minimized when you sign in."
                    : "Integra will open normally when you sign in."
                : "Integra won't start automatically with Windows.";
        }
        catch (Exception ex) { StartupStatus.Text = "Couldn't update Windows startup: " + ex.Message; }
    }

    private void ThirdPartySwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var on = ThirdPartySwitch.IsOn;
        App.Suite.Settings.Update(s => s.ShowThirdParty = on);
    }

    private void AutoThirdPartySwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var on = AutoThirdPartySwitch.IsOn;
        App.Suite.Settings.Update(s => s.AutoUpdateThirdParty = on);
    }

    private void IntervalBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || IntervalBox.SelectedIndex < 0) return;
        var hours = IntervalBox.SelectedIndex == 0 ? 12 : 24;
        App.Suite.Settings.Update(s => s.CheckIntervalHours = hours);
    }
}
