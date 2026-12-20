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

    public sealed record Latest(string Version, string ReleaseNotesUrl);

    /// <summary>
    /// The newest version winget's own source lists for the package, with its release notes link when the manifest has one;
    /// null when winget isn't usable or doesn't know it.
    /// </summary>
    public static async Task<Latest?> GetLatestAsync(string id, CancellationToken ct)
    {
        if (!IsValidId(id)) return null;
        try
        {
            var r = await RunAsync($"show --id {id} --exact --source winget --accept-source-agreements --disable-interactivity", ct).ConfigureAwait(false);
            return r.ExitCode == 0 && ParseVersion(r.Output) is { } version ? new Latest(version, ParseReleaseNotesUrl(r.Output)) : null;
        }
        catch { return null; }
    }

    /// <summary>The "Release Notes Url:" of `winget show` output when it is https, otherwise "".</summary>
    public static string ParseReleaseNotesUrl(string output) =>
        Regex.Match(output, @"^\s*Release Notes Url:\s*(?<v>\S+)\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase) is { Success: true } m &&
        Uri.TryCreate(m.Groups["v"].Value, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps ? m.Groups["v"].Value : "";

    /// <summary>What `winget list` says about an installed package: its version as winget numbers it, and a newer one if any.</summary>
    public sealed record Installed(string Version, string Available);

    /// <summary>
    /// winget's own idea of the installed version, from the same manifest as the newest version, so the two compare like
    /// with like. Null when winget can't be used or doesn't see the package installed.
    /// </summary>
    public static async Task<Installed?> GetInstalledAsync(string id, CancellationToken ct)
    {
        if (!IsValidId(id)) return null;
        try
        {
            var r = await RunAsync($"list --id {id} --exact --source winget --accept-source-agreements --disable-interactivity", ct).ConfigureAwait(false);
            return r.ExitCode == 0 ? ParseList(r.Output, id) : null;
        }
        catch { return null; }
    }

    /// <summary>
    /// The row for <paramref name="id"/> in `winget list` output (Name, Id, Version, Available, Source), with columns found
    /// from the header as in <see cref="ParseSearch"/>. The version is as winget prints it: it may be "Unknown" or "&lt; 2.0".
    /// </summary>
    public static Installed? ParseList(string output, string id)
    {
        var lines = output.Replace("\r\n", "\n").Split('\n').Select(l => l[(l.LastIndexOf('\r') + 1)..]).ToList();
        var dashes = lines.FindIndex(l => l.Length > 10 && l.Trim().All(c => c == '-'));
        if (dashes < 1) return null;
        var header = lines[dashes - 1];
        var idAt = ColumnStart(header, "Id");
        var versionAt = ColumnStart(header, "Version");
        if (idAt <= 0 || versionAt <= idAt) return null;
        var availableAt = ColumnStart(header, "Available");
        var sourceAt = ColumnStart(header, "Source");
        var versionEnd = new[] { availableAt, sourceAt }.Where(i => i > versionAt).DefaultIfEmpty(int.MaxValue).Min();

        foreach (var line in lines.Skip(dashes + 1))
        {
            if (line.Length <= versionAt || line[idAt - 1] != ' ' || line[versionAt - 1] != ' ') continue;
            if (!line[idAt..versionAt].Trim().Equals(id, StringComparison.OrdinalIgnoreCase)) continue;
            var version = line[versionAt..Math.Min(line.Length, versionEnd)].Trim();
            var available = availableAt > versionAt && line.Length > availableAt
                ? line[availableAt..Math.Min(line.Length, sourceAt > availableAt ? sourceAt : int.MaxValue)].Trim()
                : "";
            return new Installed(version, available);
        }
        return null;
    }

    /// <summary>
    /// What an automatic update runs: an upgrade only (never a second install), silent, with the package's and the source's
    /// agreements accepted only when <paramref name="acceptAgreements"/> says the person allowed it.
    /// </summary>
    public static string UpgradeArguments(string id, bool acceptAgreements) =>
        $"upgrade --id {id} --exact --source winget --silent --disable-interactivity" +
        (acceptAgreements ? " --accept-package-agreements --accept-source-agreements" : "");

    /// <summary>Upgrades an installed package silently, for an automatic update. Throws a message for the person when it fails.</summary>
    public static async Task UpgradeSilentlyAsync(string id, string appName, bool acceptAgreements, CancellationToken ct)
    {
        if (!IsValidId(id)) throw new UserFacingException($"{appName} has an invalid winget ID in Integra's catalog.");
        var r = await RunAsync(UpgradeArguments(id, acceptAgreements), ct).ConfigureAwait(false);
        if (!Succeeded(r.ExitCode))
            throw new UserFacingException($"winget couldn't update {appName} (code 0x{r.ExitCode:X8}). {LastLine(r.Output)}".Trim());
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

    public sealed record SearchHit(string Name, string Id, string Version);
    public sealed record PackageInfo(string Name, string Publisher, string Homepage, string License);

    /// <summary>Text Integra passes to `winget search`: letters, digits, spaces and a few marks, so it can't become an option.</summary>
    public static bool IsValidQuery(string query) =>
        query.Length is > 0 and <= 80 && !query.StartsWith('-') && Regex.IsMatch(query, @"^[\p{L}\p{N} ._+#&()'-]+$");

    /// <summary>Up to 30 packages in winget's own source matching <paramref name="query"/>. Empty when winget can't be used.</summary>
    public static async Task<IReadOnlyList<SearchHit>> SearchAsync(string query, CancellationToken ct)
    {
        query = query.Trim();
        if (!IsValidQuery(query)) return Array.Empty<SearchHit>();
        var r = await RunAsync($"search --query \"{query}\" --source winget --count 30 --accept-source-agreements --disable-interactivity", ct).ConfigureAwait(false);
        return ParseSearch(r.Output);
    }

    /// <summary>
    /// Rows of winget's search table. Columns are found from the header line (Name, Id, Version, …) and the dashed line under
    /// it; winget pads columns to line up, and progress spinners before the header are dropped (text after the last \r).
    /// Rows whose id isn't a valid winget id (a wide character shifted the columns) are left out.
    /// </summary>
    public static IReadOnlyList<SearchHit> ParseSearch(string output)
    {
        var lines = output.Replace("\r\n", "\n").Split('\n').Select(l => l[(l.LastIndexOf('\r') + 1)..]).ToList();
        var dashes = lines.FindIndex(l => l.Length > 10 && l.Trim().All(c => c == '-'));
        if (dashes < 1) return Array.Empty<SearchHit>();
        var header = lines[dashes - 1];
        var idAt = ColumnStart(header, "Id");
        var versionAt = ColumnStart(header, "Version");
        if (idAt <= 0 || versionAt <= idAt) return Array.Empty<SearchHit>();
        var afterVersion = new[] { "Match", "Source" }.Select(h => ColumnStart(header, h)).Where(i => i > versionAt).DefaultIfEmpty(int.MaxValue).Min();

        var hits = new List<SearchHit>();
        foreach (var line in lines.Skip(dashes + 1))
        {
            // A cell that runs into the next column (wide characters, an overlong id) shifted the row; skip it rather than guess.
            if (line.Length <= versionAt || line[idAt - 1] != ' ' || line[versionAt - 1] != ' ') continue;
            var name = line[..idAt].Trim();
            var id = line[idAt..versionAt].Trim();
            var version = line[versionAt..Math.Min(line.Length, afterVersion)].Trim();
            if (name.Length == 0 || !IsValidId(id)) continue;
            hits.Add(new SearchHit(name, id, version));
        }
        return hits;
    }

    private static int ColumnStart(string header, string title) =>
        Regex.Match(header, $@"(?<=^|\s){title}(?=\s|$)") is { Success: true } m ? m.Index : -1;

    /// <summary>The package's full name, publisher, homepage and licence from `winget show`; null when winget doesn't know it.</summary>
    public static async Task<PackageInfo?> ShowAsync(string id, CancellationToken ct)
    {
        if (!IsValidId(id)) return null;
        var r = await RunAsync($"show --id {id} --exact --source winget --accept-source-agreements --disable-interactivity", ct).ConfigureAwait(false);
        return r.ExitCode == 0 ? ParseShow(r.Output, id) : null;
    }

    /// <summary>Reads "Found &lt;name&gt; [&lt;id&gt;]", "Publisher:", "Homepage:" and "License:" from `winget show`.</summary>
    public static PackageInfo? ParseShow(string output, string id)
    {
        var found = Regex.Match(output, @"^\s*Found (?<name>.+?) \[" + Regex.Escape(id) + @"\]\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase);
        if (!found.Success) return null;
        string Field(string label) =>
            Regex.Match(output, @"^\s*" + label + @":\s*(?<v>.+?)\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase) is { Success: true } m ? m.Groups["v"].Value : "";
        var homepage = Field("Homepage");
        if (!Uri.TryCreate(homepage, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) homepage = "";
        return new PackageInfo(found.Groups["name"].Value.Trim(), Field("Publisher"), homepage, Field("License"));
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
