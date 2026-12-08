using System.IO.Pipes;
using System.Text;
using Integra.Services;
using Xunit;

namespace Integra.Tests;

public sealed class ReadinessSignalTests
{
    [Fact]
    public async Task EndpointReportsStartingThenReadyToSameUserClient()
    {
        var pipeName = "Integra.Tests.Readiness." + Guid.NewGuid().ToString("N");
        using var signal = new ReadinessSignal(pipeName);
        signal.Start();

        var starting = await SendRequestAsync(pipeName, ReadinessSignal.PingRequest);
        Assert.Equal(ReadinessSignal.StartingResponse, starting);

        signal.MarkReady();

        var ready = await SendRequestAsync(pipeName, ReadinessSignal.PingRequest);
        Assert.StartsWith($"READY\t{Environment.ProcessId}\t", ready);
    }

    private static async Task<string?> SendRequestAsync(string pipeName, string request)
    {
        await using var client = new NamedPipeClientStream(
            ".",
            pipeName,
            PipeDirection.InOut,
            PipeOptions.Asynchronous);

        await client.ConnectAsync(5000);
        using var reader = new StreamReader(client, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, bufferSize: 1024, leaveOpen: true);
        await using var writer = new StreamWriter(client, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), bufferSize: 1024, leaveOpen: true)
        {
            AutoFlush = true
        };

        await writer.WriteLineAsync(request);
        return await reader.ReadLineAsync();
    }
}
