namespace Integra.Services;

/// <summary>One Windows notification: what it says and what its button (and a click on it) does.</summary>
/// <param name="Action">open, update, updateall or repair.</param>
/// <param name="AppId">The app the action is for; empty for open and updateall.</param>
public sealed record NotificationRequest(string Title, string Body, string Action, string ActionLabel, string AppId = "");

/// <summary>
/// Decides which notifications to show so each thing is said once: an update once per version, a repair once each time
/// the program drops the tool again. Pure, so the rules are tested without Windows.
/// </summary>
public static class NotificationPlanner
{
    public sealed record PendingUpdate(string Id, string Name, string Version);
    public sealed record PendingRepair(string Id, string Name, string Program);

    public const int MaxRememberedUpdates = 100;

    /// <summary>
    /// The notifications to show now, and the keys to remember for next time (<paramref name="shown"/> is what was
    /// remembered before). Updates are remembered by version, so the newest <see cref="MaxRememberedUpdates"/> stay
    /// remembered even when not pending (a check that failed must not make Integra repeat them). A repair that is no
    /// longer pending is forgotten, so the program dropping the tool again is said again.
    /// </summary>
    public static (IReadOnlyList<NotificationRequest> Show, IReadOnlyList<string> Remember) Plan(
        IEnumerable<PendingUpdate> updates, IEnumerable<PendingRepair> repairs, IEnumerable<string> shown,
        ChecksFailing? failing = null)
    {
        var shownList = shown.ToList();
        var before = new HashSet<string>(shownList, StringComparer.OrdinalIgnoreCase);
        var show = new List<NotificationRequest>();
        var remember = new List<string>();

        var updateList = updates.ToList();
        var newUpdates = updateList.Where(u => !before.Contains(UpdateKey(u))).ToList();
        remember.AddRange(updateList.Select(UpdateKey));
        var earlier = shownList.Where(k => k.StartsWith("update:", StringComparison.OrdinalIgnoreCase) &&
                                        !remember.Contains(k, StringComparer.OrdinalIgnoreCase)).ToList();
        remember.AddRange(earlier.TakeLast(Math.Max(0, MaxRememberedUpdates - remember.Count)));
        if (newUpdates.Count == 1)
        {
            var u = newUpdates[0];
            show.Add(new NotificationRequest($"{u.Name} {u.Version} is available", "Integra can install it now.", "update", "Update", u.Id));
        }
        else if (newUpdates.Count > 1)
        {
            var all = updateList.Count;
            show.Add(new NotificationRequest($"{all} updates available", JoinNames(updateList.Select(u => u.Name).ToList()), "updateall", "Update all"));
        }

        foreach (var r in repairs)
        {
            var key = "repair:" + r.Id;
            remember.Add(key);
            if (before.Contains(key)) continue;
            show.Add(new NotificationRequest($"{r.Name} needs repair",
                $"{r.Program} updated itself and removed {r.Name}. Repair puts it back; {r.Program} closes and reopens.", "repair", "Repair", r.Id));
        }
        // Checks failing is said once a day has gone by without a successful one, and once per such stretch.
        if (failing is { } f && (f.LastSuccess is null || f.Now - f.LastSuccess.Value >= ChecksFailingAfter))
        {
            var key = "checks-failing:" + (f.LastSuccess?.ToString("yyyyMMddHHmm") ?? "never");
            remember.Add(key);
            if (!before.Contains(key))
                show.Add(new NotificationRequest(f.Title, f.Message, "open", "Open Integra"));
        }
        return (show, remember);
    }

    /// <summary>Update checks are failing: the window's explanation, and when a check last worked.</summary>
    public sealed record ChecksFailing(string Title, string Message, DateTimeOffset? LastSuccess, DateTimeOffset Now);

    public static readonly TimeSpan ChecksFailingAfter = TimeSpan.FromHours(24);

    /// <summary>What to say after automatic updates ran; null when nothing ran.</summary>
    public static NotificationRequest? AfterAutomaticUpdates(
        IReadOnlyList<(string Name, string Version)> updated, IReadOnlyList<(string Name, string Error)> failed)
    {
        if (failed.Count == 1 && updated.Count == 0)
            return new NotificationRequest($"Couldn't update {failed[0].Name}", failed[0].Error, "open", "Open Integra");
        if (failed.Count > 0)
        {
            var body = (updated.Count > 0 ? "Updated " + JoinNames(updated.Select(u => $"{u.Name} {u.Version}").ToList()) + ". " : "") +
                       "Didn't finish: " + JoinNames(failed.Select(f => f.Name).ToList()) + ".";
            return new NotificationRequest(failed.Count == 1 ? "1 update didn't finish" : $"{failed.Count} updates didn't finish", body, "open", "Open Integra");
        }
        if (updated.Count == 0) return null;
        return new NotificationRequest(
            updated.Count == 1 ? $"Updated {updated[0].Name}" : $"Updated {updated.Count} apps",
            JoinNames(updated.Select(u => $"{u.Name} {u.Version}").ToList()), "open", "Open Integra");
    }

    private static string UpdateKey(PendingUpdate u) => $"update:{u.Id}:{u.Version}";

    /// <summary>"A", "A and B", "A, B and C".</summary>
    public static string JoinNames(IReadOnlyList<string> names) => names.Count switch
    {
        0 => "",
        1 => names[0],
        _ => string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1],
    };
}
