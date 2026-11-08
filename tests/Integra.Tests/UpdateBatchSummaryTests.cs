using Integra.Services;
using Xunit;

namespace Integra.Tests;

public sealed class UpdateBatchSummaryTests
{
    [Fact]
    public void Format_ReportsSingleSuccessfulUpdate()
    {
        Assert.Equal("Update completed successfully.", UpdateBatchSummary.Format(1, 0));
    }

    [Fact]
    public void Format_ReportsMultipleSuccessfulUpdates()
    {
        Assert.Equal("All 4 updates completed successfully.", UpdateBatchSummary.Format(4, 0));
    }

    [Fact]
    public void Format_ReportsMixedResults()
    {
        Assert.Equal("Update batch finished: 2 succeeded, 1 failed.", UpdateBatchSummary.Format(2, 1));
    }

    [Fact]
    public void Format_ReportsAllFailures()
    {
        Assert.Equal("Update batch finished: 0 succeeded, 3 failed.", UpdateBatchSummary.Format(0, 3));
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(0, -1)]
    public void Format_RejectsNegativeCounts(int succeeded, int failed)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => UpdateBatchSummary.Format(succeeded, failed));
    }
}
