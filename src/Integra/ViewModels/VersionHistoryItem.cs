using Integra.Models;

namespace Integra.ViewModels;

/// <summary>An installed version or retained previous portable version shown on the Updates page.</summary>
public sealed class VersionHistoryItem
{
    public VersionHistoryItem(AppItem app, InstallHistoryEntry version, bool isCurrent = false)
    {
        App = app;
        Version = version;
        IsCurrent = isCurrent;
    }

    public AppItem App { get; }
    public InstallHistoryEntry Version { get; }
    public bool IsCurrent { get; }
    public string Name => App.Name;
    public string VersionText => $"v{Version.Version}{(IsCurrent ? " · current" : "")} · installed {Version.InstalledAt.ToLocalTime():g}";
    public string ActionText => IsCurrent ? "Current" : "Roll back";
    public string RollbackReason => Integra.Services.ButtonReasons.RollBack(IsCurrent, !string.IsNullOrWhiteSpace(Version.SignerThumbprint), File.Exists(Version.Path));
    public bool CanRollback => !IsCurrent && !string.IsNullOrWhiteSpace(Version.SignerThumbprint) && File.Exists(Version.Path);
}
