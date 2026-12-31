using System.Globalization;
using Integra.Models;

namespace Integra.Services;

/// <summary>One line of the details panel. A line Integra knows nothing about isn't made at all.</summary>
public sealed record Fact(string Label, string Value);

/// <summary>What the details panel says about dates and about who keeps an app up to date.</summary>
public static class AppFacts
{
    /// <summary>
    /// When the app first came onto this PC through Integra. Every update used to overwrite the only date kept, so for an app
    /// installed before 0.6.0 the first install in the activity list answers, when it is still there; otherwise nobody knows.
    /// </summary>
    /// <param name="activity">Newest first.</param>
    public static DateTimeOffset? FirstInstalled(InstallRecord? record, IEnumerable<ActivityEntry> activity)
    {
        if (record is null || record.IsDetected) return null;
        if (record.FirstInstalledAt is { } known) return known;
        ActivityEntry? first = null;
        foreach (var entry in activity.Where(e => !e.Failed && e.AppId.Equals(record.Id, StringComparison.OrdinalIgnoreCase)))
        {
            if (entry.Kind == ActivityKind.Uninstalled) break; // what came before was another installation
            if (entry.Kind == ActivityKind.Installed) first = entry;
        }
        return first?.When;
    }

    /// <summary>The first date to save with a new install or update. Null when the app was there before and its date isn't known.</summary>
    public static DateTimeOffset? FirstInstalledAfter(InstallRecord? before, InstallRecord now, IEnumerable<ActivityEntry> activity) =>
        before is null ? now.InstalledAt : FirstInstalled(before, activity);

    /// <summary>The last update, when there has been one since the first install.</summary>
    public static DateTimeOffset? LastUpdated(InstallRecord? record, DateTimeOffset? first) =>
        record is null || record.IsDetected || record.InstalledAt == default ? null
        : first is { } f && (record.InstalledAt - f).Duration() < TimeSpan.FromMinutes(1) ? null : record.InstalledAt;

    public static string Day(DateTimeOffset when, CultureInfo? culture = null) => when.ToLocalTime().ToString("MMM d, yyyy", culture ?? CultureInfo.CurrentCulture);

    public static string UpdatesHandledBy(bool kept, bool selfUpdates, bool automatic) =>
        kept ? "Nobody: kept on this version" : selfUpdates ? "The app itself" : automatic ? "Integra, automatically" : "You: click Update";
}
