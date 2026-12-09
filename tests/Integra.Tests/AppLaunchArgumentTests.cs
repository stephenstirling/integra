using Integra;
using Xunit;

namespace Integra.Tests;

public sealed class AppLaunchArgumentTests
{
    [Theory]
    [InlineData("--updates", true)]
    [InlineData("--updates --minimized", true)]
    [InlineData("--quit", false)]
    [InlineData("--minimized", false)]
    [InlineData("", false)]
    public void Updates_switch_is_detected_without_matching_other_arguments(string arguments, bool expected)
    {
        Assert.Equal(expected, AppLaunchArguments.RequestsUpdates(arguments));
    }
}
