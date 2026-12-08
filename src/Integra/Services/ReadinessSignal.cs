using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;

namespace Integra.Services;

/// <summary>
/// Exposes a same-user named-pipe handshake so launchers can distinguish a running process
/// from an Integra instance whose UI has finished initializing.
/// </summary>
public sealed class ReadinessSignal : IDisposable
{
    public const string PingRequest = "PING";
    public const string StartingResponse = "STARTING";
    private readonly string _pipeName;
    private readonly CancellationTokenSource _cancellation = new();
    private int _started;
    private int _isReady;

    public ReadinessSignal(string? pipeName = null)
    {
        _pipeName = string.IsNullOrWhiteSpace(pipeName) ? CreatePipeName() : pipeName;
    }

    /// <summary>The per-user pipe name a launcher connects to.</summary>
    public static string DefaultPipeName => CreatePipeName();

    /// <summary>Starts accepting readiness requests. Call once from the primary process.</summary>
    public void Start()
    {
        if (Interlocked.Exchange(ref _started, 1) != 0) return;
        StartupDiagnostics.Write($"Starting readiness endpoint. Pipe={_pipeName}.");
        _ = Task.Run(() => ListenAsync(_cancellation.Token));
    }

    /// <summary>Marks Integra ready after its main window and activation shell are initialized.</summary>
    public void MarkReady()
    {
        if (Interlocked.Exchange(ref _isReady, 1) == 0)
            StartupDiagnostics.Write("Integra readiness signal changed to READY.");
    }

    private async Task ListenAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(
                    _pipeName,
                    PipeDirection.InOut,
                    maxNumberOfServerInstances: 1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

                await server.WaitForConnectionAsync(cancellationToken);
                using var reader = new StreamReader(server, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, bufferSize: 1024, leaveOpen: true);
                await using var writer = new StreamWriter(server, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), bufferSize: 1024, leaveOpen: true)
                {
                    AutoFlush = true
                };

                using var requestTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                requestTimeout.CancelAfter(TimeSpan.FromSeconds(3));
                var request = await reader.ReadLineAsync(requestTimeout.Token);
                var response = request == PingRequest
                    ? Volatile.Read(ref _isReady) == 1
                        ? $"READY\t{Environment.ProcessId}\t{AppInfo.Version}"
                        : StartingResponse
                    : "ERROR";

                await writer.WriteLineAsync(response);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (OperationCanceledException)
            {
                // A client connected but did not finish its request. Release the single-instance pipe for the next client.
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (cancellationToken.IsCancellationRequested) break;
                StartupDiagnostics.RecordException("Readiness pipe connection failed", ex);
                try { await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken); }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { break; }
            }
            catch (Exception ex)
            {
                if (cancellationToken.IsCancellationRequested) break;
                StartupDiagnostics.RecordException("Readiness endpoint failed", ex);
                try { await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken); }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { break; }
            }
        }
    }

    private static string CreatePipeName()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(profile))
            profile = Environment.UserDomainName + "\\" + Environment.UserName;

        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(profile)))[..24];
        return "Integra.Readiness." + hash;
    }

    public void Dispose()
    {
        _cancellation.Cancel();
        _cancellation.Dispose();
    }
}
