using Integra.Services;
using Xunit;

namespace Integra.Tests;

public sealed class DispatcherActivationDispatchTests
{
    [Fact]
    public void AcceptedCallbackRunsAndReturnsTrue()
    {
        Action? queued = null;
        var failures = new List<(string Message, Exception? Exception)>();
        var invoked = false;

        var accepted = DispatcherActivationDispatch.TryEnqueue(
            callback => { queued = callback; return true; },
            () => invoked = true,
            (message, exception) => failures.Add((message, exception)));

        Assert.True(accepted);
        Assert.NotNull(queued);
        Assert.False(invoked);
        queued!();
        Assert.True(invoked);
        Assert.Empty(failures);
    }

    [Fact]
    public void RejectedCallbackReturnsFalseAndReportsFailure()
    {
        var failures = new List<(string Message, Exception? Exception)>();

        var accepted = DispatcherActivationDispatch.TryEnqueue(
            _ => false,
            () => { },
            (message, exception) => failures.Add((message, exception)));

        Assert.False(accepted);
        var failure = Assert.Single(failures);
        Assert.Contains("rejected", failure.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Null(failure.Exception);
    }

    [Fact]
    public void DispatcherExceptionReturnsFalseAndReportsException()
    {
        var expected = new InvalidOperationException("dispatcher unavailable");
        var failures = new List<(string Message, Exception? Exception)>();

        var accepted = DispatcherActivationDispatch.TryEnqueue(
            _ => throw expected,
            () => { },
            (message, exception) => failures.Add((message, exception)));

        Assert.False(accepted);
        var failure = Assert.Single(failures);
        Assert.Same(expected, failure.Exception);
    }

    [Fact]
    public void CallbackExceptionIsReportedWhenQueuedWorkRuns()
    {
        var failures = new List<(string Message, Exception? Exception)>();
        Action? queued = null;
        var expected = new InvalidOperationException("activation failed");

        var accepted = DispatcherActivationDispatch.TryEnqueue(
            callback => { queued = callback; return true; },
            () => throw expected,
            (message, exception) => failures.Add((message, exception)));

        Assert.True(accepted);
        queued!();

        var failure = Assert.Single(failures);
        Assert.Contains("callback failed", failure.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Same(expected, failure.Exception);
    }
}
