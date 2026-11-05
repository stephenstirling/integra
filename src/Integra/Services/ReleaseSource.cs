using Integra.Models;

namespace Integra.Services;

/// <summary>Chooses where an app's releases come from: GitHub for nearly everything, VideoLAN's server for VLC.</summary>
public static class ReleaseSource
{
    public static Task<ReleaseInfo?> GetLatestAsync(CatalogEntry entry, CancellationToken ct = default) =>
        entry.IsVideoLan ? VideoLanReleaseClient.GetLatestAsync(ct) : GitHubReleaseClient.GetLatestAsync(entry, ct);
}
