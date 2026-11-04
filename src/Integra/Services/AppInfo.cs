using System.Reflection;

namespace Integra.Services;

public static class AppInfo
{
    public const string Name = "Integra";
    public const string Repository = "stephenstirling/integra";
    public const string RepositoryUrl = "https://github.com/" + Repository;

    /// <summary>The version stamped into the exe at build time (from the release tag), e.g. "0.1.0".</summary>
    public static string Version { get; } = ReadVersion();

    public static string UserAgent => $"Integra/{Version} (+{RepositoryUrl})";

    private static string ReadVersion()
    {
        var v = typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0";
        var plus = v.IndexOf('+');   // drop the "+commit" a plain build adds
        return plus >= 0 ? v[..plus] : v;
    }
}
