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
    private static readonly TimeSpan DownloadInactivityTimeout = TimeSpan.FromMinutes(2);
    private static HttpClient Http = CreateClient();

    /// <summary>Tests only: replaces the network so a fake GitHub can be used. The host rules below still apply.</summary>
    internal static void UseHandlerForTests(HttpMessageHandler handler)
    {
        var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(AppInfo.UserAgent);
        Http = client;
    }

    /// <summary>Tests only: goes back to the real network after <see cref="UseHandlerForTests"/>.</summary>
    internal static void ResetNetworkForTests() => Http = CreateClient();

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

        var repoUrl = $"https://api.github.com/repos/{Uri.EscapeDataString(entry.Owner)}/{Uri.EscapeDataString(entry.Repo)}/releases";
        var url = entry.TagPrefix.Length == 0 ? repoUrl + "/latest" : repoUrl + "?per_page=30";
        var token = GitHubAccess.TokenFor(entry);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (token is not null && GitHubAccess.MayAttachTo(request.RequestUri!))
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await Http.SendAsync(request, timeout.Token).ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.Unauthorized && token is not null)
                throw new CheckFailedException(CheckProblemKind.TokenRejected, "GitHub didn't accept the saved access token. Save a new one in Settings.");

            if (response.StatusCode == HttpStatusCode.NotFound) return null; // no release yet, or a private repo

            if (CheckProblems.IsRateLimit((int)response.StatusCode, response.Headers))
                throw CheckProblems.RateLimited(CheckProblems.ResetTime(response.Headers, DateTimeOffset.UtcNow));

            if (!response.IsSuccessStatusCode)
                throw new CheckFailedException(CheckProblemKind.ServerError, $"GitHub answered with an error ({(int)response.StatusCode}) for {entry.Name}.");

            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: timeout.Token).ConfigureAwait(false);
            return entry.TagPrefix.Length == 0 ? Parse(doc.RootElement, "", token is not null) : NewestWithPrefix(doc.RootElement, entry.TagPrefix);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw CheckProblems.Timeout();
        }
        catch (HttpRequestException ex)
        {
            throw CheckProblems.FromHttp(ex);
        }
    }

    /// <summary>
    /// Whether the saved token's account may push to the app's repository (GitHub's "permissions" on the repository).
    /// Only then does Integra look for merged work not yet released and offer Release now; without a token nothing is
    /// asked, and anyone else's token gets false.
    /// </summary>
    public static async Task<bool> CanReleaseAsync(CatalogEntry entry, CancellationToken ct = default)
    {
        if (GitHubAccess.TokenFor(entry) is not { } token) return false;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var url = $"https://api.github.com/repos/{Uri.EscapeDataString(entry.Owner)}/{Uri.EscapeDataString(entry.Repo)}";
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (!GitHubAccess.MayAttachTo(request.RequestUri!)) return false;
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await Http.SendAsync(request, timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return false;
            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: timeout.Token).ConfigureAwait(false);
            return ParseMayPush(doc.RootElement);
        }
        catch (Exception ex) when ((ex is HttpRequestException or OperationCanceledException or JsonException) && !ct.IsCancellationRequested)
        {
            return false;
        }
    }

    internal static bool ParseMayPush(JsonElement repo) =>
        repo.ValueKind == JsonValueKind.Object && repo.TryGetProperty("permissions", out var p) && p.ValueKind == JsonValueKind.Object
        && (p.TryGetProperty("push", out var push) && push.ValueKind == JsonValueKind.True
            || p.TryGetProperty("admin", out var admin) && admin.ValueKind == JsonValueKind.True);

    /// <summary>
    /// How many commits the default branch has that the release tagged <paramref name="tag"/> doesn't: merged work not yet
    /// released. Null when GitHub can't say (no access, tag missing). One small request.
    /// </summary>
    public static async Task<int?> GetUnreleasedCountAsync(CatalogEntry entry, string tag, CancellationToken ct = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var url = $"https://api.github.com/repos/{Uri.EscapeDataString(entry.Owner)}/{Uri.EscapeDataString(entry.Repo)}/compare/{Uri.EscapeDataString(tag)}...HEAD?per_page=1";
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (GitHubAccess.TokenFor(entry) is { } token && GitHubAccess.MayAttachTo(request.RequestUri!))
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await Http.SendAsync(request, timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: timeout.Token).ConfigureAwait(false);
            return ParseAheadBy(doc.RootElement);
        }
        catch (Exception ex) when ((ex is HttpRequestException or OperationCanceledException or JsonException) && !ct.IsCancellationRequested)
        {
            return null;
        }
    }

    internal static int? ParseAheadBy(JsonElement compare) =>
        compare.TryGetProperty("ahead_by", out var a) && a.TryGetInt32(out var n) && n >= 0 ? n : null;

    public enum ReleaseStart { Started, NeedsToken, NoPermission, NoWorkflow, Failed }

    /// <summary>Name of the workflow in each of Stephen Stirling's app repositories that releases what main has merged (run by hand only).</summary>
    public const string ReleaseWorkflow = "nightly-release.yml";

    public static string ReleaseWorkflowPage(CatalogEntry entry) =>
        $"https://github.com/{entry.Owner}/{entry.Repo}/actions/workflows/{ReleaseWorkflow}";

    /// <summary>
    /// Starts the app's release workflow on main now. Needs the saved token to have
    /// "Actions: Read and write" on that repository; without it the caller sends the person to the workflow's page.
    /// </summary>
    public static async Task<ReleaseStart> StartReleaseAsync(CatalogEntry entry, CancellationToken ct = default)
    {
        if (entry.IsThirdParty || GitHubAccess.TokenFor(entry) is not { } token) return ReleaseStart.NeedsToken;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var url = $"https://api.github.com/repos/{Uri.EscapeDataString(entry.Owner)}/{Uri.EscapeDataString(entry.Repo)}/actions/workflows/{ReleaseWorkflow}/dispatches";
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent("{\"ref\":\"main\"}", System.Text.Encoding.UTF8, "application/json"),
            };
            if (!GitHubAccess.MayAttachTo(request.RequestUri!)) return ReleaseStart.NeedsToken;
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await Http.SendAsync(request, timeout.Token).ConfigureAwait(false);
            return ClassifyDispatch((int)response.StatusCode);
        }
        catch (Exception ex) when ((ex is HttpRequestException or OperationCanceledException) && !ct.IsCancellationRequested)
        {
            return ReleaseStart.Failed;
        }
    }

    /// <summary>
    /// 204 started. 401, 403 and 404 mean the token may not run workflows there: GitHub answers 404 for what a token can't
    /// see, so a missing workflow looks the same and is reported with it. 422 means the workflow can't be started by hand.
    /// </summary>
    internal static ReleaseStart ClassifyDispatch(int status) => status switch
    {
        204 or 200 => ReleaseStart.Started,
        401 or 403 or 404 => ReleaseStart.NoPermission,
        422 => ReleaseStart.NoWorkflow,
        _ => ReleaseStart.Failed,
    };

    /// <summary>The newest published, non-draft, non-prerelease release whose tag starts with <paramref name="prefix"/>. GitHub lists newest first.</summary>
    internal static ReleaseInfo? NewestWithPrefix(JsonElement releases, string prefix)
    {
        if (releases.ValueKind != JsonValueKind.Array) return null;
        foreach (var r in releases.EnumerateArray())
        {
            var tag = r.TryGetProperty("tag_name", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() ?? "" : "";
            var draft = r.TryGetProperty("draft", out var d) && d.ValueKind == JsonValueKind.True;
            var pre = r.TryGetProperty("prerelease", out var p) && p.ValueKind == JsonValueKind.True;
            if (draft || pre || !tag.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            if (!VersionUtil.TryParse(tag[prefix.Length..], out _)) continue;
            return Parse(r, prefix);
        }
        return null;
    }

    internal static ReleaseInfo Parse(JsonElement root, string tagPrefix = "", bool viaApi = false)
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
                    ApiUrl = Str(a, "url"),
                    ViaApi = viaApi,
                });
            }
        }

        var tag = Str(root, "tag_name");
        return new ReleaseInfo
        {
            Tag = tag,
            Version = VersionUtil.Clean(tagPrefix.Length > 0 && tag.StartsWith(tagPrefix, StringComparison.OrdinalIgnoreCase) ? tag[tagPrefix.Length..] : tag),
            HtmlUrl = Str(root, "html_url"),
            Body = Str(root, "body"),
            Assets = assets,
        };
    }

    /// <summary>
    /// Opens a release file. A file read with the access token goes through GitHub's API: the token is sent to
    /// api.github.com only, and the redirect GitHub answers with (a short-lived signed address) is followed without it.
    /// </summary>
    private static async Task<HttpResponseMessage> OpenAssetAsync(ReleaseAsset asset, Uri uri, CancellationToken ct)
    {
        var token = asset.ViaApi && Uri.TryCreate(asset.ApiUrl, UriKind.Absolute, out var api) && GitHubAccess.MayAttachTo(api) ? GitHubAccess.TokenForApi() : null;
        if (token is null)
            return await Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);

        using var noRedirect = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = Timeout.InfiniteTimeSpan };
        noRedirect.DefaultRequestHeaders.UserAgent.ParseAdd(AppInfo.UserAgent);
        using var first = new HttpRequestMessage(HttpMethod.Get, asset.ApiUrl);
        first.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        first.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/octet-stream"));
        var reply = await noRedirect.SendAsync(first, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (reply.StatusCode is HttpStatusCode.Redirect or HttpStatusCode.Found or HttpStatusCode.TemporaryRedirect or HttpStatusCode.SeeOther && reply.Headers.Location is { } next)
        {
            reply.Dispose();
            if (!next.IsAbsoluteUri || !IsAllowedHost(next))
                throw new UserFacingException("GitHub redirected the download somewhere Integra doesn't trust, so it stopped.");
            return await Http.GetAsync(next, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        }
        return reply;
    }

    private static bool IsAllowedHost(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttps &&
        (uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ||
         uri.Host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Downloads a small text release file (the app description, the checksum list) and returns its text. Refuses
    /// non-GitHub addresses and anything over <paramref name="maxBytes"/>, and checks its SHA-256 when GitHub gave one.
    /// </summary>
    public static async Task<string> GetTextAsync(ReleaseAsset asset, int maxBytes, CancellationToken ct)
    {
        if (!Uri.TryCreate(asset.Url, UriKind.Absolute, out var uri) || !IsAllowedHost(uri))
            throw new UserFacingException("The download address isn't a GitHub address, so Integra won't use it.");
        if (asset.Size > maxBytes)
            throw new UserFacingException($"{asset.Name} is much bigger than expected, so Integra won't use it.");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            using var response = await OpenAssetAsync(asset, uri, timeout.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var finalUri = response.RequestMessage?.RequestUri;
            // Mirror hosts are acceptable only for files whose checksum came from the official server and is checked below.
            if (finalUri is null || finalUri.Scheme != Uri.UriSchemeHttps || (!asset.MirrorsAllowed && !IsAllowedHost(finalUri)))
                throw new UserFacingException("The download was redirected somewhere Integra doesn't trust, so it stopped.");

            await using var input = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            using var buffer = new MemoryStream();
            var chunk = new byte[8192];
            int read;
            while ((read = await input.ReadAsync(chunk, timeout.Token).ConfigureAwait(false)) > 0)
            {
                buffer.Write(chunk, 0, read);
                if (buffer.Length > maxBytes) throw new UserFacingException($"{asset.Name} is much bigger than expected, so Integra won't use it.");
            }
            var bytes = buffer.ToArray();
            if (asset.Sha256 is not null && !string.Equals(Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), asset.Sha256, StringComparison.Ordinal))
                throw new UserFacingException($"{asset.Name} doesn't match the checksum GitHub published for it, so it was thrown away.");
            return System.Text.Encoding.UTF8.GetString(bytes);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new UserFacingException("GitHub didn't answer in time. Check the connection and try again.");
        }
        catch (HttpRequestException ex)
        {
            throw new UserFacingException("The download failed. Check the internet connection and try again.", ex);
        }
    }

    /// <summary>Downloads a release asset to <paramref name="destination"/>, checks its SHA-256 when GitHub gave one, and returns the lower-case SHA-256 of what was downloaded.</summary>
    public static async Task<string> DownloadAsync(ReleaseAsset asset, string destination, IProgress<double>? progress, CancellationToken ct)
    {
        if (asset.MirrorsAllowed && asset.Sha256 is null)
            throw new UserFacingException("This download has no published checksum, so Integra won't use it.");
        if (!Uri.TryCreate(asset.Url, UriKind.Absolute, out var uri) || !(asset.MirrorsAllowed ? VideoLanReleaseClient.IsOfficialHost(uri) : IsAllowedHost(uri)))
            throw new UserFacingException("The download address isn't one Integra trusts for this app, so it won't use it.");

        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var part = destination + ".part";

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(DownloadInactivityTimeout);

        try
        {
            using var response = await OpenAssetAsync(asset, uri, timeout.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            var finalUri = response.RequestMessage?.RequestUri;
            if (finalUri is null || !IsAllowedHost(finalUri))
                throw new UserFacingException("The download was redirected away from GitHub, so Integra stopped it.");

            var total = response.Content.Headers.ContentLength ?? asset.Size;
            using var sha = SHA256.Create();

            await using (var input = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false))
            await using (var output = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                var buffer = new byte[81920];
                long done = 0;
                var lastPercent = -1;
                int read;
                while (true)
                {
                    // Reset the inactivity window after every successful read. Large, healthy downloads
                    // can take as long as they need; a stalled connection cannot hang forever.
                    timeout.CancelAfter(DownloadInactivityTimeout);
                    read = await input.ReadAsync(buffer, timeout.Token).ConfigureAwait(false);
                    if (read == 0) break;

                    await output.WriteAsync(buffer.AsMemory(0, read), timeout.Token).ConfigureAwait(false);
                    sha.TransformBlock(buffer, 0, read, null, 0);
                    done += read;
                    // Each report redraws the whole details pane, so only a whole-percent change is worth sending.
                    if (total > 0)
                    {
                        var percent = (int)Math.Min(100, done * 100 / total);
                        if (percent != lastPercent) { lastPercent = percent; progress?.Report(percent / 100.0); }
                    }
                }
                sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
            }

            var actual = Convert.ToHexString(sha.Hash!).ToLowerInvariant();
            if (asset.Sha256 is not null && !string.Equals(actual, asset.Sha256, StringComparison.Ordinal))
                    throw new UserFacingException("The downloaded file doesn't match the checksum GitHub published for it, so it was thrown away.");

            File.Move(part, destination, overwrite: true);
            return actual;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new UserFacingException("The download stopped responding. Check the connection and try again.");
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
