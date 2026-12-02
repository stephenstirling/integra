namespace Integra.Services;

/// <summary>
/// Spaces out automatic attempts to install the same Integra release after failures, so a broken
/// installer asset or an expired token is not re-downloaded on every timer tick.
/// Failures are tracked per version: a newer release starts with a clean slate.
/// </summary>
public sealed class SelfUpdateBackoff
{
    private static readonly TimeSpan[] Delays = { TimeSpan.FromHours(1), TimeSpan.FromHours(6), TimeSpan.FromHours(24) };

    private string? _version;
    private int _failures;
    private DateTimeOffset _retryAfter;

    /// <summary>Consecutive failures for <paramref name="version"/>; 0 for any other version.</summary>
    public int FailuresFor(string version) => string.Equals(_version, version, StringComparison.OrdinalIgnoreCase) ? _failures : 0;

    public bool ShouldAttempt(string version, DateTimeOffset now) =>
        FailuresFor(version) == 0 || now >= _retryAfter;

    public void RecordFailure(string version, DateTimeOffset now)
    {
        _failures = FailuresFor(version) + 1;
        _version = version;
        _retryAfter = now + Delays[Math.Min(_failures, Delays.Length) - 1];
    }

    public void Reset()
    {
        _version = null;
        _failures = 0;
    }
}
