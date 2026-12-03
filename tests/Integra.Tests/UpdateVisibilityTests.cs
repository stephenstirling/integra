using Integra.Services;
using Xunit;

namespace Integra.Tests;

public sealed class UpdateVisibilityTests
{
    [Fact]
    public void SkippedVersionIsHiddenUntilAReleaseChanges()
    {
        var skipped = new Dictionary<string, string> { ["porta"] = "1.2.0" };
        Assert.True(UpdateVisibility.IsSuppressed("porta", "1.2.0", skipped,
            new Dictionary<string, string>(), new Dictionary<string, DateTimeOffset>(), DateTimeOffset.UtcNow));
        Assert.False(UpdateVisibility.IsSuppressed("porta", "1.3.0", skipped,
            new Dictionary<string, string>(), new Dictionary<string, DateTimeOffset>(), DateTimeOffset.UtcNow));
    }

    [Fact]
    public void DeferredVersionIsHiddenOnlyUntilItsDeadline()
    {
        var now = DateTimeOffset.UtcNow;
        var versions = new Dictionary<string, string> { ["porta"] = "1.2.0" };
        var until = new Dictionary<string, DateTimeOffset> { ["porta"] = now.AddDays(7) };
        Assert.True(UpdateVisibility.IsSuppressed("porta", "1.2.0", new Dictionary<string, string>(), versions, until, now));
        Assert.False(UpdateVisibility.IsSuppressed("porta", "1.2.0", new Dictionary<string, string>(), versions, until, now.AddDays(8)));
    }

    [Fact]
    public void DeferredPreferenceDoesNotHideANewerVersion()
    {
        var versions = new Dictionary<string, string> { ["porta"] = "1.2.0" };
        var until = new Dictionary<string, DateTimeOffset> { ["porta"] = DateTimeOffset.UtcNow.AddDays(7) };
        Assert.False(UpdateVisibility.IsSuppressed("porta", "1.3.0", new Dictionary<string, string>(), versions, until, DateTimeOffset.UtcNow));
    }
}

public sealed class DiagnosticReportTests
{
    [Fact]
    public void ReportContainsUsefulStatusButNoLocalPathsOrCredentials()
    {
        var report = DiagnosticReport.Build("0.3.0", DateTimeOffset.Parse("2026-11-07T12:00:00Z"),
            null, new[] { new DiagnosticApp("Porta", "stephenstirling/porta", "Ok", "v1.0", "v1.1", "Portable", "Executable exists") });

        Assert.Contains("Porta", report);
        Assert.Contains("Executable exists", report);
        Assert.Contains("Last checked: Never", report);
        Assert.DoesNotContain("C:\\Users", report);
        Assert.DoesNotContain("ghp_example", report);
    }
}

public sealed class KeptAppTests
{
    [Fact]
    public void A_kept_app_is_matched_by_id_ignoring_case()
    {
        Assert.True(UpdateVisibility.IsKept("Porta", new[] { "porta" }));
        Assert.False(UpdateVisibility.IsKept("capta", new[] { "porta" }));
    }

    [Fact]
    public void The_label_names_both_versions_once_prefixed()
    {
        Assert.Equal("Kept on v1.2.0; v1.3.0 is available", UpdateVisibility.KeptLabel("1.2.0", "v1.3.0"));
    }

    [Fact]
    public void Old_settings_files_without_kept_apps_read_as_none()
    {
        var settings = System.Text.Json.JsonSerializer.Deserialize<Integra.Models.AppSettings>("""{"AutoUpdate":true}""")!;
        Assert.Empty(settings.KeptApps);
    }
}
