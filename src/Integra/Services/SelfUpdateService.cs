using Integra.Models;

namespace Integra.Services;

/// <summary>Checks and stages updates for Integra itself using its GitHub Releases (the repository is private, so a saved GitHub token is required).</summary>
public sealed class SelfUpdateService
{
    private static readonly CatalogEntry Repository = new()
    {
        Id = "integra",
        Name = AppInfo.Name,
        Owner = "stephenstirling",
        Repo = "integra",
        Source = "suite",
        Provider = "github",
    };

    public async Task<IntegraUpdate?> CheckAsync(CancellationToken ct = default)
    {
        var release = await GitHubReleaseClient.GetLatestAsync(Repository, ct).ConfigureAwait(false);
        if (release is null || !VersionUtil.IsNewer(release.Version, AppInfo.Version))
            return null;

        var installer = FindInstallerAsset(release);

        if (installer is null)
            throw new UserFacingException($"Integra {release.Version} is published, but its Windows x64 installer is missing from the GitHub release.");

        if (string.IsNullOrWhiteSpace(installer.Sha256) || installer.Sha256.Length != 64 ||
            !installer.Sha256.All(Uri.IsHexDigit))
            throw new UserFacingException($"Integra {release.Version}'s installer has no valid SHA-256 digest from GitHub. The update was not offered.");

        return new IntegraUpdate(release, installer);
    }

    /// <summary>Downloads and verifies the installer. The caller asks for confirmation before launching it.</summary>
    public async Task<string> DownloadInstallerAsync(IntegraUpdate update, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        Directory.CreateDirectory(AppPaths.Downloads);
        var path = Path.Combine(AppPaths.Downloads, update.Installer.Name);
        foreach (var stale in Directory.EnumerateFiles(AppPaths.Downloads, "Integra-*-win-x64-setup.exe"))
        {
            try { File.Delete(stale); } catch { /* in use or read-only: leave it */ }
        }
        await GitHubReleaseClient.DownloadAsync(update.Installer, path, progress, ct).ConfigureAwait(false);
        try
        {
            if (Environment.ProcessPath is not { Length: > 0 } running)
                throw new UserFacingException("Integra can't find its own program file to compare signatures, so it won't run the installer.");
            SignatureVerifier.RequireSameSigner(path, running);
        }
        catch
        {
            try { File.Delete(path); } catch { /* leave it */ }
            throw;
        }
        return path;
    }

    public static ReleaseAsset? FindInstallerAsset(ReleaseInfo release)
    {
        var expectedName = $"Integra-{release.Version}-win-x64-setup.exe";
        return release.Assets.FirstOrDefault(a =>
            a.Name.Equals(expectedName, StringComparison.OrdinalIgnoreCase));
    }

    public static bool IsNewerVersion(string? latest, string? installed) =>
        VersionUtil.IsNewer(latest, installed);
}

public sealed record IntegraUpdate(ReleaseInfo Release, ReleaseAsset Installer);
