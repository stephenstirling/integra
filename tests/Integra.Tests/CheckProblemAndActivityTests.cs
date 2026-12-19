using System.Net.Sockets;
using Integra.Services;
using Xunit;

namespace Integra.Tests;

public class CheckProblemTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 15, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_failed_name_lookup_is_told_apart_from_a_failed_connection()
    {
        var dns = CheckProblems.FromHttp(new HttpRequestException("x", new SocketException((int)SocketError.HostNotFound)));
        var refused = CheckProblems.FromHttp(new HttpRequestException("x", new SocketException((int)SocketError.ConnectionRefused)));

        Assert.Equal(CheckProblemKind.NameLookup, dns.Kind);
        Assert.Equal(CheckProblemKind.Offline, refused.Kind);
    }

    [Fact]
    public void Githubs_limit_is_a_403_with_nothing_remaining_or_a_429()
    {
        var limited = new HttpResponseMessage().Headers;
        limited.TryAddWithoutValidation("x-ratelimit-remaining", "0");
        var refused = new HttpResponseMessage().Headers;
        refused.TryAddWithoutValidation("x-ratelimit-remaining", "42");

        Assert.True(CheckProblems.IsRateLimit(403, limited));
        Assert.False(CheckProblems.IsRateLimit(403, refused));
        Assert.True(CheckProblems.IsRateLimit(429, refused));
    }

    [Fact]
    public void The_reset_time_comes_from_githubs_header()
    {
        var headers = new HttpResponseMessage().Headers;
        headers.TryAddWithoutValidation("x-ratelimit-reset", Now.AddMinutes(42).ToUnixTimeSeconds().ToString());

        Assert.Equal(Now.AddMinutes(42), CheckProblems.ResetTime(headers, Now));
    }

    [Fact]
    public void Retry_after_counts_from_now()
    {
        var headers = new HttpResponseMessage().Headers;
        headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(90));

        Assert.Equal(Now.AddSeconds(90), CheckProblems.ResetTime(headers, Now));
    }

    [Fact]
    public void Every_check_failing_on_dns_says_so_and_suggests_the_router()
    {
        var dns = new CheckFailedException(CheckProblemKind.NameLookup, "x");
        var s = CheckProblems.Summarize(new[] { ("Porta", (Exception)dns), ("Capta", dns) }, 2, hasToken: false, Now)!.Value;

        Assert.Equal("Integra can't check for updates", s.Title);
        Assert.Contains("look up github.com", s.Message);
        Assert.Contains("router", s.Message);
    }

    [Fact]
    public void The_rate_limit_message_gives_the_time_and_suggests_a_token_only_without_one()
    {
        var limited = CheckProblems.RateLimited(Now.AddMinutes(30));

        var without = CheckProblems.Summarize(new[] { ("Porta", (Exception)limited) }, 1, hasToken: false, Now)!.Value;
        var with = CheckProblems.Summarize(new[] { ("Porta", (Exception)limited) }, 1, hasToken: true, Now)!.Value;

        Assert.Contains(" until ", without.Message);
        Assert.Contains("Saving a GitHub token", without.Message);
        Assert.DoesNotContain("Saving a GitHub token", with.Message);
    }

    [Fact]
    public void Some_failures_name_the_apps()
    {
        var offline = new CheckFailedException(CheckProblemKind.Offline, "x");
        var s = CheckProblems.Summarize(new[] { ("VLC media player", (Exception)offline) }, 5, hasToken: false, Now)!.Value;

        Assert.Equal("Some update checks didn't work", s.Title);
        Assert.Contains("for VLC media player", s.Message);
    }

    [Fact]
    public void Dns_wins_over_a_rate_limit_because_it_explains_more()
    {
        var s = CheckProblems.Summarize(new[]
        {
            ("Porta", (Exception)CheckProblems.RateLimited(null)),
            ("Capta", new CheckFailedException(CheckProblemKind.NameLookup, "x")),
        }, 2, hasToken: false, Now)!.Value;

        Assert.Contains("look up github.com", s.Message);
    }

    [Fact]
    public void Nothing_failed_means_no_message()
    {
        Assert.Null(CheckProblems.Summarize(Array.Empty<(string, Exception)>(), 3, false, Now));
    }

    [Fact]
    public void Failed_checks_retry_after_the_reset_or_in_fifteen_minutes()
    {
        Assert.Equal(Now.AddMinutes(31), CheckProblems.RetryAt(new[] { CheckProblems.RateLimited(Now.AddMinutes(30)) }, Now));
        Assert.Equal(Now.AddMinutes(15), CheckProblems.RetryAt(new Exception[] { new CheckFailedException(CheckProblemKind.Offline, "x") }, Now));
    }

    [Fact]
    public void Checks_failing_for_a_day_is_notified_once()
    {
        var failing = new NotificationPlanner.ChecksFailing("Integra can't check for updates", "m", Now.AddHours(-25), Now);
        var (show, remember) = NotificationPlanner.Plan(Array.Empty<NotificationPlanner.PendingUpdate>(), Array.Empty<NotificationPlanner.PendingRepair>(), Array.Empty<string>(), failing);
        var (again, _) = NotificationPlanner.Plan(Array.Empty<NotificationPlanner.PendingUpdate>(), Array.Empty<NotificationPlanner.PendingRepair>(), remember, failing);

        Assert.Equal("Integra can't check for updates", Assert.Single(show).Title);
        Assert.Empty(again);
    }

    [Fact]
    public void A_short_outage_is_not_notified()
    {
        var failing = new NotificationPlanner.ChecksFailing("t", "m", Now.AddHours(-2), Now);
        var (show, _) = NotificationPlanner.Plan(Array.Empty<NotificationPlanner.PendingUpdate>(), Array.Empty<NotificationPlanner.PendingRepair>(), Array.Empty<string>(), failing);

        Assert.Empty(show);
    }
}

