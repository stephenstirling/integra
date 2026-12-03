using System.Globalization;

namespace Integra.Services;

/// <summary>
/// When automatic updates may download and install: inside the hours the person chose (if any), and not on a metered
/// connection when they asked to avoid those. Checking for updates is not limited; it is a few small requests.
/// </summary>
public static class UpdateWindow
{
    /// <summary>
    /// Null when automatic updates may run now; otherwise why they wait, in words for the window. Hours are 0–23 local time;
    /// the window runs from <paramref name="startHour"/> up to <paramref name="endHour"/> and may pass midnight (22 to 6).
    /// Equal hours mean any time. Null hours mean no window.
    /// </summary>
    public static string? WhyWait(DateTime localNow, int? startHour, int? endHour, bool metered, bool avoidMetered)
    {
        if (avoidMetered && metered)
            return "Automatic updates are waiting for a connection that isn't metered.";
        if (startHour is { } start && endHour is { } end && !IsInside(localNow.Hour, start, end))
            return $"Automatic updates wait until {HourText(start)} (Settings > Updates).";
        return null;
    }

    public static bool IsInside(int hour, int start, int end) =>
        start == end || (start < end ? hour >= start && hour < end : hour >= start || hour < end);

    /// <summary>The hour in the PC's own clock style ("1:00 AM", or "01:00").</summary>
    public static string HourText(int hour) => DateTime.Today.AddHours(hour).ToString("t", CultureInfo.CurrentCulture);
}
