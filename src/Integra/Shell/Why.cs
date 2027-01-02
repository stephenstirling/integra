using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Integra.Shell;

/// <summary>
/// Goes around a button and says why it can't be used: when the mouse rests on it, when Tab reaches it, and to a screen
/// reader. Windows gives a disabled button no mouse at all, so the tooltip belongs to this frame behind it.
/// </summary>
public sealed partial class Why : Grid
{
    private readonly ToolTip _tip = new();

    public Why()
    {
        Background = new SolidColorBrush(Colors.Transparent); // so the mouse is noticed
        Loaded += (_, _) => Update();
    }

    public static readonly DependencyProperty ReasonProperty = DependencyProperty.Register(
        nameof(Reason), typeof(string), typeof(Why), new PropertyMetadata("", (d, _) => ((Why)d).Update()));
    /// <summary>One sentence, or empty while the button works.</summary>
    public string Reason { get => (string)GetValue(ReasonProperty) ?? ""; set => SetValue(ReasonProperty, value); }

    public Button? Button => Children.OfType<Button>().FirstOrDefault();

    private Button? _watched;

    private void Update()
    {
        if (Button is not { } button) return;
        if (_watched is null)
        {
            _watched = button;
            button.AllowFocusWhenDisabled = true;
            button.GotFocus += (_, _) => { if (!button.IsEnabled && Reason.Length > 0 && button.FocusState == FocusState.Keyboard) _tip.IsOpen = true; };
            button.LostFocus += (_, _) => _tip.IsOpen = false;
        }
        var reason = Reason;
        if (reason.Length == 0) _tip.IsOpen = false;
        else _tip.Content = reason;
        ToolTipService.SetToolTip(this, reason.Length == 0 ? null : _tip);
        AutomationProperties.SetHelpText(button, reason);
    }
}
