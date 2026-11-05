namespace Integra.Services;

/// <summary>Folder patterns with * inside folder names, for checking that a program has finished setting itself up.</summary>
public static class PathGlob
{
    public static bool DirectoryExists(string pattern)
    {
        var expanded = Environment.ExpandEnvironmentVariables(pattern).Replace('/', Path.DirectorySeparatorChar);
        var parts = expanded.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return false;

        // Keep the drive or root segment (C:, or a leading separator) as the starting folder.
        var rooted = expanded.StartsWith(Path.DirectorySeparatorChar) ? Path.DirectorySeparatorChar.ToString() : "";
        var current = new List<string> { rooted.Length > 0 ? rooted + parts[0] : parts[0] + (parts[0].EndsWith(':') ? Path.DirectorySeparatorChar.ToString() : "") };
        if (parts[0].Contains('*')) return false; // the first segment must be literal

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
            if (next.Count == 0) return false;
            current = next;
        }
        return current.Any(Directory.Exists);
    }
}
