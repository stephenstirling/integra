namespace Integra.Models;

/// <summary>
/// The <c>integra-app.json</c> file an app attaches to each GitHub release (first used by Porta).
/// Integra reads these fields: schema, id, repo, assetPattern, checksumAsset, signerThumbprint, exe, minWindows,
/// arch, stopCommand, registerCommand, version and tag. <see cref="InstallDir"/> and <see cref="DataDir"/> are hints only: Integra
/// installs into its own folder and never touches the app's data.
/// </summary>
public sealed class AppManifest
{
    public int Schema { get; init; }
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Publisher { get; init; } = "";
    public string Repo { get; init; } = "";
    /// <summary>File name of the release zip, with * and ? wildcards, e.g. "Porta-*-win-x64.zip".</summary>
    public string AssetPattern { get; init; } = "";
    /// <summary>Release file holding "sha256  filename" lines, e.g. "SHA256SUMS.txt".</summary>
    public string ChecksumAsset { get; init; } = "";
    /// <summary>SHA-1 thumbprint of the certificate that signed the exe.</summary>
    public string SignerThumbprint { get; init; } = "";
    public string Exe { get; init; } = "";
    /// <summary>Lowest Windows version, e.g. "10.0.22000".</summary>
    public string MinWindows { get; init; } = "";
    public string Arch { get; init; } = "";
    public string InstallDir { get; init; } = "";
    public string DataDir { get; init; } = "";
    /// <summary>How to close a running copy, e.g. "Porta.exe --quit".</summary>
    public string StopCommand { get; init; } = "";
    /// <summary>
    /// Optional: how this version points Windows at itself ("Arca.exe --register": Open with, right-click menus). Integra runs
    /// it after installing, updating or going back to this version. It must not open a window, and must exit by itself.
    /// </summary>
    public string RegisterCommand { get; init; } = "";
    /// <summary>Added by the release workflow: the release's version and tag, and the exact zip name.</summary>
    public string Version { get; init; } = "";
    public string Tag { get; init; } = "";
    public string Asset { get; init; } = "";
    public ManifestUninstall? Uninstall { get; init; }
}

public sealed class ManifestUninstall
{
    public bool Stop { get; init; }
    public List<string> RemoveDirs { get; init; } = new();
    public bool KeepData { get; init; }
    public string Note { get; init; } = "";
}
