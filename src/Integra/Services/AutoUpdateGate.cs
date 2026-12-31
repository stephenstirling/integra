using Integra.Models;

namespace Integra.Services;

/// <summary>Which apps Integra may close for an update without asking first.</summary>
public static class AutoUpdateGate
{
    /// <summary>
    /// Only a background app (Porta) that has a stop command and whose program Integra can find to start again: it closes
    /// and comes back by itself. Every other running app is left alone by automatic updates, and asked about after a click.
    /// </summary>
    public static bool ClosesAndReturns(CatalogEntry entry, InstallRecord? record) =>
        entry.RunsInBackground
        && (record?.StopCommand is { Length: > 0 } || entry.StopCommand.Length > 0)
        && record?.Path is { Length: > 0 };
}
