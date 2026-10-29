using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using Integra.Models;

namespace Integra.Services;

/// <summary>
/// The only network code in Integra. It talks to GitHub's public API for the latest release of each catalog
/// app and downloads that release's files. Nothing about the person or their PC is sent (just the User-Agent).
/// </summary>
public static class GitHubReleaseClient
{
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true })
        {
            // Downloads can be large; API calls use their own short timeout (see GetLatestAsync).
            Timeout = Timeout.InfiniteTimeSpan,
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(AppInfo.UserAgent);
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        client.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
        return client;
    }

    /// <summary>The latest published (non-draft, non-prerelease) release, or null when there is none or the repo is private.</summary>
    public static async Task<ReleaseInfo?> GetLatestAsync(CatalogEntry entry, CancellationToken ct = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));

        var url = $"https://api.github.com/repos/{Uri.EscapeDataString(entry.Owner)}/{Uri.EscapeDataString(entry.Repo)}/releases/latest";
        try
        {
            using var response = await Http.GetAsync(url, timeout.Token).ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.NotFound) return null; // no release yet, or a private repo

            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
                throw new UserFacingException("GitHub's request limit has been reached for now. Try again in a little while.");

            if (!response.IsSuccessStatusCode)
                throw new UserFacingException($"GitHub answered with an error ({(int)response.StatusCode}) for {entry.Name}.");

            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: timeout.Token).ConfigureAwait(false);
            return Parse(doc.RootElement);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new UserFacingException("GitHub didn't answer in time. Check the connection and try again.");
        }
        catch (HttpRequestException ex)
        {
            throw new UserFacingException("Couldn't reach GitHub. Check the internet connection.", ex);
        }
    }

    internal static ReleaseInfo Parse(JsonElement root)
    {
        string Str(JsonElement e, string name) =>
            e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() ?? "" : "";

        var assets = new List<ReleaseAsset>();
        if (root.TryGetProperty("assets", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var a in arr.EnumerateArray())
            {
                // GitHub reports "digest": "sha256:<hex>" for assets; use it to verify the download when present.
                string? sha = null;
                var digest = Str(a, "digest");
                if (digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                    sha = digest[7..].ToLowerInvariant();

                assets.Add(new ReleaseAsset
                {
                    Name = Str(a, "name"),
                    Url = Str(a, "browser_download_url"),
                    Size = a.TryGetProperty("size", out var s) && s.TryGetInt64(out var n) ? n : 0,
                    Sha256 = sha,
                });
            }
        }

        var tag = Str(root, "tag_name");
        return new ReleaseInfo
        {
            Tag = tag,
            Version = VersionUtil.Clean(tag),
            HtmlUrl = Str(root, "html_url"),
            Body = Str(root, "body"),
            Assets = assets,
        };
    }

    private static bool IsAllowedHost(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttps &&
        (uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ||
         uri.Host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase));

    /// <summary>Downloads a release asset to <paramref name="destination"/> and checks its SHA-256 when GitHub gave one.</summary>
    public static async Task DownloadAsync(ReleaseAsset asset, string destination, IProgress<double>? progress, CancellationToken ct)
    {
        if (!Uri.TryCreate(asset.Url, UriKind.Absolute, out var uri) || !IsAllowedHost(uri))
            throw new UserFacingException("The download address isn't a GitHub address, so Integra won't use it.");

        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var part = destination + ".part";

        try
        {
            using var response = await Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            var finalUri = response.RequestMessage?.RequestUri;
            if (finalUri is null || !IsAllowedHost(finalUri))
                throw new UserFacingException("The download was redirected away from GitHub, so Integra stopped it.");

            var total = response.Content.Headers.ContentLength ?? asset.Size;
            using var sha = SHA256.Create();

            await using (var input = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            await using (var output = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                var buffer = new byte[81920];
                long done = 0;
                int read;
                while ((read = await input.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    sha.TransformBlock(buffer, 0, read, null, 0);
                    done += read;
                    if (total > 0) progress?.Report(Math.Min(1.0, (double)done / total));
                }
                sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
            }

            if (asset.Sha256 is not null)
            {
                var actual = Convert.ToHexString(sha.Hash!).ToLowerInvariant();
                if (!string.Equals(actual, asset.Sha256, StringComparison.Ordinal))
                    throw new UserFacingException("The downloaded file doesn't match the checksum GitHub published for it, so it was thrown away.");
            }

            File.Move(part, destination, overwrite: true);
        }
        catch (HttpRequestException ex)
        {
            throw new UserFacingException("The download failed. Check the internet connection and try again.", ex);
        }
        finally
        {
            try { if (File.Exists(part)) File.Delete(part); } catch { /* ignore */ }
        }
    }
}
