using System.Text.Json;

namespace Integra.Services;

/// <summary>Everything Integra stores lives under %LOCALAPPDATA%\Integra. Nothing is written elsewhere.</summary>
public static class AppPaths
{
    public static string Root { get; internal set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Integra");

    public static string SettingsFile => Path.Combine(Root, "settings.json");
    public static string InstalledFile => Path.Combine(Root, "installed.json");
    /// <summary>The one copy of installed.json, used when that file is missing or damaged.</summary>
    public static string InstalledBackupFile => Path.Combine(Root, "installed.backup.json");
    public static string TokenFile => Path.Combine(Root, "github-token.bin");
    /// <summary>Logos the person adds themselves, named &lt;app id&gt;.png.</summary>
    public static string Icons => Path.Combine(Root, "Icons");
    public static string Tools => Path.Combine(Root, "Tools");
    public static string Downloads => Path.Combine(Root, "Downloads");
    public static string Apps => Path.Combine(Root, "Apps");

    public static string AssetsDir => Path.Combine(AppContext.BaseDirectory, "Assets");

    /// <summary>Maps the catalog's ms-appx:///Assets/... icon address to a file next to Integra.exe.</summary>
    public static string ResolveAsset(string uriOrRelative)
    {
        const string prefix = "ms-appx:///";
        var rel = uriOrRelative.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? uriOrRelative[prefix.Length..]
            : uriOrRelative;
        return Path.Combine(AppContext.BaseDirectory, rel.Replace('/', Path.DirectorySeparatorChar));
    }
}

/// <summary>
/// Small JSON file helper: tolerant reads, atomic writes. Windows refuses to replace a file while another program has it open
/// (Arca reads installed.json). Such a save is tried again for two seconds without holding up the window, then logged and
/// kept: it is tried again with the next save, every half minute, and as Integra closes.
/// </summary>
public static class JsonFile
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(2), Pause = TimeSpan.FromMilliseconds(20);
    /// <summary>How long a save that kept failing rests before it is tried again by itself. Shorter in tests.</summary>
    internal static TimeSpan Rest = TimeSpan.FromSeconds(30);

    private static readonly object Gate = new();
    /// <summary>The newest text of each file that isn't on disk yet, by path.</summary>
    private static readonly Dictionary<string, string> Waiting = new(StringComparer.OrdinalIgnoreCase);
    private static bool _retrying;

    public static T Load<T>(string path, Func<T> fallback) => TryLoad<T>(path, out var value) ? value : fallback();

    /// <summary>False when the file is missing, damaged or held by another program for too long; the last two are logged.</summary>
    public static bool TryLoad<T>(string path, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out T? value)
    {
        value = default;
        try
        {
            if (ReadText(path) is not { } text) return false;
            value = JsonSerializer.Deserialize<T>(text, Options);
            if (value is null) StartupDiagnostics.Write($"{Path.GetFileName(path)} is empty.");
        }
        catch (Exception ex)
        {
            // A damaged settings file must never stop the app from starting.
            StartupDiagnostics.Write($"Couldn't read {Path.GetFileName(path)} ({ex.GetType().Name}).");
        }
        return value is not null;
    }

    /// <summary>Null when there is no such file. A file another program holds is waited for: taken as empty, the next save would wipe it.</summary>
    private static string? ReadText(string path)
    {
        var until = Environment.TickCount64 + (long)Patience.TotalMilliseconds;
        while (true)
        {
            lock (Gate) if (Waiting.TryGetValue(path, out var unsaved)) return unsaved;
            try
            {
                using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
                return reader.ReadToEnd();
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return null; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && Environment.TickCount64 < until) { Thread.Sleep(Pause); }
        }
    }

    public static void Save<T>(string path, T value)
    {
        lock (Gate)
        {
            try { Waiting[path] = JsonSerializer.Serialize(value, Options); }
            catch (Exception ex)
            {
                StartupDiagnostics.Write($"Couldn't prepare {Path.GetFileName(path)} for saving ({ex.GetType().Name}).");
                return;
            }
            if (TryWriteAll() || _retrying) return;
            _retrying = true;
        }
        _ = Task.Run(RetryAsync);
    }

    /// <summary>Waits up to two seconds for saves that haven't reached the disk. Called as Integra closes. False if any is left.</summary>
    public static bool Flush()
    {
        var until = Environment.TickCount64 + (long)Patience.TotalMilliseconds;
        while (true)
        {
            lock (Gate)
            {
                if (TryWriteAll()) return true;
                if (Environment.TickCount64 >= until) { LogWaiting("Integra is closing"); return false; }
            }
            Thread.Sleep(Pause);
        }
    }

    private static async Task RetryAsync()
    {
        bool logged = false;
        while (true)
        {
            var until = Environment.TickCount64 + (long)Patience.TotalMilliseconds;
            do
            {
                await Task.Delay(Pause).ConfigureAwait(false);
                lock (Gate)
                {
                    if (!TryWriteAll()) continue;
                    _retrying = false;
                    if (logged) StartupDiagnostics.Write("The files that couldn't be saved earlier are saved now.");
                    return;
                }
            }
            while (Environment.TickCount64 < until);
            if (!logged) lock (Gate) LogWaiting("Integra keeps trying");
            logged = true;
            await Task.Delay(Rest).ConfigureAwait(false);
        }
    }

    private static void LogWaiting(string what)
    {
        foreach (var path in Waiting.Keys) StartupDiagnostics.Write($"Couldn't save {Path.GetFileName(path)}: Windows refused for 2 seconds, perhaps because another program is reading it. {what}.");
    }

    /// <summary>Writes every waiting file. True when none is left. Call with the gate held.</summary>
    private static bool TryWriteAll()
    {
        foreach (var (path, text) in Waiting.ToList())
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var tmp = path + ".tmp";
                using (var file = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    file.Write(System.Text.Encoding.UTF8.GetBytes(text));
                    file.Flush(flushToDisk: true); // so a power cut can't leave an empty file under the real name
                }
                File.Move(tmp, path, overwrite: true);
                Waiting.Remove(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return Waiting.Count == 0;
    }
}
