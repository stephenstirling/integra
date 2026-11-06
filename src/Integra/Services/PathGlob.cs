namespace Integra.Services;

/// <summary>Folder patterns with * inside folder names, for checking that a program has finished setting itself up.</summary>
public static class PathGlob
{
    public static bool DirectoryExists(string pattern) => Directories(pattern).Count > 0;

    /// <summary>The first existing file matching the pattern (environment variables and * in folder names allowed); the last match in name order wins, so versioned folders pick the newest.</summary>
    public static string? FindFile(string pattern)
    {
        var expanded = Environment.ExpandEnvironmentVariables(pattern).Replace('/', Path.DirectorySeparatorChar);
        var dir = Path.GetDirectoryName(expanded);
        var file = Path.GetFileName(expanded);
        if (string.IsNullOrEmpty(dir) || file.Length == 0) return null;
        return Directories(dir).OrderBy(d => d, StringComparer.OrdinalIgnoreCase)
            .Select(d => Path.Combine(d, file)).LastOrDefault(File.Exists);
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
