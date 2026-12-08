namespace Integra.Services;

/// <summary>
/// Writes a small, local-only startup trace so failures before the main window is usable can be diagnosed.
/// The log contains lifecycle events and exception details, but never command-line arguments or credentials.
/// </summary>
public static class StartupDiagnostics
{
    private const long MaxLogBytes = 1024 * 1024;
    private static readonly object Gate = new();
    private static string? _logPath;

    public static string LogPath
    {
        get
        {
            lock (Gate)
                return _logPath ?? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Integra", "Logs", "startup.log");
        }
    }

    public static void Initialize(string? logDirectory = null)
    {
        lock (Gate)
        {
            _logPath = Path.Combine(
                logDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Integra", "Logs"),
                "startup.log");
        }
        Write($"Process starting. PID={Environment.ProcessId}; Version={AppInfo.Version}; BaseDirectory={AppContext.BaseDirectory}");
        RegisterGlobalHandlers();
    }

    public static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                var path = _logPath ?? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Integra", "Logs", "startup.log");
                var directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                if (File.Exists(path) && new FileInfo(path).Length >= MaxLogBytes)
                {
                    var previous = path + ".1";
                    File.Delete(previous);
                    File.Move(path, previous);
                }
                File.AppendAllText(path, $"[{DateTimeOffset.Now:O}] {message}{Environment.NewLine}");
                _logPath = path;
            }
        }
        catch
        {
            // Diagnostics must never prevent Integra from starting.
        }
    }

    public static void RecordException(string stage, Exception exception) =>
        Write($"{stage}: {exception}");

    private static void RegisterGlobalHandlers()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception exception)
                RecordException("Unhandled process exception", exception);
            else
                Write($"Unhandled process exception: {args.ExceptionObject}");
        };

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            RecordException("Unobserved task exception", args.Exception);
            args.SetObserved();
        };
    }
}
