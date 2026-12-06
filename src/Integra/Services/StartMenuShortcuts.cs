using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using Integra.Models;

namespace Integra.Services;

/// <summary>
/// Start menu shortcuts for the portable apps Integra installs, and for Integra itself. Windows Search, the Start menu
/// and Porta list apps from the Start menu (shell:AppsFolder), so a zip-installed app without a shortcut can't be found
/// by name. Shortcuts go in the person's own Programs folder and are only ever replaced or removed when they point
/// into Integra's apps folder, so a shortcut someone made themselves is left alone.
/// </summary>
public static class StartMenuShortcuts
{
    private static string Programs => Environment.GetFolderPath(Environment.SpecialFolder.Programs);

    /// <summary>
    /// Points each installed portable app's shortcut at its current version (the folder changes with every update) and
    /// removes the shortcut of one that is no longer installed. Failures are logged and skipped.
    /// </summary>
    public static void Sync(IEnumerable<(string Name, InstallRecord? Record)> apps)
    {
        foreach (var (name, record) in apps)
        {
            var link = Path.Combine(Programs, SafeFileName(name) + ".lnk");
            try
            {
                if (record is { Kind: InstallKind.Portable, IsDetected: false, Path: { Length: > 0 } exe } && File.Exists(exe))
                {
                    var current = File.Exists(link) ? TargetOf(link) : null;
                    if (current is not null && SamePath(current, exe)) continue;
                    if (File.Exists(link) && (current is null || !IsUnder(current, AppPaths.Apps))) continue; // not ours
                    Create(link, exe, name);
                }
                else if (File.Exists(link) && TargetOf(link) is { } old && IsUnder(old, AppPaths.Apps))
                {
                    File.Delete(link);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException or ArgumentException)
            {
                System.Diagnostics.Debug.WriteLine($"Start menu shortcut for {name}: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Adds an Integra shortcut when setup's own one (Programs\Integra\Integra.lnk) and any other are missing, for example
    /// after Integra was copied in by an update rather than installed.
    /// </summary>
    public static void EnsureIntegra(string exe)
    {
        try
        {
            var group = Path.Combine(Programs, "Integra", "Integra.lnk");
            var top = Path.Combine(Programs, "Integra.lnk");
            if (File.Exists(group) || File.Exists(top) || !File.Exists(exe)) return;
            Create(top, exe, "Integra");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException or ArgumentException)
        {
            System.Diagnostics.Debug.WriteLine("Start menu shortcut for Integra: " + ex.Message);
        }
    }

    /// <summary>A name Windows accepts as a file name; characters it refuses become spaces.</summary>
    internal static string SafeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Select(c => invalid.Contains(c) ? ' ' : c).ToArray()).Trim().TrimEnd('.');
        return cleaned.Length == 0 ? "App" : cleaned;
    }

    internal static bool IsUnder(string path, string folder)
    {
        var full = Path.GetFullPath(path);
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
        return full.StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    private static void Create(string link, string exe, string name)
    {
        var shell = (IShellLinkW)new ShellLink();
        try
        {
            shell.SetPath(exe);
            shell.SetWorkingDirectory(Path.GetDirectoryName(exe)!);
            shell.SetIconLocation(exe, 0);
            shell.SetDescription(name);
            // Written beside the final name and moved over it, so a failed save never leaves a broken shortcut.
            var temp = link + ".new";
            ((IPersistFile)shell).Save(temp, true);
            File.Move(temp, link, overwrite: true);
        }
        finally
        {
            Marshal.FinalReleaseComObject(shell);
        }
    }

    private static string? TargetOf(string link)
    {
        var shell = (IShellLinkW)new ShellLink();
        try
        {
            ((IPersistFile)shell).Load(link, 0);
            var buffer = new StringBuilder(1024);
            shell.GetPath(buffer, buffer.Capacity, IntPtr.Zero, 0);
            return buffer.Length > 0 ? buffer.ToString() : null;
        }
        catch (COMException)
        {
            return null;
        }
        finally
        {
            Marshal.FinalReleaseComObject(shell);
        }
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink { }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int maxPath, IntPtr findData, uint flags);
        void GetIDList(out IntPtr idList);
        void SetIDList(IntPtr idList);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int maxName);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int maxPath);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int maxPath);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        void GetHotkey(out short hotkey);
        void SetHotkey(short hotkey);
        void GetShowCmd(out int showCmd);
        void SetShowCmd(int showCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder iconPath, int maxIconPath, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string iconPath, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
        void Resolve(IntPtr hwnd, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }
}
