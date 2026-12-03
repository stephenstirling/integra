using Integra.Models;
using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Sockets;

namespace Integra.Services;

public enum CheckProblemKind
{
    /// <summary>Windows couldn't look up github.com: no internet, or the network's address lookup (DNS) isn't answering.</summary>
    NameLookup,
    /// <summary>The connection itself failed.</summary>
    Offline,
    Timeout,
    /// <summary>GitHub's allowance of checks for this internet connection (or token) is used up.</summary>
    RateLimited,
    TokenRejected,
    /// <summary>GitHub answered with an error of its own.</summary>
    ServerError,
}

/// <summary>A release check that failed for a reason Integra can name, so the window can say what to do about it.</summary>
public sealed class CheckFailedException : UserFacingException
{
    public CheckProblemKind Kind { get; }
    /// <summary>When GitHub said checks will work again (rate limits only); null when it didn't say.</summary>
    public DateTimeOffset? RetryAt { get; }

    public CheckFailedException(CheckProblemKind kind, string message, DateTimeOffset? retryAt = null, Exception? inner = null)
        : base(message, inner!)
    {
        Kind = kind;
        RetryAt = retryAt;
    }
}

/// <summary>Turns failed checks into one plain explanation and decides when to try again.</summary>
public static class CheckProblems
{
    public static CheckFailedException FromHttp(HttpRequestException ex)
    {
        var socket = FindSocketError(ex);
        return socket is SocketError.HostNotFound or SocketError.TryAgain or SocketError.NoData
            ? new CheckFailedException(CheckProblemKind.NameLookup, "Windows couldn't look up github.com.", inner: ex)
            : new CheckFailedException(CheckProblemKind.Offline, "Couldn't connect to GitHub.", inner: ex);
    }

    public static CheckFailedException Timeout() =>
        new(CheckProblemKind.Timeout, "GitHub didn't answer in time.");

    /// <summary>
    /// GitHub signals its limit with 429, or with 403 and x-ratelimit-remaining: 0 (a plain 403 is a refusal, not the limit).
    /// It says when the limit resets in x-ratelimit-reset (Unix seconds) or Retry-After (seconds).
    /// </summary>
    public static bool IsRateLimit(int status, HttpResponseHeaders headers) =>
        status == 429 || (status == 403 && (Header(headers, "x-ratelimit-remaining") == "0" || headers.RetryAfter is not null));

    public static DateTimeOffset? ResetTime(HttpResponseHeaders headers, DateTimeOffset now)
    {
        if (long.TryParse(Header(headers, "x-ratelimit-reset"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var unix) && unix > 0)
            return DateTimeOffset.FromUnixTimeSeconds(unix);
        if (headers.RetryAfter?.Delta is { } delta) return now + delta;
        if (headers.RetryAfter?.Date is { } date) return date;
        return null;
    }

    public static CheckFailedException RateLimited(DateTimeOffset? resetAt) =>
        new(CheckProblemKind.RateLimited, "GitHub's limit for checks from this internet connection is used up.", resetAt);

    /// <summary>
    /// One title and message for the window when checks failed. <paramref name="failures"/> pairs each app that failed with its
    /// error; <paramref name="checkedCount"/> is how many apps were checked, so a partial failure is told apart from a total one.
    /// Null when nothing failed.
    /// </summary>
    public static (string Title, string Message)? Summarize(
        IReadOnlyList<(string Name, Exception Error)> failures, int checkedCount, bool hasToken, DateTimeOffset now)
    {
        if (failures.Count == 0) return null;
        var classified = failures.Select(f => f.Error as CheckFailedException).Where(e => e is not null).Select(e => e!).ToList();
        var worst = classified.OrderBy(e => (int)e.Kind).FirstOrDefault();
        var all = failures.Count >= checkedCount;
        var title = all ? "Integra can't check for updates" : "Some update checks didn't work";
        var who = all ? "" : $" (for {NotificationPlanner.JoinNames(failures.Select(f => f.Name).ToList())})";

        var message = worst?.Kind switch
        {
            CheckProblemKind.NameLookup =>
                $"Windows couldn't look up github.com{who}. The internet connection or the network's address lookup (DNS) isn't working; restarting the router often fixes it. Integra tries again by itself.",
            CheckProblemKind.Offline =>
                $"Couldn't connect to GitHub{who}. Check the internet connection. Integra tries again by itself.",
            CheckProblemKind.Timeout =>
                $"GitHub didn't answer in time{who}. Integra tries again by itself.",
            CheckProblemKind.RateLimited =>
                $"GitHub's limit for checks from this internet connection is used up{who}" +
                (worst.RetryAt is { } at && at > now ? $" until {at.ToLocalTime():t}" : "") +
                ". Integra tries again after that." +
                (hasToken ? "" : " Saving a GitHub token in Settings > Private repositories raises the limit."),
            CheckProblemKind.TokenRejected =>
                "GitHub didn't accept the saved access token. Save a new one in Settings > Private repositories, or remove it.",
            CheckProblemKind.ServerError => $"GitHub answered with an error{who}: {worst.Message} Integra tries again later.",
            _ => "Couldn't check: " + string.Join("; ", failures.Select(f => $"{f.Name}: {f.Error.Message}")),
        };
        return (title, message);
    }

    /// <summary>When to try failed checks again: at the rate-limit reset (plus a minute), otherwise in 15 minutes.</summary>
    public static DateTimeOffset RetryAt(IEnumerable<Exception> errors, DateTimeOffset now)
    {
        var resets = errors.OfType<CheckFailedException>().Where(e => e.Kind == CheckProblemKind.RateLimited && e.RetryAt > now)
            .Select(e => e.RetryAt!.Value).ToList();
        return resets.Count > 0 ? resets.Max() + TimeSpan.FromMinutes(1) : now + TimeSpan.FromMinutes(15);
    }

    private static string? Header(HttpResponseHeaders headers, string name) =>
        headers.TryGetValues(name, out var values) ? values.FirstOrDefault() : null;

    private static SocketError? FindSocketError(Exception? ex)
    {
        for (; ex is not null; ex = ex.InnerException)
            if (ex is SocketException s) return s.SocketErrorCode;
        return null;
    }
}
