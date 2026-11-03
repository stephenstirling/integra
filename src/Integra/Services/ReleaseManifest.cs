using System.Text.Json;
using System.Text.RegularExpressions;
using Integra.Models;

namespace Integra.Services;

/// <summary>
/// Reads and checks a release's <c>integra-app.json</c>, and works out which file to download and what its
/// checksum must be. A release without the file (older releases) is installed the old way.
/// </summary>
public static class ReleaseManifest
{
    public const string FileName = "integra-app.json";
    private const int MaxManifestBytes = 64 * 1024;
    private const int MaxChecksumFileBytes = 1024 * 1024;

    /// <summary>The release's manifest, checked against the catalog entry and this PC, or null when the release has none.</summary>
    public static async Task<AppManifest?> TryLoadAsync(CatalogEntry entry, ReleaseInfo release, CancellationToken ct)
    {
        var asset = release.Assets.FirstOrDefault(a => a.Name.Equals(FileName, StringComparison.Ordinal));
        if (asset is null) return null;

        var text = await GitHubReleaseClient.GetTextAsync(asset, MaxManifestBytes, ct).ConfigureAwait(false);
        AppManifest? manifest;
        try { manifest = JsonSerializer.Deserialize<AppManifest>(text, JsonFile.Options); }
        catch (JsonException ex) { throw new UserFacingException($"{entry.Name}'s release description ({FileName}) is damaged, so Integra won't install it.", ex); }
        if (manifest is null) throw new UserFacingException($"{entry.Name}'s release description ({FileName}) is empty, so Integra won't install it.");

        Validate(manifest, entry, release, Environment.OSVersion.Version);
        return manifest;
    }

    /// <summary>Throws a plain-language <see cref="UserFacingException"/> if the manifest doesn't fit this app, release or PC.</summary>
    public static void Validate(AppManifest m, CatalogEntry entry, ReleaseInfo release, Version windows)
    {
        UserFacingException Bad(string why) => new($"{entry.Name} {release.Tag} can't be installed: its {FileName} {why}.");

        if (m.Schema != 1) throw new UserFacingException($"{entry.Name} {release.Tag} uses a newer app description (schema {m.Schema}) than this Integra understands. Update Integra first.");
        if (!m.Id.Equals(entry.Id, StringComparison.OrdinalIgnoreCase)) throw Bad($"is for '{m.Id}', not '{entry.Id}'");
        if (!m.Repo.Equals(entry.RepoSlug, StringComparison.OrdinalIgnoreCase)) throw Bad($"names the repository '{m.Repo}', not '{entry.RepoSlug}'");
        if (!m.Arch.Equals("x64", StringComparison.OrdinalIgnoreCase)) throw Bad($"is for '{m.Arch}', but Integra installs 64-bit (x64) apps");
        if (m.Tag != release.Tag || m.Version != release.Version) throw Bad($"says version {m.Version} ({m.Tag}), but the release is {release.Version} ({release.Tag})");

        if (!IsPlainFileName(m.Exe) || !m.Exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) throw Bad("has an invalid 'exe' name");
        if (!IsPlainFileName(m.ChecksumAsset)) throw Bad("has an invalid 'checksumAsset' name");
        if (string.IsNullOrWhiteSpace(m.AssetPattern) || m.AssetPattern.IndexOfAny(new[] { '/', '\\' }) >= 0) throw Bad("has an invalid 'assetPattern'");
        if (NormalizeThumbprint(m.SignerThumbprint) is null) throw Bad("has no valid 'signerThumbprint' (40 hex characters)");
        if (m.StopCommand.Length > 0 && ParseStopCommand(m.StopCommand, m.Exe) is null) throw Bad("has a 'stopCommand' Integra won't run (it must be the app's exe plus simple --switches)");

        if (!Version.TryParse(m.MinWindows, out var min)) throw Bad($"has an invalid 'minWindows' ('{m.MinWindows}')");
        if (windows < min)
            throw new UserFacingException($"{entry.Name} {release.Tag} needs Windows {min} or newer. This PC has {windows}.");
    }

