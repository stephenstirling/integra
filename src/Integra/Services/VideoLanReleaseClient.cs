using System.Net.Http;
using System.Text.RegularExpressions;
using Integra.Models;

namespace Integra.Services;

/// <summary>
/// Release lookup for VLC, which VideoLAN publishes on its own download server rather than as GitHub releases.
/// Only the 64-bit installer is offered, and only with the SHA-256 that get.videolan.org publishes beside it:
/// the file may come from a mirror, so the checksum is what makes it trustworthy.
/// </summary>
public static class VideoLanReleaseClient
{
    public const string ListingUrl = "https://get.videolan.org/vlc/last/win64/";
    public const string ProjectUrl = "https://www.videolan.org/vlc/";

    private static readonly Regex InstallerLink = new(@"href=""(?<file>vlc-(?<version>\d+(?:\.\d+){1,3})-win64\.exe)""", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex Hash = new(@"\b[0-9a-fA-F]{64}\b", RegexOptions.Compiled);

    private static HttpClient Http = CreateClient();

    internal static void UseHandlerForTests(HttpMessageHandler handler)
    {
        Http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        Http.DefaultRequestHeaders.UserAgent.ParseAdd(AppInfo.UserAgent);
    }

    internal static void ResetNetworkForTests() => Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true }) { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(AppInfo.UserAgent);
        return client;
    }

    /// <summary>The first request goes to VideoLAN's own hosts only; mirrors are reached by redirect after that.</summary>
    public static bool IsOfficialHost(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttps &&
        (uri.Host.Equals("get.videolan.org", StringComparison.OrdinalIgnoreCase) ||
         uri.Host.Equals("download.videolan.org", StringComparison.OrdinalIgnoreCase));

    /// <summary>The newest installer named in a directory listing, with its checksum. Null when the listing has no 64-bit installer.</summary>
    internal static ReleaseInfo? Parse(string listingHtml, string? checksumText)
    {
        Match? best = null;
        Version bestVersion = new(0, 0, 0);
        foreach (Match m in InstallerLink.Matches(listingHtml))
        {
            if (!VersionUtil.TryParse(m.Groups["version"].Value, out var v)) continue;
            if (best is null || v > bestVersion) { best = m; bestVersion = v; }
        }
        if (best is null) return null;

        var file = best.Groups["file"].Value;
        var version = best.Groups["version"].Value;
        var hash = checksumText is null ? null : Hash.Match(checksumText) is { Success: true } h ? h.Value.ToLowerInvariant() : null;

        return new ReleaseInfo
        {
            Tag = version,
            Version = version,
            HtmlUrl = ProjectUrl,
            LinkIsWebsite = true,
            Assets = new[]
            {
                new ReleaseAsset { Name = file, Url = ListingUrl + file, Sha256 = hash, MirrorsAllowed = true },
            },
        };
    }

    public static async Task<ReleaseInfo?> GetLatestAsync(CancellationToken ct = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            using var listing = await Http.GetAsync(ListingUrl, timeout.Token).ConfigureAwait(false);
            if (!listing.IsSuccessStatusCode)
                throw new UserFacingException($"VideoLAN's download server answered with an error ({(int)listing.StatusCode}).");
            var html = await listing.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);

            var release = Parse(html, null);
            if (release is null) return null;

            string? checksum = null;
            using (var sum = await Http.GetAsync(release.Assets[0].Url + ".sha256", timeout.Token).ConfigureAwait(false))
                if (sum.IsSuccessStatusCode) checksum = await sum.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);

            return Parse(html, checksum);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new UserFacingException("VideoLAN's download server didn't answer in time. Check the connection and try again.");
        }
        catch (HttpRequestException ex)
        {
            throw new UserFacingException("Couldn't reach VideoLAN's download server. Check the internet connection.", ex);
        }
    }
}
