namespace Integra.Services;

/// <summary>
/// At sign-in Windows starts many programs at once, so Integra's update checks wait about a minute there instead of
/// competing with them. Opening Integra's window ends the wait: someone looking at it wants to see the updates.
/// </summary>
public sealed class SignInWait(TimeSpan length)
{
    public static readonly TimeSpan AtSignIn = TimeSpan.FromSeconds(60);

    private readonly TaskCompletionSource _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public TimeSpan Length { get; } = length;

    /// <summary>
    /// A quiet start (--minimized: Windows sign-in, or the installer after an automatic update) waits. A start by hand,
    /// or one that opens the Updates page, checks at once.
    /// </summary>
    public static SignInWait For(IEnumerable<string> startArguments, bool opensUpdates)
    {
        var arguments = startArguments.ToList();
        bool quiet = arguments.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase))
            && !opensUpdates && !AppLaunchArguments.RequestsUpdates(string.Join(" ", arguments));
        return new SignInWait(quiet ? AtSignIn : TimeSpan.Zero);
    }

    /// <summary>Starts the checks now.</summary>
    public void End() => _ended.TrySetResult();

    public Task WaitAsync() => Length <= TimeSpan.Zero ? Task.CompletedTask : Task.WhenAny(_ended.Task, Task.Delay(Length));
}
