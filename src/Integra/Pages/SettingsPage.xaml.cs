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
    }

    private void Page_Loaded(object sender, RoutedEventArgs e)
    {
        var s = App.Suite.Settings.Current;
        _loading = true;
        ThemeBox.SelectedIndex = (int)s.Theme;
        AutoSwitch.IsOn = s.AutoUpdate;
        IntervalBox.SelectedIndex = s.CheckIntervalHours == 12 ? 0 : 1;
        ThirdPartySwitch.IsOn = s.ShowThirdParty;
        ShowTokenState();
        VersionText.Text = $"{AppInfo.Name} {AppInfo.Version}  ·  © Stephen Stirling";
        _loading = false;
    }

    private void ShowTokenState()
    {
        var has = GitHubAccess.HasToken;
        RemoveTokenButton.IsEnabled = has;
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

    private void AutoSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var on = AutoSwitch.IsOn;
        App.Suite.Settings.Update(s => s.AutoUpdate = on);
    }

    private void ThirdPartySwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var on = ThirdPartySwitch.IsOn;
        App.Suite.Settings.Update(s => s.ShowThirdParty = on);
    }

    private void IntervalBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || IntervalBox.SelectedIndex < 0) return;
        var hours = IntervalBox.SelectedIndex == 0 ? 12 : 24;
        App.Suite.Settings.Update(s => s.CheckIntervalHours = hours);
    }
}
