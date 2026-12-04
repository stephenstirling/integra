using System.Globalization;

namespace Integra.Services;

/// <summary>
/// When automatic updates may download and install: inside the hours the person chose (if any), and not on a metered
/// connection when they asked to avoid those. Checking for updates is not limited; it is a few small requests.
/// A PC that is never on during the chosen hours would never update, so after <see cref="CatchUpAfter"/> of waiting
/// the hours stop applying until the waiting updates are installed.
/// </summary>
public static class UpdateWindow
{
    public static readonly TimeSpan CatchUpAfter = TimeSpan.FromHours(24);

    /// <summary>
    /// Null when automatic updates may run now; otherwise why they wait, in words for the window. Hours are 0–23 local time;
    /// the window runs from <paramref name="startHour"/> up to <paramref name="endHour"/> and may pass midnight (22 to 6).
    /// Equal hours mean any time. Null hours mean no window.
    /// </summary>
    /// <param name="waitingSince">When updates first had to wait for the hours; null when nothing is waiting.</param>
    public static string? WhyWait(DateTime localNow, int? startHour, int? endHour, bool metered, bool avoidMetered,
        DateTime? waitingSince = null)
    {
        if (avoidMetered && metered)
            return "Automatic updates are waiting for a connection that isn't metered.";
        if (startHour is { } start && endHour is { } end && !IsInside(localNow.Hour, start, end) &&
            !(waitingSince is { } since && localNow - since >= CatchUpAfter))
            return $"Automatic updates wait until {HourText(start)} (Settings > Updates).";
        return null;
    }

    public static bool IsInside(int hour, int start, int end) =>
        start == end || (start < end ? hour >= start && hour < end : hour >= start || hour < end);

    /// <summary>The hour in the PC's own clock style ("1:00 AM", or "01:00").</summary>
    public static string HourText(int hour) => DateTime.Today.AddHours(hour).ToString("t", CultureInfo.CurrentCulture);
}
