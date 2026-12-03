namespace Integra.Services;

/// <summary>Applies per-app, per-release skip and defer preferences without hiding newer releases.</summary>
public static class UpdateVisibility
{
    public static bool IsSuppressed(
        string appId,
        string version,
        IReadOnlyDictionary<string, string> skippedVersions,
        IReadOnlyDictionary<string, string> deferredVersions,
        IReadOnlyDictionary<string, DateTimeOffset> deferredUntilUtc,
        DateTimeOffset now)
    {
        if (skippedVersions.TryGetValue(appId, out var skipped) &&
            string.Equals(skipped, version, StringComparison.OrdinalIgnoreCase))
            return true;

        return deferredVersions.TryGetValue(appId, out var deferred) &&
               string.Equals(deferred, version, StringComparison.OrdinalIgnoreCase) &&
               deferredUntilUtc.TryGetValue(appId, out var until) &&
               until > now;
    }

    public static bool IsKept(string appId, IEnumerable<string> keptApps) =>
        keptApps.Contains(appId, StringComparer.OrdinalIgnoreCase);

    /// <summary>"Kept on v1.2.0; v1.3.0 is available".</summary>
    public static string KeptLabel(string installedVersion, string latestVersion) =>
        $"Kept on v{installedVersion.TrimStart('v', 'V')}; v{latestVersion.TrimStart('v', 'V')} is available";

    public static string SuppressionLabel(
        string appId,
        string version,
        IReadOnlyDictionary<string, string> skippedVersions,
        IReadOnlyDictionary<string, string> deferredVersions,
        IReadOnlyDictionary<string, DateTimeOffset> deferredUntilUtc)
    {
        if (skippedVersions.TryGetValue(appId, out var skipped) &&
            string.Equals(skipped, version, StringComparison.OrdinalIgnoreCase))
            return "Skipped this version";

        if (deferredVersions.TryGetValue(appId, out var deferred) &&
            string.Equals(deferred, version, StringComparison.OrdinalIgnoreCase) &&
            deferredUntilUtc.TryGetValue(appId, out var until))
            return "Deferred until " + until.ToLocalTime().ToString("g");

        return "";
    }
}