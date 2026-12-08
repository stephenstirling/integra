using Xunit;
using Integra.Services;

namespace Integra.Tests;

public sealed class StartupDiagnosticsTests
{
    [Fact]
    public void InitializeAndWrite_CreateLocalStartupTrace()
    {
        var directory = Path.Combine(Path.GetTempPath(), "Integra.Tests", Guid.NewGuid().ToString("N"));
        try
        {
            StartupDiagnostics.Initialize(directory);
            StartupDiagnostics.Write("Test lifecycle event.");

            var log = File.ReadAllText(Path.Combine(directory, "startup.log"));
            Assert.Contains("Process starting.", log);
            Assert.Contains("Test lifecycle event.", log);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }
}
