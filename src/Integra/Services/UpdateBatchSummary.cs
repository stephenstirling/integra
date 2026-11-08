namespace Integra.Services;

/// <summary>Formats the final result of a sequential Update All operation.</summary>
public static class UpdateBatchSummary
{
    public static string Format(int succeeded, int failed)
    {
        if (succeeded < 0) throw new ArgumentOutOfRangeException(nameof(succeeded));
        if (failed < 0) throw new ArgumentOutOfRangeException(nameof(failed));

        var total = succeeded + failed;
        if (failed == 0)
            return total == 1 ? "Update completed successfully." : $"All {total} updates completed successfully.";

        var successText = succeeded == 1 ? "1 succeeded" : $"{succeeded} succeeded";
        var failureText = failed == 1 ? "1 failed" : $"{failed} failed";
        return $"Update batch finished: {successText}, {failureText}.";
    }
}
