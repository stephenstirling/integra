using System.Text.RegularExpressions;

namespace Integra.Services;

/// <summary>How a third-party app's installed version stands against the newest one.</summary>
public enum VersionVerdict
{
    Newer,
    UpToDate,
    /// <summary>One of the two versions isn't known (winget says "Unknown", or Windows lists none).</summary>
    Unknown,
    /// <summary>Both are known but numbered differently (Epic's own 0.139.0 against winget's 1.3.210.0), so neither is "newer".</summary>
    NotComparable,
}

/// <summary>
/// Compares a third-party app's installed version with the newest one like with like. When the newest version came from
/// winget, winget's own idea of the installed version is used where it has one, since both then come from the same
/// manifest. All four numbers count (Chrome's 159.0.8154.108 is older than 159.0.8154.113). Two versions that are
/// numbered differently are never compared, so Integra neither offers nor installs an update that may not exist.
/// </summary>
public static class VersionMatch
{
    private static readonly Regex Numbers = new(@"^\d+(\.\d+){0,3}", RegexOptions.Compiled);

    /// <summary>The installed version to compare: winget's when it gives a plain one, otherwise the app's own.</summary>
    public static string? Installed(string? appVersion, string? wingetVersion) =>
        IsPlain(wingetVersion) ? VersionUtil.Clean(wingetVersion!) : appVersion;

    /// <summary>
    /// As <see cref="Installed(string?, string?)"/>, but winget's reading counts only while Windows still lists the version
    /// it was read against (<paramref name="wingetReadFor"/>). winget is asked at each update check, while Windows' own list
    /// is read again whenever it changes: once an app has updated itself (Chrome writes its new version there as soon as
    /// it has downloaded it), the older winget reading is stale, and the app's own, current version is compared instead.
    /// </summary>
    public static string? Installed(string? appVersion, string? wingetVersion, string? wingetReadFor) =>
        string.Equals(appVersion ?? "", wingetReadFor ?? "", StringComparison.OrdinalIgnoreCase) ? Installed(appVersion, wingetVersion) : appVersion;

    /// <summary>A version winget is sure of: numbers only, not "Unknown" and not a range such as "&lt; 2.0".</summary>
    public static bool IsPlain(string? version) =>
        version is { Length: > 0 } && Regex.IsMatch(VersionUtil.Clean(version), @"^\d+(\.\d+){0,3}$");

    public static VersionVerdict Compare(string? installed, string? latest)
    {
        if (!TryParts(installed, out var i) || !TryParts(latest, out var l)) return VersionVerdict.Unknown;
        if (!LookAlike(i, l)) return VersionVerdict.NotComparable;
        for (var n = 0; n < 4; n++)
        {
            var a = n < i.Length ? i[n] : 0;
            var b = n < l.Length ? l[n] : 0;
            if (a != b) return b > a ? VersionVerdict.Newer : VersionVerdict.UpToDate;
        }
        return VersionVerdict.UpToDate;
    }

    /// <summary>
    /// Numbered the same way: the same first number (2.0 and 2.0.1), or as many numbers (3.0.21 and 4.0.0; 158.0.1.2 and
    /// 159.0.3.4). Epic's 0.139.0 against 1.3.210.0 is neither.
    /// </summary>
    private static bool LookAlike(int[] installed, int[] latest) => installed[0] == latest[0] || installed.Length == latest.Length;

    private static bool TryParts(string? text, out int[] parts)
    {
        parts = Array.Empty<int>();
        if (string.IsNullOrWhiteSpace(text)) return false;
        var m = Numbers.Match(VersionUtil.Clean(text));
        if (!m.Success) return false;
        try { parts = m.Value.Split('.').Select(int.Parse).ToArray(); }
        catch (OverflowException) { return false; }
        return true;
    }
}
