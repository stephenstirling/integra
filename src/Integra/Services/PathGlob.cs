namespace Integra.Services;

/// <summary>Folder patterns with * inside folder names, for checking that a program has finished setting itself up.</summary>
public static class PathGlob
{
    public static bool DirectoryExists(string pattern) => Directories(pattern).Count > 0;

    /// <summary>The existing file matching the pattern (environment variables and * in folder names allowed) in the newest
    /// versioned folder: app-1.0.10000 counts as newer than app-1.0.9999.</summary>
    public static string? FindFile(string pattern)
    {
        var expanded = Environment.ExpandEnvironmentVariables(pattern).Replace('/', Path.DirectorySeparatorChar);
        var dir = Path.GetDirectoryName(expanded);
        var file = Path.GetFileName(expanded);
        if (string.IsNullOrEmpty(dir) || file.Length == 0) return null;
        return Directories(dir).OrderBy(d => d, VersionedNameComparer.Instance)
            .Select(d => Path.Combine(d, file)).LastOrDefault(File.Exists);
    }

    /// <summary>
    /// Whether <paramref name="relativeFile"/> exists inside the newest folder matching <paramref name="folderPattern"/> that has
    /// the file's parent folder. Null when no such folder exists, so "can't tell" differs from "missing". Used for Vencord: Discord
    /// keeps its previous app-* folder for a while after updating, and only the newest one is what runs.
    /// </summary>
    public static bool? ExistsInNewest(string folderPattern, string relativeFile)
    {
        var parent = Path.GetDirectoryName(relativeFile) ?? "";
        var newest = Directories(folderPattern)
            .Where(d => parent.Length == 0 || Directory.Exists(Path.Combine(d, parent)))
            .OrderBy(d => d, VersionedNameComparer.Instance)
            .LastOrDefault();
        return newest is null ? null : File.Exists(Path.Combine(newest, relativeFile));
    }

    private static List<string> Directories(string pattern)
    {
        var expanded = Environment.ExpandEnvironmentVariables(pattern).Replace('/', Path.DirectorySeparatorChar);
        var parts = expanded.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || parts[0].Contains('*')) return new();

        var rooted = expanded.StartsWith(Path.DirectorySeparatorChar) ? Path.DirectorySeparatorChar.ToString() : "";
        var current = new List<string> { rooted.Length > 0 ? rooted + parts[0] : parts[0] + (parts[0].EndsWith(':') ? Path.DirectorySeparatorChar.ToString() : "") };

        foreach (var part in parts.Skip(1))
        {
            var next = new List<string>();
            foreach (var dir in current)
            {
                if (!Directory.Exists(dir)) continue;
                if (part.Contains('*'))
                {
                    try { next.AddRange(Directory.EnumerateDirectories(dir, part, SearchOption.TopDirectoryOnly)); } catch { /* unreadable folder */ }
                }
                else
                {
                    var path = Path.Combine(dir, part);
                    if (Directory.Exists(path)) next.Add(path);
                }
            }
            current = next;
            if (current.Count == 0) return current;
        }
        return current.Where(Directory.Exists).ToList();
    }
}

/// <summary>Orders names by their numbers as numbers ("app-1.0.9999" before "app-1.0.10000"), the rest case-insensitively.</summary>
public sealed class VersionedNameComparer : IComparer<string>
{
    public static readonly VersionedNameComparer Instance = new();

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;
        int i = 0, j = 0;
        while (i < x.Length && j < y.Length)
        {
            if (char.IsAsciiDigit(x[i]) && char.IsAsciiDigit(y[j]))
            {
                int si = i, sj = j;
                while (i < x.Length && char.IsAsciiDigit(x[i])) i++;
                while (j < y.Length && char.IsAsciiDigit(y[j])) j++;
                var a = x[si..i].TrimStart('0');
                var b = y[sj..j].TrimStart('0');
                if (a.Length != b.Length) return a.Length.CompareTo(b.Length);
                var byDigits = string.CompareOrdinal(a, b);
                if (byDigits != 0) return byDigits;
                continue;
            }
            var c = char.ToUpperInvariant(x[i]).CompareTo(char.ToUpperInvariant(y[j]));
            if (c != 0) return c;
            i++; j++;
        }
        return (x.Length - i).CompareTo(y.Length - j);
    }
}
