using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Integra.Models;

namespace Integra.Services;

/// <summary>A program running now. <paramref name="Path"/> is null when Windows won't say where it runs from.</summary>
public sealed record RunningProgram(int Id, string Name, string? Path);

/// <summary>The app is open, so its files weren't touched. <see cref="AskedToClose"/>: Integra asked it to close and it stayed.</summary>
public sealed class AppRunningException(string name, bool askedToClose) : UserFacingException(askedToClose
    ? $"{name} is still open. It may be asking you to save, or running by the clock. Close it there, then try again. Nothing was changed."
    : $"{name} is running, so it wasn't updated. Close it, then try again.")
{
    public bool AskedToClose { get; } = askedToClose;
}

/// <summary>
/// Whether an app is running, looked at just before its files are replaced. For Stephen Stirling's apps that means a program
/// with the app's name anywhere, or any program at all from its folder: Scripta's helpers use its files too. For a
/// third-party app it means its own program from its own folder, since its folder may hold a service that always runs.
/// </summary>
public static class RunningApps
{
    /// <summary>What is running now. Replaced in tests, so they never see or close the person's own programs.</summary>
    internal static Func<IReadOnlyList<RunningProgram>> List = ListPrograms;

    /// <summary>How long an app gets to close after it was asked.</summary>
    internal static TimeSpan CloseLimit = TimeSpan.FromSeconds(15);

    public static bool IsRunning(CatalogEntry entry, InstallRecord? record) => Of(entry, record).Count > 0;

    public static IReadOnlyList<RunningProgram> Of(CatalogEntry entry, InstallRecord? record)
    {
        if (record?.Kind == InstallKind.Tool || entry.Tool is not null) return Array.Empty<RunningProgram>();
        var names = new[] { record?.ExeName, entry.Detect?.ExeName, SelfUpdatingApps.ExeName(entry) }
            .Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => Path.GetFileNameWithoutExtension(n!))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var folder = Folder(entry, record);
        return List().Where(p =>
        {
            var named = names.Contains(p.Name);
            var inside = folder is not null && p.Path is not null && IsInside(p.Path, folder);
            return entry.IsThirdParty ? named && (inside || folder is null || p.Path is null) : named || inside;
        }).ToList();
    }

    /// <summary>The folder that is the app's alone, or null when it isn't known or is shared with other programs.</summary>
    internal static string? Folder(CatalogEntry entry, InstallRecord? record)
    {
        if (entry.IsThirdParty && SelfUpdatingApps.InstallFolder(entry) is { Length: > 0 } own) return own;
        if (record?.Path is not { Length: > 0 } path) return null;
        try
        {
            path = Path.GetFullPath(path);
            var portable = Path.Combine(AppPaths.Apps, entry.Id);
            if (IsInside(path, portable)) return portable; // every version Integra keeps
            // For a Windows package the record holds the folder itself.
            var folder = Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(path) : path;
            return folder is null || IsShared(folder) ? null : folder;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
    }

    private static bool IsShared(string folder)
    {
        var plain = Path.TrimEndingDirectorySeparator(folder);
        if (Path.GetPathRoot(plain) is { } root && plain.Length <= root.Length) return true;
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        return plain.Equals(windows, StringComparison.OrdinalIgnoreCase) || IsInside(plain, windows) || new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), local, Path.Combine(local, "Programs"),
        }.Any(f => plain.Equals(f, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsInside(string path, string folder) => folder.Length > 0 &&
        path.StartsWith(Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Asks the app to close: with its own stop command, or else as clicking its window's X does. True once nothing of it
    /// runs any more. Nothing is ever force-closed.
    /// </summary>
    public static async Task<bool> CloseAsync(CatalogEntry entry, InstallRecord? record, CancellationToken ct)
    {
        var running = Of(entry, record);
        if (running.Count == 0) return true;
        var command = record?.StopCommand is { Length: > 0 } own ? own : entry.StopCommand;
        if (command.Length > 0 && record?.Path is { Length: > 0 } path)
        {
            if (Directory.Exists(path)) PackagedApp.Start(path, ReleaseManifest.ParseStopCommand(command, record.ExeName ?? ""));
            else await AppStopper.StopAsync(path, command, ct).ConfigureAwait(false);
        }
        else
        {
            // Only windows of this very copy: a program that merely has the same name is somebody else's to close.
            var folder = Folder(entry, record);
            foreach (var program in running.Where(p => folder is not null && p.Path is not null && IsInside(p.Path, folder)))
            {
                try { using var process = Process.GetProcessById(program.Id); process.CloseMainWindow(); }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { /* already gone */ }
            }
        }

        var clock = Stopwatch.StartNew();
        while (IsRunning(entry, record))
        {
            if (clock.Elapsed >= CloseLimit) return false;
            await Task.Delay(200, ct).ConfigureAwait(false);
        }
        return true;
    }

    internal static IReadOnlyList<RunningProgram> ListPrograms()
    {
        var found = new List<RunningProgram>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                if (process.Id == Environment.ProcessId || process.Id <= 4) continue;
                try { found.Add(new RunningProgram(process.Id, process.ProcessName, PathOf(process.Id))); }
                catch (InvalidOperationException) { /* it closed meanwhile */ }
            }
        }
        return found;
    }

    /// <summary>Asks for no more than the name, so it also works for a program running as administrator.</summary>
    private static string? PathOf(int id)
    {
        var handle = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, id);
        if (handle == IntPtr.Zero) return null;
        try
        {
            var text = new StringBuilder(1024);
            var length = text.Capacity;
            return QueryFullProcessImageName(handle, 0, text, ref length) ? text.ToString() : null;
        }
        finally { CloseHandle(handle); }
    }

    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(int access, bool inherit, int id);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int length);
}

/// <summary>Starts an app installed as a Windows package (Capta) with switches; its .exe can't be relied on to start by itself.</summary>
internal static class PackagedApp
{
    /// <summary>"Name_1.2.3.0_x64__hash", the package's folder name, is "Name_hash!App" to Windows.</summary>
    internal static string? Id(string folder)
    {
        var parts = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)).Split('_');
        return parts.Length == 5 && parts[0].Length > 0 && parts[4].Length > 0 ? $"{parts[0]}_{parts[4]}!App" : null;
    }

    /// <summary>Replaced in tests, whose stand-in isn't a real package.</summary>
    internal static Action<string, IReadOnlyList<string>?> Start = Activate;

    private static void Activate(string folder, IReadOnlyList<string>? switches)
    {
        if (switches is not { Count: > 0 } || Id(folder) is not { } id) return;
        try { ((IApplicationActivationManager)new ApplicationActivationManager()).ActivateApplication(id, string.Join(" ", switches), 2 /* no error window */, out _); }
        catch (Exception ex) when (ex is COMException or InvalidCastException or UnauthorizedAccessException) { /* it stays open, and the person is told */ }
    }

    [ComImport, Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C")]
    private class ApplicationActivationManager;

    [ComImport, Guid("2e941141-7f97-4756-ba1d-9decde894a3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IApplicationActivationManager
    {
        [PreserveSig] int ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string id, [MarshalAs(UnmanagedType.LPWStr)] string arguments, int options, out int processId);
    }
}
