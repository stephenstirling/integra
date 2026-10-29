using System.Text.RegularExpressions;

namespace Integra.Services;

public static class VersionUtil
{
    private static readonly Regex Leading = new(@"^\d+(\.\d+){0,3}", RegexOptions.Compiled);

    /// <summary>"v1.2.0" -> "1.2.0".</summary>
    public static string Clean(string tag) => (tag ?? "").Trim().TrimStart('v', 'V');

    public static bool TryParse(string? text, out Version version)
    {
        version = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(text)) return false;
        var m = Leading.Match(Clean(text));
        if (!m.Success) return false;
        var parts = m.Value.Split('.').Select(int.Parse).ToList();
        while (parts.Count < 3) parts.Add(0);
        // Only the first three numbers count: Store/MSIX packages carry a fourth number (1.2.0.0) that releases
        // don't, so 1.2.0 and 1.2.0.0 are the same version.
        version = new Version(parts[0], parts[1], parts[2]);
        return true;
    }

    /// <summary>True when <paramref name="latest"/> is a higher version than <paramref name="installed"/>.</summary>
    public static bool IsNewer(string? latest, string? installed)
    {
        if (!TryParse(latest, out var l)) return false;
        if (!TryParse(installed, out var i)) return true; // unknown installed version: offer the update
        return l > i;
    }
}
