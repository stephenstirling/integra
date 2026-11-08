using Integra.Models;

namespace Integra.ViewModels;

/// <summary>A retained, previously installed portable version shown on the Updates page.</summary>
public sealed class VersionHistoryItem
{
    public VersionHistoryItem(AppItem app, InstallHistoryEntry version)
    {
        App = app;
        Version = version;
    }

    public AppItem App { get; }
    public InstallHistoryEntry Version { get; }
    public string Name => App.Name;
    public string VersionText => $"v{Version.Version} · installed {Version.InstalledAt.ToLocalTime():g}";
    public bool CanRollback => !string.IsNullOrWhiteSpace(Version.SignerThumbprint) && File.Exists(Version.Path);
}
