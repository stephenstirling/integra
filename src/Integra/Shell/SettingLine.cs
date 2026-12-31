using Integra.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;

namespace Integra.Shell;

/// <summary>One setting: its name and explanation on the left, its switch or list on the right, or below where that is too narrow.</summary>
[ContentProperty(Name = nameof(Setting))]
public sealed partial class SettingLine : Grid
{
    private const double SideBySide = 460;
    private readonly TextBlock _title = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _about = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
    private readonly StackPanel _texts = new() { VerticalAlignment = VerticalAlignment.Center };
    private FrameworkElement? _setting;

    public SettingLine()
    {
        Style = (Style)Application.Current.Resources["IntegraCard"];
        ColumnSpacing = 16;
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _about.Style = (Style)Application.Current.Resources["IntegraQuietCaption"];
        _texts.Children.Add(_title);
        _texts.Children.Add(_about);
        Children.Add(_texts);
        SizeChanged += (_, e) => Arrange(e.NewSize.Width);
    }

    public string Title { get => _title.Text; set { _title.Text = value; Name(); } }

    public string About
    {
        get => _about.Text;
        set { _about.Text = value; _about.Visibility = value.Length > 0 ? Visibility.Visible : Visibility.Collapsed; Name(); }
    }

    /// <summary>More words the search finds it by.</summary>
    public string Words { get; set; } = "";
    /// <summary>For a setting that needs the whole width, such as a box to type in.</summary>
    public bool Wide { get; set; }

    public FrameworkElement? Setting
    {
        get => _setting;
        set
        {
            _setting = value;
            if (value is null) return;
            value.VerticalAlignment = VerticalAlignment.Center;
            if (value is ToggleSwitch) value.MinWidth = 84; // Windows reserves far more, which would leave a gap at the right
            Children.Add(value);
            Name();
            Arrange(ActualWidth);
        }
    }

    public bool Matches(string query, string section) => SettingsSearch.Matches(query, Title, About, Words, section);

    /// <summary>A screen reader says the setting's name with its switch, and then its explanation.</summary>
    private new void Name()
    {
        if (_setting is not Control control) return;
        if (AutomationProperties.GetName(control).Length == 0 && control is not Button) AutomationProperties.SetName(control, Title);
        AutomationProperties.SetHelpText(control, About);
    }

    private void Arrange(double width)
    {
        if (_setting is null) return;
        bool below = Wide || width > 0 && width < SideBySide && _setting is not ToggleSwitch;
        SetColumnSpan(_texts, below ? 2 : 1);
        SetRow(_setting, below ? 1 : 0);
        SetColumn(_setting, below ? 0 : 1);
        SetColumnSpan(_setting, below ? 2 : 1);
        _setting.Margin = new Thickness(0, below ? 8 : 0, 0, 0);
        _setting.HorizontalAlignment = Wide ? HorizontalAlignment.Stretch : below ? HorizontalAlignment.Left : HorizontalAlignment.Right;
    }
}
