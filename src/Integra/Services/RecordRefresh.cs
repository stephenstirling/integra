using Integra.Models;

namespace Integra.Services;

/// <summary>Updates a saved install record from what Windows now lists for the same app.</summary>
public static class RecordRefresh
{
    /// <summary>
    /// Copies onto <paramref name="own"/> what changed since Integra installed it, as listed in <paramref name="seen"/> (a fresh
    /// detection): the version, when Windows lists one that differs (the app updated itself, or someone updated it by hand); the
    /// program file, when the saved one is gone or, for an app that updates itself, now lives somewhere else. Returns true when
    /// anything changed, so the caller saves the record.
    /// </summary>
    public static bool Apply(InstallRecord own, InstallRecord seen, bool selfUpdates)
    {
        var changed = false;

        if (seen.Version.Length > 0 && VersionUtil.TryParse(seen.Version, out var listed) &&
            (!VersionUtil.TryParse(own.Version, out var saved) || listed != saved))
        {
            own.Version = seen.Version;
            changed = true;
        }

        var ownMissing = own.Path is not { Length: > 0 } p || !File.Exists(p) && !Directory.Exists(p);
        var moved = selfUpdates && seen.Path is { Length: > 0 } sp && File.Exists(sp) &&
                    !string.Equals(own.Path, sp, StringComparison.OrdinalIgnoreCase);
        if (seen.Path is { Length: > 0 } && (ownMissing || moved) && !string.Equals(own.Path, seen.Path, StringComparison.OrdinalIgnoreCase))
        {
            if (seen.Kind == InstallKind.Msix)
            {
                own.Kind = InstallKind.Msix;
                own.PackageName = seen.PackageName;
                own.PackageFullName = seen.PackageFullName;
                own.LaunchTarget = seen.LaunchTarget;
            }
            own.Path = seen.Path;
            own.ExeName = seen.ExeName;
            changed = true;
        }
        return changed;
    }
}
