using Integra.Services;
using Xunit;

namespace Integra.Tests;

public sealed class StartupActivationQueueTests
{
    [Fact]
    public void QueuesActivationsUntilReadyAndDrainsInArrivalOrder()
    {
        var queue = new StartupActivationQueue<string>();

        Assert.True(queue.TryQueue("first"));
        Assert.True(queue.TryQueue("second"));

        Assert.Equal(new[] { "first", "second" }, queue.MarkReadyAndDrain());
    }

    [Fact]
    public void ActivationsAfterReadyAreNotQueued()
    {
        var queue = new StartupActivationQueue<string>();
        Assert.Empty(queue.MarkReadyAndDrain());

        Assert.False(queue.TryQueue("live activation"));
        Assert.Empty(queue.MarkReadyAndDrain());
    }

    [Fact]
    public void ProcessingContinuesAfterOneQueuedActivationThrows()
    {
        var queue = new StartupActivationQueue<string>();
        queue.TryQueue("first");
        queue.TryQueue("broken");
        queue.TryQueue("last");

        var processed = new List<string>();
        var failures = new List<(string Activation, Exception Exception)>();

        var count = queue.MarkReadyAndProcess(
            activation =>
            {
                if (activation == "broken") throw new InvalidOperationException("activation failed");
                processed.Add(activation);
            },
            (activation, exception) => failures.Add((activation, exception)));

        Assert.Equal(3, count);
        Assert.Equal(new[] { "first", "last" }, processed);
        var failure = Assert.Single(failures);
        Assert.Equal("broken", failure.Activation);
        Assert.Equal("activation failed", failure.Exception.Message);
        Assert.False(queue.TryQueue("after ready"));
    }

    [Fact]
    public void MarkReadyAndProcessDoesNotHoldQueueLockWhileInvokingCallbacks()
    {
        var queue = new StartupActivationQueue<string>();
        queue.TryQueue("first");

        var processed = new List<string>();
        queue.MarkReadyAndProcess(
            activation =>
            {
                processed.Add(activation);
                Assert.False(queue.TryQueue("nested activation"));
            },
            (_, _) => { });

        Assert.Equal(new[] { "first" }, processed);
    }

    [Fact]
    public async Task ConcurrentActivationsAreEitherQueuedOrLeftForLiveDispatch()
    {
        var queue = new StartupActivationQueue<int>();
        var live = new System.Collections.Concurrent.ConcurrentBag<int>();

        var producers = Task.Run(() =>
            Parallel.For(0, 2000, activation =>
            {
                if (!queue.TryQueue(activation)) live.Add(activation);
            }));

        var startup = queue.MarkReadyAndDrain();
        await producers;

        var delivered = startup.Concat(live).ToArray();
        Assert.Equal(2000, delivered.Length);
        Assert.Equal(2000, delivered.Distinct().Count());
        Assert.Equal(Enumerable.Range(0, 2000), delivered.OrderBy(value => value));
    }

    [Fact]
    public void RepeatedReadyTransitionDoesNotReplayPreviouslyDrainedActivations()
    {
        var queue = new StartupActivationQueue<string>();
        Assert.True(queue.TryQueue("startup activation"));

        Assert.Equal(new[] { "startup activation" }, queue.MarkReadyAndDrain());
        Assert.Empty(queue.MarkReadyAndDrain());
    }
}
