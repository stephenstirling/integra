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