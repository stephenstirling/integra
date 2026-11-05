using Integra.Models;

namespace Integra.Services;

/// <summary>
/// Chooses where an app's releases come from: winget first for apps that name a winget ID and where winget works,
/// otherwise GitHub (nearly everything) or VideoLAN's server (VLC's fallback).
/// </summary>
public static class ReleaseSource
{
    public static async Task<ReleaseInfo?> GetLatestAsync(CatalogEntry entry, CancellationToken ct = default)
    {
        if (entry.HasWinget && await Winget.GetLatestVersionAsync(entry.WingetId, ct).ConfigureAwait(false) is { } version)
        {
            return new ReleaseInfo
            {
                Tag = version,
                Version = VersionUtil.Clean(version),
                HtmlUrl = entry.RepoUrl,
                Provider = "winget",
            };
        }

        if (entry.IsWingetOnly || entry.IsWebOnly) return null; // no other place to look

        return entry.IsVideoLan ? await VideoLanReleaseClient.GetLatestAsync(ct).ConfigureAwait(false) : await GitHubReleaseClient.GetLatestAsync(entry, ct).ConfigureAwait(false);
    }
}
