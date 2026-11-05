using Integra.Models;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace Integra.Services;

/// <summary>
/// Thin wrapper over Windows Package Manager (winget.exe). Used only for catalog apps that name a winget ID;
/// winget checks each installer against the hash in its community manifest, which is why it is preferred over
/// scraping a vendor's site. Every call is optional: when winget is missing or answers oddly, callers fall back.
/// </summary>
public static class Winget
{
    private static readonly Regex VersionLine = new(@"^\s*Version:\s*(?<v>\S+)\s*$", RegexOptions.Multiline | RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public const int UpdateNotApplicable = unchecked((int)0x8A15002B);
    public const int AlreadyInstalled = unchecked((int)0x8A150061);

    public sealed record Result(int ExitCode, string Output);

    /// <summary>Tests only: replaces the process so no real winget is needed.</summary>
    internal static Func<string, CancellationToken, Task<Result>> Runner = RunProcessAsync;

    public static Task<Result> RunAsync(string arguments, CancellationToken ct) => Runner(arguments, ct);

    /// <summary>The package version from `winget show` output, or null when it has no "Version:" line.</summary>
    public static string? ParseVersion(string output) =>
        VersionLine.Match(output) is { Success: true } m ? m.Groups["v"].Value : null;

    /// <summary>Winget IDs are Publisher.Name; anything else is refused so a catalog typo can't become a command-line option.</summary>
    public static bool IsValidId(string id) => Regex.IsMatch(id, @"^[A-Za-z0-9][A-Za-z0-9._-]*$") && !id.StartsWith('-');

    public static async Task<bool> IsAvailableAsync(CancellationToken ct)
    {
        try { return (await RunAsync("--version", ct).ConfigureAwait(false)).ExitCode == 0; }
        catch { return false; }
    }

    /// <summary>The newest version winget's own source lists for the package, or null when winget isn't usable or doesn't know it.</summary>
    public static async Task<string?> GetLatestVersionAsync(string id, CancellationToken ct)
    {
        if (!IsValidId(id)) return null;
        try
        {
            var r = await RunAsync($"show --id {id} --exact --source winget --accept-source-agreements --disable-interactivity", ct).ConfigureAwait(false);
            return r.ExitCode == 0 ? ParseVersion(r.Output) : null;
        }
        catch { return null; }
    }

    /// <summary>Installs the package, or upgrades it when a copy is already present.</summary>
    public static async Task InstallOrUpgradeAsync(string id, string appName, CancellationToken ct)
    {
        if (!IsValidId(id)) throw new UserFacingException($"{appName} has an invalid winget ID in Integra's catalog.");
        var common = $"--id {id} --exact --source winget --silent --accept-package-agreements --accept-source-agreements --disable-interactivity";

        var upgrade = await RunAsync($"upgrade {common}", ct).ConfigureAwait(false);
        if (Succeeded(upgrade.ExitCode)) return;

        // Not installed through winget's view yet: a plain install covers that.
        var install = await RunAsync($"install {common}", ct).ConfigureAwait(false);
        if (Succeeded(install.ExitCode)) return;

        throw new UserFacingException($"winget couldn't install {appName} (code 0x{install.ExitCode:X8}). {LastLine(install.Output)}".Trim());
    }

    public static async Task UninstallAsync(string id, string appName, CancellationToken ct)
    {
        if (!IsValidId(id)) throw new UserFacingException($"{appName} has an invalid winget ID in Integra's catalog.");
        var r = await RunAsync($"uninstall --id {id} --exact --silent --accept-source-agreements --disable-interactivity", ct).ConfigureAwait(false);
        if (r.ExitCode != 0) throw new UserFacingException($"winget couldn't remove {appName} (code 0x{r.ExitCode:X8}). {LastLine(r.Output)}".Trim());
    }

    internal static bool Succeeded(int exitCode) => exitCode == 0 || exitCode == UpdateNotApplicable || exitCode == AlreadyInstalled;

    private static string LastLine(string output) =>
        output.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 3 && !l.All(c => c is '-' or '\\' or '|' or '/' or '█' or '▒')) ?? "";

    private static async Task<Result> RunProcessAsync(string arguments, CancellationToken ct)
    {
        var psi = new ProcessStartInfo("winget.exe", arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("winget did not start");
        var stdout = proc.StandardOutput.ReadToEndAsync(ct);
        var stderr = proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct).ConfigureAwait(false);
        return new Result(proc.ExitCode, await stdout.ConfigureAwait(false) + await stderr.ConfigureAwait(false));
    }
}
