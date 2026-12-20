using System.Diagnostics;
using Integra.Models;

namespace Integra.Services;

/// <summary>Where an app that updates itself (Discord, Chrome, Steam…) stands against the newest version Integra found.</summary>
public enum SelfUpdateState
{
    /// <summary>Not an app that updates itself, or a tool such as Vencord: Integra's usual update logic applies.</summary>
    None,
    UpToDate,
    /// <summary>The app has downloaded its own update; restarting it finishes the job.</summary>
    UpdateReady,
    /// <summary>A newer version exists, nothing is downloaded yet, and winget can install it.</summary>
    UpdateAvailable,
    /// <summary>A newer version exists, nothing is downloaded yet, and only the app itself can update.</summary>
    WillUpdateItself,
    /// <summary>The installed or the newest version isn't known, so Integra can't say either way.</summary>
    Unknown,
}

/// <summary>
/// Reads the signs an app that updates itself leaves when it has downloaded an update it hasn't started yet, and closes such
/// an app politely to finish it. Only apps whose catalog entry names a <see cref="CatalogEntry.PendingUpdate"/> sign are
/// looked at; for the others (Epic, Steam, Battle.net, the NVIDIA app) there is no reliable sign, so only versions count.
/// </summary>
public static class SelfUpdatingApps
{
    /// <summary>Discord (Squirrel): each version lives in an app-1.2.3 folder beside Update.exe; a newer folder than the running one is waiting.</summary>
    public const string AppFolders = "appFolders";
    /// <summary>Chrome: the new version waits as new_chrome.exe beside chrome.exe until Chrome restarts.</summary>
    public const string NewExe = "newExe";

    /// <summary>
    /// The row's state. Versions are compared like with like (VersionMatch): two that are numbered differently, such as
    /// Epic's own 0.139.0 and winget's 1.3.210.0, count as Unknown, never as an update or as up to date.
    /// </summary>
    public static SelfUpdateState Decide(string? installed, string? latest, string? staged, bool hasWinget)
    {
        if (staged is { Length: > 0 }) return SelfUpdateState.UpdateReady;
        return VersionMatch.Compare(installed, latest) switch
        {
            VersionVerdict.UpToDate => SelfUpdateState.UpToDate,
            VersionVerdict.Newer => hasWinget ? SelfUpdateState.UpdateAvailable : SelfUpdateState.WillUpdateItself,
            _ => SelfUpdateState.Unknown,
        };
    }

