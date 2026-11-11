using Integra.Models;
using Microsoft.Win32;

namespace Integra.Services;

/// <summary>One entry from Windows' installed-programs list.</summary>
public sealed record InstalledProgram(
    string DisplayName, string? Publisher, string? Version, string? InstallLocation, string? DisplayIcon, string? QuietUninstallString = null);

/// <summary>
/// Finds catalog apps that were installed outside Integra (their own setup, the Store). Read-only: nothing is
/// written to disk, so a detected app disappears from Integra the moment Windows stops listing it.
/// </summary>
public static class InstalledAppDetector
{
    public const string SuitePublisher = "Stephen Stirling";

    public static DetectRule RuleFor(CatalogEntry entry)
    {
        var r = entry.Detect;
        return new DetectRule
        {
            PackageName = r?.PackageName ?? "",
            DisplayName = string.IsNullOrWhiteSpace(r?.DisplayName) ? entry.Name : r!.DisplayName,
            Publisher = r is null ? (entry.IsThirdParty ? "" : SuitePublisher) : r.Publisher,
            ExeName = r?.ExeName ?? "",
            ExePaths = r?.ExePaths ?? Array.Empty<string>(),
        };
    }

    /// <summary>The best program matching the rule: the name equals the rule's or is the name followed by a version, and any required publisher is present.</summary>
    public static InstalledProgram? MatchProgram(DetectRule rule, IEnumerable<InstalledProgram> programs)
    {
        var name = rule.DisplayName.Trim();
        if (name.Length == 0) return null;

        bool NameMatches(string display)
        {
            display = display.Trim();
            if (display.Equals(name, StringComparison.OrdinalIgnoreCase)) return true;
            if (!display.StartsWith(name + " ", StringComparison.OrdinalIgnoreCase)) return false;
            var rest = display[(name.Length + 1)..].TrimStart('v', 'V', ' ');
            return rest.Length > 0 && char.IsDigit(rest[0]);
        }

        return programs
            .Where(p => NameMatches(p.DisplayName))
            .Where(p => rule.Publisher.Length == 0 ||
                        (p.Publisher?.Contains(rule.Publisher, StringComparison.OrdinalIgnoreCase) ?? false))
            .OrderByDescending(p => VersionUtil.TryParse(p.Version, out var v) ? v : new Version(0, 0, 0))
            .FirstOrDefault();
    }

    /// <summary>The program file named by an uninstall entry's DisplayIcon ("C:\x\App.exe,0"), or null when it isn't an exe.</summary>
    public static string? ExeFromDisplayIcon(string? displayIcon)
    {
        if (string.IsNullOrWhiteSpace(displayIcon)) return null;
        var text = displayIcon.Trim();
        var comma = text.LastIndexOf(',');
        if (comma > 0 && int.TryParse(text[(comma + 1)..].Trim(), out _)) text = text[..comma];
        text = text.Trim().Trim('"');
        if (!text.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return null;
        var file = Path.GetFileName(text);
        return file.StartsWith("unins", StringComparison.OrdinalIgnoreCase) || file.StartsWith("uninstall", StringComparison.OrdinalIgnoreCase) ? null : text;
    }

    public static IReadOnlyList<InstalledProgram> ReadRegistry()
    {
        var found = new List<InstalledProgram>();
        const string uninstall = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
        var sources = new[]
        {
            (RegistryHive.CurrentUser, RegistryView.Default, uninstall),
            (RegistryHive.LocalMachine, RegistryView.Registry64, uninstall),
            (RegistryHive.LocalMachine, RegistryView.Registry32, uninstall),
        };
        foreach (var (hive, view, path) in sources)
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                using var root = baseKey.OpenSubKey(path);
                if (root is null) continue;
                foreach (var sub in root.GetSubKeyNames())
                {
                    try
                    {
                        using var k = root.OpenSubKey(sub);
                        if (k?.GetValue("DisplayName") is not string name || name.Length == 0) continue;
                        found.Add(new InstalledProgram(
                            name,
                            k.GetValue("Publisher") as string,
                            k.GetValue("DisplayVersion") as string,
                            k.GetValue("InstallLocation") as string,
                            k.GetValue("DisplayIcon") as string,
                            k.GetValue("QuietUninstallString") as string));
                    }
                    catch { /* one unreadable entry must not hide the others */ }
                }
            }
            catch { /* a hive Windows won't let us read just contributes nothing */ }
        }
        return found;
    }

    /// <summary>Builds a transient record for each catalog app Windows already has, keyed by app id.</summary>
    public static async Task<Dictionary<string, InstallRecord>> DetectAsync(IEnumerable<CatalogEntry> entries, CancellationToken ct)
    {
        var result = new Dictionary<string, InstallRecord>();
        var list = entries.ToList();
        var rules = list.ToDictionary(e => e.Id, RuleFor);

        var packageNames = rules.Values.Where(r => r.PackageName.Length > 0).Select(r => r.PackageName).Distinct().ToList();
        var packages = packageNames.Count == 0
            ? new Dictionary<string, InstallerService.PackageInfo>()
            : await InstallerService.QueryPackagesAsync(packageNames, ct).ConfigureAwait(false);
        var programs = await Task.Run(ReadRegistry, ct).ConfigureAwait(false);

        foreach (var entry in list)
        {
            var rule = rules[entry.Id];
            if (rule.PackageName.Length > 0 && packages.TryGetValue(rule.PackageName, out var pkg))
            {
                result[entry.Id] = new InstallRecord
                {
                    Id = entry.Id,
                    Kind = InstallKind.Msix,
                    Version = pkg.Version,
                    PackageName = pkg.Name,
                    PackageFullName = pkg.FullName,
                    Path = pkg.Location,
                    ExeName = pkg.Executable,
                    LaunchTarget = pkg.AppId is null ? null : $"{pkg.Family}!{pkg.AppId}",
                    Origin = InstallRecord.DetectedOrigin,
                };
                continue;
            }

            var program = MatchProgram(rule, programs);
            if (program is not null) result[entry.Id] = FromProgram(entry, rule, program);
        }
        return result;
    }

    public static InstallRecord FromProgram(CatalogEntry entry, DetectRule rule, InstalledProgram program)
    {
        var exe = ExeFromDisplayIcon(program.DisplayIcon);
        if (exe is null && rule.ExeName.Length > 0 && program.InstallLocation is { Length: > 0 } dir)
            exe = Path.Combine(dir.Trim().Trim('"'), rule.ExeName);

        exe ??= rule.ExePaths.Select(PathGlob.FindFile).FirstOrDefault(f => f is not null);

        // A version Integra can't compare is left empty so it never claims an update that may not exist.
        var version = VersionUtil.TryParse(program.Version, out _) ? VersionUtil.Clean(program.Version!) : "";
        return new InstallRecord
        {
            Id = entry.Id,
            Kind = InstallKind.Installer,
            Version = version,
            Path = exe,
            ExeName = exe is null ? null : Path.GetFileName(exe),
            Origin = InstallRecord.DetectedOrigin,
        };
    }
}