    /// <summary>The release file to download, chosen with the manifest's assetPattern.</summary>
    public static ReleaseAsset PickAsset(AppManifest m, ReleaseInfo release)
    {
        var pattern = GlobToRegex(m.AssetPattern);
        var matches = release.Assets.Where(a => pattern.IsMatch(a.Name)).ToList();
        if (m.Asset.Length > 0) matches = matches.Where(a => a.Name.Equals(m.Asset, StringComparison.Ordinal)).ToList();
        if (matches.Count != 1)
            throw new UserFacingException($"{m.Name} {release.Tag}: expected exactly one file matching '{m.AssetPattern}' but found {matches.Count}.");
        if (!matches[0].Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            throw new UserFacingException($"{m.Name} {release.Tag}: Integra only installs the .zip build described by {FileName}.");
        return matches[0];
    }

    /// <summary>
    /// The checksum the downloaded file must have. It is read from the release's checksum file and must equal the
    /// SHA-256 GitHub itself reports for the file; if either is missing or they disagree, nothing is installed.
    /// </summary>
    public static async Task<string> ExpectedChecksumAsync(AppManifest m, ReleaseInfo release, ReleaseAsset zip, CancellationToken ct)
    {
        var sumsAsset = release.Assets.FirstOrDefault(a => a.Name.Equals(m.ChecksumAsset, StringComparison.Ordinal))
            ?? throw new UserFacingException($"{m.Name} {release.Tag} has no {m.ChecksumAsset}, so its download can't be checked.");
        var sums = await GitHubReleaseClient.GetTextAsync(sumsAsset, MaxChecksumFileBytes, ct).ConfigureAwait(false);

        var listed = FindChecksum(sums, zip.Name)
            ?? throw new UserFacingException($"{m.ChecksumAsset} doesn't list {zip.Name}, so the download can't be checked.");
        if (zip.Sha256 is null)
            throw new UserFacingException($"GitHub hasn't published a checksum for {zip.Name}, so the download can't be checked against it.");
        if (!string.Equals(zip.Sha256, listed, StringComparison.Ordinal))
            throw new UserFacingException($"The checksum GitHub reports for {zip.Name} doesn't match {m.ChecksumAsset}. Integra won't install it.");
        return listed;
    }

    // ---------- small pure helpers (unit-tested) ----------

    /// <summary>Finds a file's lower-case SHA-256 in "hash  name" (or "hash *name") lines, or null.</summary>
    public static string? FindChecksum(string checksumFileText, string fileName)
    {
        foreach (var raw in checksumFileText.Split('\n'))
        {
            var m = Regex.Match(raw.TrimEnd('\r'), @"^([0-9a-fA-F]{64}) [ *](.+)$");
            if (m.Success && m.Groups[2].Value == fileName) return m.Groups[1].Value.ToLowerInvariant();
        }
        return null;
    }

    public static Regex GlobToRegex(string pattern) =>
        new("^" + Regex.Escape(pattern).Replace(@"\*", ".*").Replace(@"\?", ".") + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Upper-case 40-hex thumbprint without spaces, or null if it isn't one.</summary>
    public static string? NormalizeThumbprint(string? text)
    {
        var t = new string((text ?? "").Where(c => !char.IsWhiteSpace(c)).ToArray()).ToUpperInvariant();
        return t.Length == 40 && t.All(Uri.IsHexDigit) ? t : null;
    }

    /// <summary>
    /// Splits "Porta.exe --quit" into its switches, or null if it isn't allowed: the program must be the
    /// app's own exe (no path), and every other word must be a plain switch such as --quit.
    /// </summary>
    public static IReadOnlyList<string>? ParseStopCommand(string? command, string exe)
    {
        if (string.IsNullOrWhiteSpace(command)) return null;
        var words = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0 || !words[0].Equals(exe, StringComparison.OrdinalIgnoreCase)) return null;
        var switches = words.Skip(1).ToList();
        return switches.All(w => Regex.IsMatch(w, @"^--?[A-Za-z][A-Za-z0-9-]*$", RegexOptions.CultureInvariant)) ? switches : null;
    }

    private static bool IsPlainFileName(string name) =>
        name.Length > 0 && name == Path.GetFileName(name) && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && name is not ("." or "..");
}
