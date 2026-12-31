using Integra.Models;

namespace Integra.Services;

/// <summary>
/// Lets an app point Windows at the version Integra just put in place. Each portable version has its own folder, so
/// "Open with", right-click menus and the like keep naming the old one until the app writes them again; an app that says
/// how in its integra-app.json (<see cref="AppManifest.RegisterCommand"/>) doesn't have to be started first.
/// </summary>
public static class AppRegistration
{
    /// <summary>
    /// Saves <paramref name="record"/>, then runs that version's register command. In this order, because the app reads
    /// Integra's list to know that it is the installed copy. Best effort: the install stands whatever the command does.
    /// </summary>
    /// <returns>The command's exit code, or null when there was none to run or it didn't finish.</returns>
    public static async Task<int?> SaveAndRegisterAsync(InstallStore store, InstallRecord record, Action<string> stage, CancellationToken ct = default)
    {
        store.Set(record);
        if (record.IsDetected || AppCommand.Switches(record.RegisterCommand, record.Path) is null) return null;
        stage("Finishing…");
        return await Task.Run(async () =>
        {
            // A portable app's signature was checked before it got here. A setup puts its program in place itself, so look at that one now.
            if (record.Kind != InstallKind.Portable && !IsSignedByItsPublisher(record)) return null;
            return await AppCommand.RunAsync(record.Path, record.RegisterCommand, ct).ConfigureAwait(false);
        }, ct);
    }

    private static bool IsSignedByItsPublisher(InstallRecord record)
    {
        if (record.SignerThumbprint is not { Length: > 0 } signer || !File.Exists(record.Path)) return false;
        try { SignatureVerifier.RequireSigner(record.Path, signer); return true; }
        catch (Exception ex) when (ex is UserFacingException or IOException or UnauthorizedAccessException) { return false; }
    }
}
