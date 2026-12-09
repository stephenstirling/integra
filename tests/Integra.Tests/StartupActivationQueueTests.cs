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
    public void RepeatedReadyTransitionDoesNotReplayPreviouslyDrainedActivations()
    {
        var queue = new StartupActivationQueue<string>();
        Assert.True(queue.TryQueue("startup activation"));

        Assert.Equal(new[] { "startup activation" }, queue.MarkReadyAndDrain());
        Assert.Empty(queue.MarkReadyAndDrain());
    }
}