    /// <summary>
    /// The version the app has downloaded but isn't running yet, or null when nothing is waiting or there's no reliable sign.
    /// <paramref name="runningPaths"/> lists the program files of the running copies of an exe; <paramref name="fileVersion"/>
    /// reads a program file's version. Both default to asking Windows; tests pass their own.
    /// </summary>
    public static string? FindStaged(CatalogEntry entry, Func<string, IReadOnlyList<string>>? runningPaths = null, Func<string, string?>? fileVersion = null)
    {
        try
        {
            return entry.PendingUpdate switch
            {
                AppFolders => FromAppFolders(entry, runningPaths ?? RunningPaths),
                NewExe => FromNewExe(entry, fileVersion ?? FileVersion),
                _ => null,
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The folder the app's launcher lives in (Discord's %LOCALAPPDATA%\Discord), or "" when it has none.</summary>
    public static string InstallFolder(CatalogEntry entry) =>
        entry.LaunchPath.Length > 0 ? Path.GetDirectoryName(Environment.ExpandEnvironmentVariables(entry.LaunchPath)) ?? "" : "";

    /// <summary>The app's own program file name, from its first detection path (Discord.exe).</summary>
    public static string ExeName(CatalogEntry entry) => Path.GetFileName(entry.Detect?.ExePaths.FirstOrDefault() ?? "");

    private static string? FromAppFolders(CatalogEntry entry, Func<string, IReadOnlyList<string>> runningPaths)
    {
        var root = InstallFolder(entry);
        var exe = ExeName(entry);
        if (root.Length == 0 || exe.Length == 0 || !Directory.Exists(root)) return null;

        var onDisk = Directory.EnumerateDirectories(root, "app-*")
            .Where(dir => File.Exists(Path.Combine(dir, exe)))
            .Select(FolderVersion)
            .Where(v => v is not null)
            .ToList();
        var running = runningPaths(exe)
            .Select(Path.GetDirectoryName)
            .Where(dir => dir is not null && string.Equals(Path.GetDirectoryName(dir), root.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
            .Select(dir => FolderVersion(dir!))
            .Where(v => v is not null)
            .ToList();
        // Not running: Update.exe starts the newest folder next time, so nothing is waiting on a restart.
        if (onDisk.Count == 0 || running.Count == 0) return null;

        var newest = onDisk.MaxBy(v => v!.Value.Parsed)!.Value;
        var current = running.MaxBy(v => v!.Value.Parsed)!.Value;
        return newest.Parsed > current.Parsed ? newest.Text : null;
    }

    private static (string Text, Version Parsed)? FolderVersion(string dir)
    {
        var name = Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar));
        if (!name.StartsWith("app-", StringComparison.OrdinalIgnoreCase)) return null;
        var text = name[4..];
        return VersionUtil.TryParse(text, out var v) ? (text, v) : null;
    }

    private static string? FromNewExe(CatalogEntry entry, Func<string, string?> fileVersion)
    {
        foreach (var pattern in entry.Detect?.ExePaths ?? Array.Empty<string>())
        {
            var exe = Environment.ExpandEnvironmentVariables(pattern);
            if (exe.Contains('*') || !File.Exists(exe)) continue;
            var waiting = Path.Combine(Path.GetDirectoryName(exe)!, "new_" + Path.GetFileName(exe));
            if (!File.Exists(waiting)) continue;
            var next = fileVersion(waiting);
            if (VersionUtil.IsNewer(next, fileVersion(exe))) return VersionUtil.Clean(next!);
        }
        return null;
    }

    /// <summary>
    /// Asks every copy of <paramref name="exeName"/> running from <paramref name="folder"/> to close, as clicking its window's X
    /// does, and waits up to <paramref name="wait"/> for them to exit. Nothing is ever force-closed: false means it is still
    /// running (an app that hides in the notification area when its window closes, as Discord does by default, has to be
    /// quit from there).
    /// </summary>
    public static async Task<bool> CloseAsync(string exeName, string folder, TimeSpan wait, CancellationToken ct = default)
    {
        foreach (var process in Matching(exeName, folder))
        {
            using (process)
            {
                try { process.CloseMainWindow(); }
                catch (InvalidOperationException) { /* already gone */ }
            }
        }
        return await WaitForExitAsync(exeName, folder, wait, ct);
    }

    public static async Task<bool> WaitForExitAsync(string exeName, string folder, TimeSpan wait, CancellationToken ct = default)
    {
        var until = DateTime.UtcNow + wait;
        while (IsRunningFrom(exeName, folder))
        {
            if (DateTime.UtcNow >= until) return false;
            await Task.Delay(500, ct);
        }
        return true;
    }

    public static bool IsRunningFrom(string exeName, string folder) => RunningPaths(exeName).Any(path => IsInside(path, folder));

    private static bool IsInside(string path, string folder) =>
        folder.Length > 0 && path.StartsWith(folder.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private static List<Process> Matching(string exeName, string folder)
    {
        var found = new List<Process>();
        foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exeName)))
        {
            if (PathOf(process) is { } path && IsInside(path, folder)) found.Add(process);
            else process.Dispose();
        }
        return found;
    }

    private static IReadOnlyList<string> RunningPaths(string exeName)
    {
        var paths = new List<string>();
        foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exeName)))
        {
            using (process)
                if (PathOf(process) is { } path) paths.Add(path);
        }
        return paths;
    }

    private static string? PathOf(Process process)
    {
        try { return process.MainModule?.FileName; }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { return null; }
    }

    private static string? FileVersion(string path)
    {
        var info = FileVersionInfo.GetVersionInfo(path);
        return info.ProductVersion is { Length: > 0 } product ? product : info.FileVersion;
    }
}
