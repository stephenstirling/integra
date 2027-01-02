using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Integra.Shell;

/// <summary>Facts in two columns, or one where there is no room for two. Each row is as tall as its taller fact.</summary>
public sealed partial class FactsPanel : Panel
{
    private const double Narrowest = 210, Between = 16, Below = 14;

    private static int Columns(double width) => width >= 2 * Narrowest + Between ? 2 : 1;

    protected override Size MeasureOverride(Size available) => new(double.IsInfinity(available.Width) ? 0 : available.Width, Place(available.Width, arrange: false));

    protected override Size ArrangeOverride(Size final) { Place(final.Width, arrange: true); return final; }

    private double Place(double width, bool arrange)
    {
        if (double.IsInfinity(width)) width = 2 * Narrowest + Between;
        int columns = Columns(width);
        double each = (width - Between * (columns - 1)) / columns, y = 0;
        for (int i = 0; i < Children.Count; i += columns)
        {
            var row = Children.Skip(i).Take(columns).ToList();
            if (!arrange) foreach (var child in row) child.Measure(new Size(each, double.PositiveInfinity));
            double height = row.Max(c => c.DesiredSize.Height);
            if (arrange) for (int c = 0; c < row.Count; c++) row[c].Arrange(new Rect(c * (each + Between), y, each, height));
            y += height + (i + columns < Children.Count ? Below : 0);
        }
        return y;
    }
}

/// <summary>
/// The details panel's buttons on one line. Those that don't fit go into the "…" button, which is the last child; the
/// first button always shows.
/// </summary>
public sealed partial class ButtonRow : Panel
{
    private const double Gap = 8;
    private readonly List<Button> _hidden = new();

    private static Button? ButtonOf(UIElement child) => child as Button ?? (child as Why)?.Button;

    private (List<UIElement> Shown, List<UIElement> Hidden) Fit(double width)
    {
        var all = Children.Where(c => c.Visibility == Visibility.Visible).ToList();
        if (all.Count == 0) return (all, new());
        var more = all[^1];
        var others = all.Take(all.Count - 1).ToList();
        if (others.Sum(c => c.DesiredSize.Width + Gap) - Gap <= width) return (others, new() { more });
        double used = more.DesiredSize.Width;
        int count = 0;
        while (count < others.Count && (count == 0 || used + Gap + others[count].DesiredSize.Width <= width)) used += Gap + others[count++].DesiredSize.Width;
        return (others.Take(count).Append(more).ToList(), others.Skip(count).ToList());
    }

    protected override Size MeasureOverride(Size available)
    {
        foreach (var child in Children) child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double height = Children.Select(c => c.DesiredSize.Height).DefaultIfEmpty().Max();
        return new Size(double.IsInfinity(available.Width) ? Children.Sum(c => c.DesiredSize.Width + Gap) : available.Width, height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var (shown, hidden) = Fit(final.Width);
        double x = 0;
        foreach (var child in shown)
        {
            Hide(child, false);
            child.Arrange(new Rect(x, 0, child.DesiredSize.Width, final.Height));
            x += child.DesiredSize.Width + Gap;
        }
        _hidden.Clear();
        foreach (var child in hidden)
        {
            Hide(child, true);
            child.Arrange(new Rect(0, 0, 0, 0));
            if (child != Children[^1] && ButtonOf(child) is { } button) _hidden.Add(button);
        }
        return final;
    }

    /// <summary>Out of sight, out of the mouse's and Tab's way, and not read out.</summary>
    private static void Hide(UIElement child, bool hide)
    {
        child.Opacity = hide ? 0 : 1;
        child.IsHitTestVisible = !hide;
        if (ButtonOf(child) is not { } button) return;
        button.IsTabStop = !hide;
        AutomationProperties.SetAccessibilityView(button, hide ? AccessibilityView.Raw : AccessibilityView.Control);
    }

    /// <summary>Fills the "…" menu with the buttons that didn't fit, each with its reason when it can't be used.</summary>
    public void FillMenu(MenuFlyout menu)
    {
        menu.Items.Clear();
        foreach (var button in _hidden)
        {
            var reason = AutomationProperties.GetHelpText(button);
            var item = new MenuFlyoutItem { Text = button.Content as string ?? "", IsEnabled = button.IsEnabled };
            AutomationProperties.SetHelpText(item, reason);
            if (!button.IsEnabled && reason.Length > 0) item.Text += $" ({reason.TrimEnd('.')})"; // a menu can't show a tooltip on a disabled line
            item.Click += (_, _) => ((IInvokeProvider)new ButtonAutomationPeer(button)).Invoke();
            menu.Items.Add(item);
        }
    }
}
