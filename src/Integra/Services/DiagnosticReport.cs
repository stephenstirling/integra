namespace Integra.Services;

public sealed record DiagnosticApp(
    string Name,
    string Source,
    string CheckStatus,
    string InstalledVersion,
    string LatestVersion,
    string InstallType,
    string Integrity);

/// <summary>Creates a copyable support report without local paths, credentials, or personal data.</summary>
public static class DiagnosticReport
{
    public static string Build(
        string appVersion,
        DateTimeOffset generatedAt,
        DateTimeOffset? lastCheckedUtc,
        IEnumerable<DiagnosticApp> apps,
        IEnumerable<ActivityEntry>? activity = null)
    {
        var lines = new List<string>
        {
            "Integra diagnostics",
            $"Integra version: {appVersion}",
            $"Generated: {generatedAt.ToLocalTime():g}",
            $"Last checked: {(lastCheckedUtc is null ? "Never" : lastCheckedUtc.Value.ToLocalTime().ToString("g"))}",
            "",
            "Applications:"
        };

        foreach (var app in apps.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase))
        {
            lines.Add($"- {app.Name}{(string.IsNullOrWhiteSpace(app.Source) ? "" : $" ({app.Source})")}");
            lines.Add($"  Release check: {app.CheckStatus}");
            lines.Add($"  Installed: {app.InstalledVersion}");
            lines.Add($"  Latest: {app.LatestVersion}");
            lines.Add($"  Install type: {app.InstallType}");
            lines.Add($"  Integrity: {app.Integrity}");
        }

        var recent = activity?.Take(20).ToList() ?? new List<ActivityEntry>();
        if (recent.Count > 0)
        {
            lines.Add("");
            lines.Add("Recent activity:");
            // Failure reasons are left out: some name files, and this report promises no local paths.
            foreach (var e in recent)
                lines.Add($"- {e.When.ToLocalTime():g} {e.Headline}: {(e.Failed ? $"{e.Attempt} failed" : e.Description)}");
        }

        lines.Add("");
        lines.Add("Privacy: This report excludes access tokens, local file paths, usernames, and machine identifiers.");
        return string.Join(Environment.NewLine, lines);
    }
}