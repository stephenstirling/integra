using Integra.Models;

namespace Integra.Services;

/// <summary>
/// The link shown with an update: the release on GitHub, the app's own release notes, or its website. None when the
/// address is missing or isn't https, so an app that isn't on GitHub never offers "View release on GitHub".
/// </summary>
public static class ReleaseLinks
{
    public static string Text(ReleaseInfo? release)
    {
        if (Address(release) is not { } uri) return "";
        if (uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase))
            return uri.AbsolutePath.Contains("/releases", StringComparison.OrdinalIgnoreCase) ? "View release on GitHub" : "View on GitHub";
        return release!.LinkIsWebsite ? "Visit website" : "Release notes";
    }

    public static Uri? Address(ReleaseInfo? release) =>
        Uri.TryCreate(release?.HtmlUrl, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.Host.Length > 0 ? uri : null;

    /// <summary>For a version winget found: its release notes link, the catalog's, or else the app's website.</summary>
    public static (string Url, bool IsWebsite) ForWinget(CatalogEntry entry, string wingetNotesUrl)
    {
        foreach (var notes in new[] { wingetNotesUrl, entry.ReleaseNotes })
            if (IsHttps(notes)) return (notes, false);
        if (IsHttps(entry.Homepage)) return (entry.Homepage, true);
        // An app on GitHub without a homepage: its repository's releases.
        return entry.Owner.Length > 0 && entry.Repo.Length > 0 ? ($"https://github.com/{entry.Owner}/{entry.Repo}/releases", false) : ("", true);
    }

    private static bool IsHttps(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.Host.Length > 0;
}
