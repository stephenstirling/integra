using Integra.Services;
using Xunit;

namespace Integra.Tests;

public class SelfUpdateBackoffTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Fresh_version_is_attempted()
    {
        Assert.True(new SelfUpdateBackoff().ShouldAttempt("1.2.0", T0));
    }

    [Fact]
    public void Failure_blocks_retries_until_the_delay_passes()
    {
        var backoff = new SelfUpdateBackoff();
        backoff.RecordFailure("1.2.0", T0);

        Assert.False(backoff.ShouldAttempt("1.2.0", T0.AddMinutes(59)));
        Assert.True(backoff.ShouldAttempt("1.2.0", T0.AddHours(1)));
    }

    [Fact]
    public void Delay_grows_and_caps_at_a_day()
    {
        var backoff = new SelfUpdateBackoff();
        backoff.RecordFailure("1.2.0", T0);
        backoff.RecordFailure("1.2.0", T0);
        Assert.False(backoff.ShouldAttempt("1.2.0", T0.AddHours(5)));
        Assert.True(backoff.ShouldAttempt("1.2.0", T0.AddHours(6)));

        for (var i = 0; i < 5; i++) backoff.RecordFailure("1.2.0", T0);
        Assert.False(backoff.ShouldAttempt("1.2.0", T0.AddHours(23)));
        Assert.True(backoff.ShouldAttempt("1.2.0", T0.AddHours(24)));
        Assert.Equal(7, backoff.FailuresFor("1.2.0"));
    }

    [Fact]
    public void A_newer_version_starts_clean()
    {
        var backoff = new SelfUpdateBackoff();
        backoff.RecordFailure("1.2.0", T0);

        Assert.True(backoff.ShouldAttempt("1.2.1", T0));
        Assert.Equal(0, backoff.FailuresFor("1.2.1"));
    }

    [Fact]
    public void Reset_allows_an_immediate_retry()
    {
        var backoff = new SelfUpdateBackoff();
        backoff.RecordFailure("1.2.0", T0);
        backoff.Reset();

        Assert.True(backoff.ShouldAttempt("1.2.0", T0));
    }
}

public class AutoUpdateGateTests
{
    [Fact]
    public void Running_app_must_wait()
    {
        Assert.True(AutoUpdateGate.MustWaitForExit("Ocula.exe", name => name == "Ocula.exe"));
    }

    [Fact]
    public void Closed_app_can_be_updated()
    {
        Assert.False(AutoUpdateGate.MustWaitForExit("Ocula.exe", _ => false));
    }

    [Fact]
    public void Restartable_background_app_never_waits()
    {
        Assert.False(AutoUpdateGate.MustWaitForExit("Porta.exe", _ => true, canRestart: true));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Unknown_executable_is_not_treated_as_running(string? exe)
    {
        Assert.False(AutoUpdateGate.MustWaitForExit(exe, _ => true));
    }
}