public class ActivityLogTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), "integra-activity-" + Guid.NewGuid().ToString("N") + ".json");
    public void Dispose() { try { File.Delete(_file); } catch { } }

    [Fact]
    public void Entries_are_kept_newest_first_and_survive_a_restart()
    {
        var log = new ActivityLog(_file);
        log.Add(new ActivityEntry { AppId = "porta", AppName = "Porta", Kind = ActivityKind.Updated, From = "0.3.0", To = "0.3.1", When = DateTimeOffset.UtcNow.AddMinutes(-5) });
        log.Add(new ActivityEntry { AppId = "vlc", AppName = "VLC media player", Kind = ActivityKind.Updated, To = "3.0.22", Error = "The setup was busy." });

        var reopened = new ActivityLog(_file).Recent(10);

        Assert.Equal(new[] { "vlc", "porta" }, reopened.Select(e => e.AppId));
        Assert.True(reopened[0].Failed);
    }

    [Fact]
    public void The_count_covers_every_kept_entry_so_show_more_knows_when_to_stop()
    {
        var log = new ActivityLog(_file);
        for (var i = 0; i < 45; i++)
            log.Add(new ActivityEntry { AppId = "a" + i, AppName = "A", Kind = ActivityKind.Installed });

        Assert.Equal(45, log.Count);
        Assert.Equal(20, log.Recent(20).Count);   // first page
        Assert.Equal(40, log.Recent(40).Count);   // after one Show more
        Assert.Equal(45, log.Recent(60).Count);   // after two: everything, so the button hides
        log.Clear();
        Assert.Equal(0, log.Count);
    }

    [Fact]
    public void The_log_keeps_only_the_newest_entries()
    {
        var log = new ActivityLog(_file);
        for (var i = 0; i < ActivityLog.MaxEntries + 20; i++)
            log.Add(new ActivityEntry { AppId = "a" + i, AppName = "A", Kind = ActivityKind.Installed });

        Assert.Equal(ActivityLog.MaxEntries, log.Recent(int.MaxValue).Count);
        Assert.Equal("a" + (ActivityLog.MaxEntries + 19), log.Recent(1)[0].AppId);
    }

    [Theory]
    [InlineData(ActivityKind.Updated, "0.3.0", "0.3.1", true, null, "Porta 0.3.0 → 0.3.1", "Updated automatically")]
    [InlineData(ActivityKind.Updated, "0.3.0", "0.3.1", false, "Setup was busy.", "Porta 0.3.0 → 0.3.1", "Update failed: Setup was busy.")]
    [InlineData(ActivityKind.Installed, null, "0.3.1", false, null, "Porta 0.3.1", "Installed")]
    [InlineData(ActivityKind.UpdatedItself, "1.0.9200", "1.0.9201", false, null, "Porta 1.0.9200 → 1.0.9201", "Updated outside Integra")]
    [InlineData(ActivityKind.Uninstalled, "0.3.1", null, false, null, "Porta 0.3.1", "Uninstalled")]
    public void Entries_read_in_plain_words(ActivityKind kind, string? from, string? to, bool automatic, string? error, string headline, string description)
    {
        var e = new ActivityEntry { AppName = "Porta", Kind = kind, From = from, To = to, Automatic = automatic, Error = error };

        Assert.Equal(headline, e.Headline);
        Assert.Equal(description, e.Description);
    }

    [Fact]
    public void Diagnostics_list_recent_activity_without_failure_reasons()
    {
        var report = DiagnosticReport.Build("0.5.1", DateTimeOffset.Now, null, Array.Empty<DiagnosticApp>(), new[]
        {
            new ActivityEntry { AppName = "VLC media player", Kind = ActivityKind.Updated, To = "3.0.22", Error = @"C:\Users\me\x.exe is locked" },
        });

        Assert.Contains("Recent activity:", report);
        Assert.Contains("VLC media player 3.0.22: Update failed", report);
        Assert.DoesNotContain(@"C:\Users", report);
    }
}
