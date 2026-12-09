namespace Integra.Services;

/// <summary>
/// Holds forwarded application activations until the UI shell has finished initializing.
/// Queueing and the transition to ready are synchronized so an activation cannot be lost
/// between the startup drain and the first live dispatch.
/// </summary>
public sealed class StartupActivationQueue<T>
{
    private readonly object _gate = new();
    private readonly Queue<T> _pending = new();
    private bool _isReady;

    /// <summary>
    /// Queues an activation while startup is in progress.
    /// Returns false once the consumer is ready and should dispatch it immediately.
    /// </summary>
    public bool TryQueue(T activation)
    {
        lock (_gate)
        {
            if (_isReady) return false;
            _pending.Enqueue(activation);
            return true;
        }
    }

    /// <summary>
    /// Atomically marks the consumer ready and returns all activations queued so far in arrival order.
    /// Any later activation observes the ready state and can be dispatched immediately.
    /// </summary>
    public IReadOnlyList<T> MarkReadyAndDrain()
    {
        lock (_gate)
        {
            _isReady = true;
            var pending = _pending.ToArray();
            _pending.Clear();
            return pending;
        }
    }
}
