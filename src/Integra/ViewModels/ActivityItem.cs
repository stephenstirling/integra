using Integra.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Integra.ViewModels;

/// <summary>One line of the Updates page's activity list.</summary>
public sealed class ActivityItem
{
    public ActivityItem(ActivityEntry entry) => Entry = entry;

    public ActivityEntry Entry { get; }
    public string Headline => Entry.Headline;
    public string Description => Entry.Description;

    /// <summary>"Today 2:14 AM", "Yesterday 9:03 PM", "Nov 28 4:10 PM".</summary>
    public string WhenText
    {
        get
        {
            var local = Entry.When.ToLocalTime();
            var day = local.Date == DateTime.Today ? "Today"
                : local.Date == DateTime.Today.AddDays(-1) ? "Yesterday"
                : local.ToString("MMM d");
            return $"{day} {local:t}";
        }
    }

    public Brush DescriptionBrush => (Brush)Application.Current.Resources[
        Entry.Failed ? "SystemFillColorCriticalBrush" : "TextFillColorSecondaryBrush"];
}
