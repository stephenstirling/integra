using System.Text.Json;

namespace Integra.Services;

/// <summary>Everything Integra stores lives under %LOCALAPPDATA%\Integra. Nothing is written elsewhere.</summary>
public static class AppPaths
{
    public static string Root { get; internal set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Integra");

    public static string SettingsFile => Path.Combine(Root, "settings.json");
    public static string InstalledFile => Path.Combine(Root, "installed.json");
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

/// <summary>Small JSON file helper: tolerant reads, atomic writes.</summary>
public static class JsonFile
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    public static T Load<T>(string path, Func<T> fallback)
    {
        try
        {
            if (!File.Exists(path)) return fallback();
            using var s = File.OpenRead(path);
            return JsonSerializer.Deserialize<T>(s, Options) ?? fallback();
        }
        catch
        {
            // A damaged settings file must never stop the app from starting.
            return fallback();
        }
    }

    public static void Save<T>(string path, T value)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(value, Options));
            File.Move(tmp, path, overwrite: true);
        }
        catch
        {
            // Losing a settings write is better than crashing; the next change tries again.
        }
    }
}
