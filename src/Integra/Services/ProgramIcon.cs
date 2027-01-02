using System.Runtime.InteropServices;

namespace Integra.Services;

/// <summary>
/// The largest picture inside a program file's own icon, exactly as stored. Windows' thumbnails draw an icon smaller than
/// the size asked for as a tiny picture in a frame, so Integra reads the program file itself. The program is never run.
/// </summary>
public static class ProgramIcon
{
    /// <summary>A one-picture .ico file and its width in pixels, or null when the program has no icon.</summary>
    public static (byte[] Ico, int Size)? Largest(string exe)
    {
        const uint asDataFile = 0x2, asImageResource = 0x20;
        var module = LoadLibraryEx(exe, IntPtr.Zero, asDataFile | asImageResource);
        if (module == IntPtr.Zero) return null;
        try
        {
            byte[]? group = null;
            // The first icon is the one Windows shows for the program.
            EnumResourceNames(module, GroupIcon, (m, type, name, _) => { group = Read(m, type, name); return false; }, IntPtr.Zero);
            if (group is null || LargestInGroup(group) is not { } best) return null;
            var picture = Read(module, Icon, best.Id);
            return picture is null ? null : (OnePictureIco(group.AsSpan(best.Entry, 12), picture), best.Size);
        }
        finally { FreeLibrary(module); }
    }

    /// <summary>The entry with the most pixels, then the most colours. A stored width of 0 means 256.</summary>
    public static (int Entry, int Size, ushort Id)? LargestInGroup(byte[] group)
    {
        if (group.Length < 6) return null;
        (int Entry, int Size, ushort Id)? best = null;
        int bestBits = 0;
        for (int i = 0, at = 6; i < BitConverter.ToUInt16(group, 4) && at + 14 <= group.Length; i++, at += 14)
        {
            int size = group[at] == 0 ? 256 : group[at], bits = BitConverter.ToUInt16(group, at + 6);
            if (best is { } b && (size < b.Size || size == b.Size && bits <= bestBits)) continue;
            best = (at, size, BitConverter.ToUInt16(group, at + 12));
            bestBits = bits;
        }
        return best;
    }

    private static byte[] OnePictureIco(ReadOnlySpan<byte> entry, byte[] picture)
    {
        var ico = new byte[22 + picture.Length];
        ico[2] = 1;                                              // an icon
        ico[4] = 1;                                              // with one picture
        entry[..8].CopyTo(ico.AsSpan(6));                        // width, height, colours, planes, bits
        BitConverter.TryWriteBytes(ico.AsSpan(14), picture.Length);
        BitConverter.TryWriteBytes(ico.AsSpan(18), 22);
        picture.CopyTo(ico, 22);
        return ico;
    }

    private static byte[]? Read(IntPtr module, IntPtr type, IntPtr name)
    {
        var found = FindResource(module, name, type);
        if (found == IntPtr.Zero) return null;
        var data = LockResource(LoadResource(module, found));
        if (data == IntPtr.Zero) return null;
        var bytes = new byte[SizeofResource(module, found)];
        Marshal.Copy(data, bytes, 0, bytes.Length);
        return bytes;
    }

    private static readonly IntPtr Icon = 3, GroupIcon = 14;

    private delegate bool EnumNames(IntPtr module, IntPtr type, IntPtr name, IntPtr param);
    [DllImport("kernel32", EntryPoint = "LoadLibraryExW", CharSet = CharSet.Unicode)] private static extern IntPtr LoadLibraryEx(string file, IntPtr reserved, uint flags);
    [DllImport("kernel32")] private static extern bool FreeLibrary(IntPtr module);
    [DllImport("kernel32", EntryPoint = "EnumResourceNamesW")] private static extern bool EnumResourceNames(IntPtr module, IntPtr type, EnumNames each, IntPtr param);
    [DllImport("kernel32", EntryPoint = "FindResourceW")] private static extern IntPtr FindResource(IntPtr module, IntPtr name, IntPtr type);
    [DllImport("kernel32")] private static extern IntPtr LoadResource(IntPtr module, IntPtr resource);
    [DllImport("kernel32")] private static extern IntPtr LockResource(IntPtr resource);
    [DllImport("kernel32")] private static extern int SizeofResource(IntPtr module, IntPtr resource);
}
