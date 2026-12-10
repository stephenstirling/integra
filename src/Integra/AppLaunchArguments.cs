namespace Integra;

/// <summary>Recognizes the small set of launch requests forwarded to an existing Integra instance.</summary>
public static class AppLaunchArguments
{
    public static bool RequestsUpdates(string? arguments) =>
        (arguments ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Any(argument => argument.Trim('"').Equals("--updates", StringComparison.OrdinalIgnoreCase));
}
