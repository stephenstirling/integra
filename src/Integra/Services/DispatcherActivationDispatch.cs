namespace Integra.Services;

/// <summary>
/// Wraps dispatch to a UI dispatcher so rejected work and failures inside dispatched callbacks
/// are recorded instead of disappearing silently.
/// </summary>
public static class DispatcherActivationDispatch
{
    /// <summary>
    /// Attempts to enqueue an activation callback.
    /// Returns false and reports the failure if the dispatcher rejects the callback or throws.
    /// Exceptions raised when the callback executes are also reported.
    /// </summary>
    public static bool TryEnqueue(
        Func<Action, bool> enqueue,
        Action callback,
        Action<string, Exception?> reportFailure)
    {
        ArgumentNullException.ThrowIfNull(enqueue);
        ArgumentNullException.ThrowIfNull(callback);
        ArgumentNullException.ThrowIfNull(reportFailure);

        bool accepted;
        try
        {
            accepted = enqueue(() =>
            {
                try { callback(); }
                catch (Exception exception)
                {
                    reportFailure("A dispatched activation callback failed.", exception);
                }
            });
        }
        catch (Exception exception)
        {
            reportFailure("The UI dispatcher threw while accepting an activation callback.", exception);
            return false;
        }

        if (!accepted)
        {
            reportFailure("The UI dispatcher rejected an activation callback; the activation could not be delivered.", null);
            return false;
        }

        return true;
    }
}
