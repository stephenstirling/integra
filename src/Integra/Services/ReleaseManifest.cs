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
        // Validate the context before Bad() captures entry and release for its error message.
        if (entry is null || release is null || windows is null)
            throw new UserFacingException("The release information is incomplete, so Integra won't install it.");

        UserFacingException Bad(string why) => new($"{entry.Name} {release.Tag} can't be installed: its {FileName} {why}.");
        string Required(string? value, string field)
        {
            if (string.IsNullOrWhiteSpace(value)) throw Bad($"has a missing or empty '{field}'");
            return value;
        }

        if (m is null) throw Bad("is empty");
        if (m.Schema != 1) throw new UserFacingException($"{entry.Name} {release.Tag} uses a newer app description (schema {m.Schema}) than this Integra understands. Update Integra first.");

        var id = Required(m.Id, "id");
        var repo = Required(m.Repo, "repo");
        var arch = Required(m.Arch, "arch");
        var tag = Required(m.Tag, "tag");
        var version = Required(m.Version, "version");
        var exe = Required(m.Exe, "exe");
        var checksumAsset = Required(m.ChecksumAsset, "checksumAsset");
        var assetPattern = Required(m.AssetPattern, "assetPattern");
        var signerThumbprint = Required(m.SignerThumbprint, "signerThumbprint");
        var minWindows = Required(m.MinWindows, "minWindows");
        var stopCommand = m.StopCommand ?? "";
        var registerCommand = m.RegisterCommand ?? "";

        if (!id.Equals(entry.Id, StringComparison.OrdinalIgnoreCase)) throw Bad($"is for '{id}', not '{entry.Id}'");
        if (!repo.Equals(entry.RepoSlug, StringComparison.OrdinalIgnoreCase)) throw Bad($"names the repository '{repo}', not '{entry.RepoSlug}'");
        if (!arch.Equals("x64", StringComparison.OrdinalIgnoreCase)) throw Bad($"is for '{arch}', but Integra installs 64-bit (x64) apps");
        if (tag != release.Tag || version != release.Version) throw Bad($"says version {version} ({tag}), but the release is {release.Version} ({release.Tag})");

        if (!IsPlainFileName(exe) || !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) throw Bad("has an invalid 'exe' name");
        if (!IsPlainFileName(checksumAsset)) throw Bad("has an invalid 'checksumAsset' name");
        if (assetPattern.IndexOfAny(new[] { '/', '\\' }) >= 0) throw Bad("has an invalid 'assetPattern'");
        if (NormalizeThumbprint(signerThumbprint) is null) throw Bad("has no valid 'signerThumbprint' (40 hex characters)");
        if (stopCommand.Length > 0 && ParseStopCommand(stopCommand, exe) is null) throw Bad("has a 'stopCommand' Integra won't run (it must be the app's exe plus simple --switches)");
        if (registerCommand.Length > 0 && AppCommand.Switches(registerCommand, exe) is null) throw Bad("has a 'registerCommand' Integra won't run (it must be the app's exe plus one or more simple --switches)");

        if (!Version.TryParse(minWindows, out var min)) throw Bad($"has an invalid 'minWindows' ('{minWindows}')");
        if (windows < min)
            throw new UserFacingException($"{entry.Name} {release.Tag} needs Windows {min} or newer. This PC has {windows}.");
    }

    /// <summary>The release file to download, chosen with the manifest's assetPattern: a .zip or a setup .exe.</summary>
    public static ReleaseAsset PickAsset(AppManifest m, ReleaseInfo release)
    {
        var pattern = GlobToRegex(m.AssetPattern);
        var matches = release.Assets.Where(a => pattern.IsMatch(a.Name)).ToList();
        if (!string.IsNullOrEmpty(m.Asset)) matches = matches.Where(a => a.Name.Equals(m.Asset, StringComparison.Ordinal)).ToList();
        if (matches.Count != 1)
            throw new UserFacingException($"{m.Name} {release.Tag}: expected exactly one file matching '{m.AssetPattern}' but found {matches.Count}.");
        // A portable .zip (Porta) or a setup program (Scripta); InstallerService checks the signer of either.
        if (!matches[0].Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && !matches[0].Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            throw new UserFacingException($"{m.Name} {release.Tag}: Integra only installs the .zip or setup .exe described by {FileName}.");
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
