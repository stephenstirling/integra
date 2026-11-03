using System.Text.Json.Serialization;

namespace Integra.Models;

/// <summary>One app in Assets/catalog.json.</summary>
public sealed class CatalogEntry
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    public string Owner { get; init; } = "";
    public string Repo { get; init; } = "";
    public int Order { get; init; }
    public string Icon { get; init; } = "";

    [JsonIgnore] public string RepoSlug => $"{Owner}/{Repo}";
    [JsonIgnore] public string RepoUrl => $"https://github.com/{Owner}/{Repo}";
}

public enum InstallKind
{
    /// <summary>.msix / .msixbundle / .appx, installed for the current user with Add-AppxPackage.</summary>
    Msix,
    /// <summary>A .zip unpacked into %LOCALAPPDATA%\Integra\Apps\&lt;id&gt;\&lt;version&gt;.</summary>
    Portable,
    /// <summary>A setup .exe/.msi run by the user; Integra only remembers the version.</summary>
    Installer,
}

/// <summary>What Integra installed, kept in %LOCALAPPDATA%\Integra\installed.json.</summary>
public sealed class InstallRecord
{
    public string Id { get; set; } = "";
    public string Version { get; set; } = "";
    public InstallKind Kind { get; set; }
    /// <summary>Portable: full path of the exe. Msix: the package's install folder. Installer: null.</summary>
    public string? Path { get; set; }
    public string? ExeName { get; set; }
    public string? PackageName { get; set; }
    public string? PackageFullName { get; set; }
    /// <summary>Msix only: "PackageFamilyName!AppId", used to launch through the shell.</summary>
    public string? LaunchTarget { get; set; }
    public string AssetName { get; set; } = "";
    /// <summary>Portable apps released with an integra-app.json: how to close this installed version (e.g. "Porta.exe --quit"). Null when its release had none.</summary>
    public string? StopCommand { get; set; }
    /// <summary>Portable apps released with an integra-app.json: the certificate thumbprint the exe was verified against.</summary>
    public string? SignerThumbprint { get; set; }
    public DateTimeOffset InstalledAt { get; set; }
}

public sealed class ReleaseAsset
{
    public string Name { get; init; } = "";
    public long Size { get; init; }
    public string Url { get; init; } = "";
    /// <summary>Lower-case hex SHA-256 when GitHub reports a digest for the asset, otherwise null.</summary>
    public string? Sha256 { get; init; }
}

public sealed class ReleaseInfo
{
    public string Tag { get; init; } = "";
    /// <summary>The tag without a leading "v".</summary>
    public string Version { get; init; } = "";
    public string HtmlUrl { get; init; } = "";
    public string Body { get; init; } = "";
    public IReadOnlyList<ReleaseAsset> Assets { get; init; } = Array.Empty<ReleaseAsset>();
}

public enum AppStatus { NotInstalled, Installed, UpdateAvailable, Working, Error }

public enum CheckState { Unchecked, Ok, NoRelease, Failed }

public enum ThemeChoice { System, Light, Dark }

public sealed class AppSettings
{
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public ThemeChoice Theme { get; set; } = ThemeChoice.System;
    public bool AutoUpdate { get; set; } = false;
    /// <summary>12 or 24.</summary>
    public int CheckIntervalHours { get; set; } = 24;
    public DateTimeOffset? LastCheckedUtc { get; set; }
}

/// <summary>An error whose message is already written for the person using the app.</summary>
public sealed class UserFacingException : Exception
{
    public UserFacingException(string message) : base(message) { }
    public UserFacingException(string message, Exception inner) : base(message, inner) { }
}
