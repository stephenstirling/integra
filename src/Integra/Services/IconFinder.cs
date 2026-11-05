using Integra.Models;

namespace Integra.Services;

/// <summary>
/// Finds a logo file for a catalog app: one the person put in %LOCALAPPDATA%\Integra\Icons first, then one
/// shipped in Assets\Apps\brand. Both are named after the app id (vlc.png). Null means "use the catalog icon".
/// </summary>
public static class IconFinder
{
    private static readonly string[] Extensions = { ".png" };

    public static string? Find(CatalogEntry entry, string personalDir, string bundledDir)
    {
        foreach (var dir in new[] { personalDir, bundledDir })
            foreach (var ext in Extensions)
            {
                var path = Path.Combine(dir, entry.Id + ext);
                if (File.Exists(path)) return path;
            }
        return null;
    }
}
