using System.Security.Cryptography;
using System.Text;
using Integra.Models;

namespace Integra.Services;

/// <summary>
/// The optional GitHub access token that lets Integra read private repositories of the author's own apps.
/// Stored encrypted for the current Windows user (DPAPI) and sent only to api.github.com, only for suite apps.
/// </summary>
public static class GitHubAccess
{
    private static string? _cached;
    private static bool _loaded;

    /// <summary>Tests only: replaces DPAPI.</summary>
    internal static Func<byte[], byte[]> Protect = b => ProtectedData.Protect(b, null, DataProtectionScope.CurrentUser);
    internal static Func<byte[], byte[]> Unprotect = b => ProtectedData.Unprotect(b, null, DataProtectionScope.CurrentUser);

    public static bool HasToken => Load() is not null;

    public static void Save(string token)
    {
        token = token.Trim();
        if (token.Length == 0 || token.Any(char.IsWhiteSpace)) throw new UserFacingException("That doesn't look like a GitHub token.");
        Directory.CreateDirectory(AppPaths.Root);
        File.WriteAllBytes(AppPaths.TokenFile, Protect(Encoding.UTF8.GetBytes(token)));
        _cached = token;
        _loaded = true;
    }

    public static void Remove()
    {
        try { if (File.Exists(AppPaths.TokenFile)) File.Delete(AppPaths.TokenFile); } catch { /* best effort */ }
        _cached = null;
        _loaded = true;
    }

    private static string? Load()
    {
        if (_loaded) return _cached;
        _loaded = true;
        try
        {
            if (File.Exists(AppPaths.TokenFile))
                _cached = Encoding.UTF8.GetString(Unprotect(File.ReadAllBytes(AppPaths.TokenFile)));
        }
        catch { _cached = null; /* unreadable (another Windows user, damaged file): behave as if no token was saved */ }
        return _cached;
    }

    /// <summary>Token for a file already known to belong to a suite app (the release was read with it).</summary>
    internal static string? TokenForApi() => Load();

    internal static void ForgetCacheForTests() { _cached = null; _loaded = false; }

    /// <summary>The token to use for this app, or null. Never for third-party apps or apps hosted elsewhere.</summary>
    public static string? TokenFor(CatalogEntry entry) =>
        entry.IsThirdParty || entry.IsVideoLan ? null : Load();

    /// <summary>The token is attached only to requests for api.github.com over https.</summary>
    public static bool MayAttachTo(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttps && uri.Host.Equals("api.github.com", StringComparison.OrdinalIgnoreCase);
}
