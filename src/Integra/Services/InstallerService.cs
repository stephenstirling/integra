using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Integra.Models;

namespace Integra.Services;

/// <summary>Installs, opens and removes apps. Knows three kinds of release file: MSIX, portable zip, setup exe/msi.</summary>
public sealed class InstallerService
{
    // ---------- choosing the file ----------

    public static ReleaseAsset? PickAsset(ReleaseInfo release, string preferExtension = "")
    {
        ReleaseAsset? best = null;
        var bestScore = 0;
        foreach (var a in release.Assets)
        {
            var s = Score(a.Name);
            // A preference only chooses between installable files; it never makes an unusable one usable.
            if (s > 0 && preferExtension.Length > 0 && a.Name.EndsWith(preferExtension, StringComparison.OrdinalIgnoreCase)) s += 20;
            if (s > bestScore) { best = a; bestScore = s; }
        }
        return best;
    }

    private static int Score(string fileName)
    {
        var n = fileName.ToLowerInvariant();
        // Integra is x64 only: skip files built for other CPUs.
        if (n.Contains("arm64") || n.Contains("arm32") || n.Contains("-arm.") || n.Contains("_arm.")) return 0;
        if (n.Contains("x86") && !n.Contains("x64")) return 0;
        if (n.Contains("symbols") || n.Contains("debug") || n.Contains("source")) return 0;

        var score = Path.GetExtension(n) switch
        {
            ".msixbundle" => 100,
            ".msix" => 90,
            ".appx" => 80,
            ".zip" => 70,
            ".msi" => 50,
            ".exe" => 40,
            _ => 0,
        };
        if (score == 0) return 0;
        if (n.Contains("x64")) score += 5;
        return score;
    }

    // ---------- install ----------

    /// <param name="present">The copy on this PC, also when Integra only found it; <paramref name="existing"/> is one Integra installed.</param>
    /// <param name="mayClose">Whether the app may be asked to close. When it may not and it is running, nothing is changed.</param>
    /// <exception cref="AppRunningException">The app is running and its files were left alone.</exception>
    public async Task<InstallRecord> InstallAsync(
        CatalogEntry entry, ReleaseInfo release, InstallRecord? existing,
        IProgress<double> download, Action<string> stage, CancellationToken ct, bool silent = false,
        InstallRecord? present = null, bool mayClose = true)
    {
        // Just before anything is replaced, whichever way the app is installed. A copy found outside Integra counts too.
        var guard = () => EnsureClosedAsync(entry, present ?? existing, mayClose, stage, ct);

        // A release with an integra-app.json says exactly which file to take and how to check it. Older releases
        // (no such file) are installed the old way, with only GitHub's own checksum to go on.
        if (release.Provider == "winget") return await InstallWithWingetAsync(entry, release, guard, stage, ct).ConfigureAwait(false);

        stage("Reading the release…");
        var manifest = await ReleaseManifest.TryLoadAsync(entry, release, ct).ConfigureAwait(false);

        string? expectedSha = null;
        ReleaseAsset asset;
        if (manifest is not null)
        {
            asset = ReleaseManifest.PickAsset(manifest, release);
            expectedSha = await ReleaseManifest.ExpectedChecksumAsync(manifest, release, asset, ct).ConfigureAwait(false);
        }
        else
        {
            asset = (entry.Tool is { PreferAsset.Length: > 0 } tool ? release.Assets.FirstOrDefault(a => a.Name.Equals(tool.PreferAsset, StringComparison.OrdinalIgnoreCase)) : null)
                ?? PickAsset(release, entry.PreferExtension)
                ?? throw new UserFacingException(
                    $"{entry.Name} {release.Tag} has no file Integra can install. Its GitHub release needs an .msix, .msixbundle, .zip, .msi or .exe for 64-bit Windows.");
        }

        // Only the plain file name is used, never a path from the release.
        var fileName = Path.GetFileName(asset.Name);
        var file = FreeDownloadPath(Path.Combine(AppPaths.Downloads, entry.Id, fileName));

        stage("Downloading…");
        string actualSha;
        try
        {
            actualSha = await GitHubReleaseClient.DownloadAsync(asset, file, download, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            // Say which file, since the system's own message may not.
            throw new UserFacingException(
                $"Windows wouldn't let Integra save {fileName} in {Path.GetDirectoryName(file)} ({ex.Message.TrimEnd('.')}). " +
                "Close anything that has it open (a setup window from an earlier try, antivirus), or delete that folder, then try again.", ex);
        }

        try
        {
            if (expectedSha is not null && !string.Equals(actualSha, expectedSha, StringComparison.Ordinal))
                throw new UserFacingException($"The downloaded {fileName} doesn't match the checksum in the release, so it was thrown away.");

            var ext = Path.GetExtension(fileName).ToLowerInvariant();
            string? setupSigner = null;
            if (manifest is not null && ext == ".exe" && entry.Tool is null)
            {
                stage("Checking the signature…");
                setupSigner = await Task.Run(() => RequireSetupSigner(file, manifest, existing), ct).ConfigureAwait(false);
            }
            return ext switch
            {
                ".msix" or ".msixbundle" or ".appx" => await InstallMsixAsync(entry, release, file, fileName, guard, stage, ct).ConfigureAwait(false),
                ".zip" => await InstallPortableAsync(entry, release, manifest, existing, file, fileName, guard, stage, ct).ConfigureAwait(false),
                ".exe" when entry.Tool is not null => await InstallToolAsync(entry, release, file, fileName, stage, ct).ConfigureAwait(false),
                _ => await RunSetupAsync(entry, release, existing, file, fileName, ext, silent, setupSigner, manifest, guard, stage, ct).ConfigureAwait(false),
            };
        }
        finally
        {
            TryDelete(file);
        }
    }

    /// <summary>
    /// Where this attempt's download goes. A file of the same name left by an earlier attempt is removed; if it can't
    /// be (its setup program is still open, or a scanner holds it), this attempt gets a fresh name instead of failing.
    /// </summary>
    public static string FreeDownloadPath(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
            if (File.Exists(path + ".part")) File.Delete(path + ".part");
            return path;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            var folder = Path.GetDirectoryName(path)!;
            return Path.Combine(folder, Guid.NewGuid().ToString("N")[..8] + "-" + Path.GetFileName(path));
        }
    }

    // ----- winget -----

    private static async Task<InstallRecord> InstallWithWingetAsync(CatalogEntry entry, ReleaseInfo release, Func<Task> guard, Action<string> stage, CancellationToken ct)
    {
        await guard().ConfigureAwait(false);
        stage("Installing with winget…");
        await Winget.InstallOrUpgradeAsync(entry.WingetId, entry.Name, ct).ConfigureAwait(false);

        // winget doesn't say where the app went, so look it up the same way a detected app is found.
        stage("Finishing…");
        var found = await InstalledAppDetector.DetectAsync(new[] { entry }, ct).ConfigureAwait(false);
        found.TryGetValue(entry.Id, out var seen);

        return new InstallRecord
        {
            Id = entry.Id,
            Kind = InstallKind.Installer,
            Version = seen is { Version.Length: > 0 } ? seen.Version : release.Version,
            Path = seen?.Path,
            ExeName = seen?.ExeName,
            WingetId = entry.WingetId,
            AssetName = "winget:" + entry.WingetId,
            InstalledAt = DateTimeOffset.UtcNow,
        };
    }

    // ----- MSIX -----

    private static async Task<InstallRecord> InstallMsixAsync(
        CatalogEntry entry, ReleaseInfo release, string file, string fileName, Func<Task> guard, Action<string> stage, CancellationToken ct)
    {
        var packageName = ReadPackageIdentityName(file)
            ?? throw new UserFacingException($"{fileName} doesn't look like a valid Windows package.");

        // Don't update underneath a running app, nor under a copy of the package Integra has no record of.
        await guard().ConfigureAwait(false);
        if (await FindRunningAsync(packageName, ct).ConfigureAwait(false)) throw new AppRunningException(entry.Name, askedToClose: false);

        stage("Installing…");
        var result = await PowerShell.RunAsync(
            "$ErrorActionPreference='Stop'; Add-AppxPackage -Path $env:INTEGRA_PATH",
            new() { ["INTEGRA_PATH"] = file }, ct).ConfigureAwait(false);

        if (result.ExitCode != 0)
            throw new UserFacingException(FriendlyAppxError(entry, result.Error));

        stage("Finishing…");
        var info = (await QueryPackagesAsync(new[] { packageName }, ct).ConfigureAwait(false)).GetValueOrDefault(packageName)
            ?? throw new UserFacingException($"Windows reported success but {entry.Name} isn't listed as installed.");

        return new InstallRecord
        {
            Id = entry.Id,
            Kind = InstallKind.Msix,
            Version = info.Version,
            PackageName = info.Name,
            PackageFullName = info.FullName,
            Path = info.Location,
            ExeName = info.Executable,
            LaunchTarget = info.AppId is null ? null : $"{info.Family}!{info.AppId}",
            AssetName = fileName,
            InstalledAt = DateTimeOffset.UtcNow,
        };
    }

    private static string FriendlyAppxError(CatalogEntry entry, string error)
    {
        if (error.Contains("0x800B0109") || error.Contains("0x800B010A") || error.Contains("0x800B0100") ||
            error.Contains("not trusted", StringComparison.OrdinalIgnoreCase))
            return $"Windows doesn't trust this {entry.Name} package's signature, so it can't be installed from GitHub. " +
                   "The release needs a package signed with a certificate Windows trusts (Microsoft Store builds can't be installed this way).";
        if (error.Contains("0x80073CFB") || error.Contains("conflicts", StringComparison.OrdinalIgnoreCase))
            return $"{entry.Name} is already installed from another source (such as the Microsoft Store) and can't be replaced by this package. Uninstall that copy first.";
        return "Windows couldn't install the package. " + FirstLine(error);
    }

    // ----- portable zip -----

    private static async Task<InstallRecord> InstallPortableAsync(
        CatalogEntry entry, ReleaseInfo release, AppManifest? manifest, InstallRecord? existing,
        string file, string fileName, Func<Task> guard, Action<string> stage, CancellationToken ct)
    {
        var appsRoot = Path.Combine(AppPaths.Apps, entry.Id);
        var target = Path.Combine(appsRoot, SafeSegment(release.Version));

        await guard().ConfigureAwait(false);

        stage("Unpacking…");
        string exe;
        var staging = target + ".new";
        var backup = target + ".rollback";
        Directory.CreateDirectory(appsRoot);

        // Recover an interrupted same-version replacement before starting another attempt. A backup is only
        // created after the replacement has been fully extracted and, when present, signature-verified.
        if (!Directory.Exists(target) && Directory.Exists(backup))
            await Task.Run(() => Directory.Move(backup, target), ct).ConfigureAwait(false);

        string stagedExe;
        try
        {
            stagedExe = await Task.Run(() =>
            {
                if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
                Directory.CreateDirectory(staging);
                ExtractSafely(file, staging, ct);
                return manifest is null
                    ? FindMainExe(staging, entry)
                        ?? throw new UserFacingException($"The {entry.Name} download doesn't contain a program (.exe) to run.")
                    : FindNamedExe(staging, manifest.Exe)
                        ?? throw new UserFacingException($"The {entry.Name} download doesn't contain {manifest.Exe}.");
            }, ct).ConfigureAwait(false);

            if (manifest is not null)
            {
                stage("Checking the signature…");
                await Task.Run(() =>
                {
                    SignatureVerifier.RequireSigner(stagedExe, manifest.SignerThumbprint);
                    // The exe may only be a launcher for a same-named .dll (Porta.exe + Porta.dll); that is signed too.
                    var sibling = Path.ChangeExtension(stagedExe, ".dll");
                    if (File.Exists(sibling)) SignatureVerifier.RequireSigner(sibling, manifest.SignerThumbprint);
                }, ct).ConfigureAwait(false);
            }

            // Keep the previous contents of this version folder until the replacement is in place. This matters
            // when retrying/reinstalling the same version, not just when upgrading to a new version folder.
            var relativeExe = Path.GetRelativePath(staging, stagedExe);
            await Task.Run(() =>
            {
                if (Directory.Exists(target))
                {
                    if (Directory.Exists(backup)) Directory.Delete(backup, recursive: true);
                    Directory.Move(target, backup);
                }

                try
                {
                    Directory.Move(staging, target);
                }
                catch
                {
                    if (!Directory.Exists(target) && Directory.Exists(backup))
                        Directory.Move(backup, target);
                    throw;
                }
            }, ct).ConfigureAwait(false);

            exe = Path.Combine(target, relativeExe);
            try { if (Directory.Exists(backup)) Directory.Delete(backup, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* stale backup is safe to clean on a later attempt */ }
        }
        finally
        {
            try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); } catch { /* ignore */ }
        }

        await Task.Run(() => RemoveOldVersions(appsRoot, target, existing), ct).ConfigureAwait(false);

        return new InstallRecord
        {
            Id = entry.Id,
            Kind = InstallKind.Portable,
            Version = release.Version,
            Path = exe,
            ExeName = Path.GetFileName(exe),
            AssetName = fileName,
            StopCommand = manifest is { StopCommand.Length: > 0 } ? manifest.StopCommand : null,
            RegisterCommand = manifest is { RegisterCommand.Length: > 0 } ? manifest.RegisterCommand : null,
            SignerThumbprint = manifest is null ? null : ReleaseManifest.NormalizeThumbprint(manifest.SignerThumbprint),
            InstalledAt = DateTimeOffset.UtcNow,
        };
    }

    /// <summary>
    /// After a portable install: deletes the version folders under <paramref name="appsRoot"/> except the new one, the
    /// version just replaced and the two newest rollback entries, so rollback has something to go back to.
    /// Explicit paths avoid timestamp ties accidentally deleting a version still listed in history.
    /// User data is stored outside these version folders and is never touched here.
    /// </summary>
    public static void RemoveOldVersions(string appsRoot, string target, InstallRecord? existing)
    {
        var retained = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.GetFullPath(target) };
        void KeepVersion(string? exePath)
        {
            if (string.IsNullOrWhiteSpace(exePath)) return;
            try
            {
                // The version folder directly under appsRoot, not the exe's own folder: a zip often unpacks into a
                // sub-folder (porta\0.3.9\Porta-0.3.9-win-x64\Porta.exe), and keeping only that let 0.3.9 be deleted.
                var root = Path.GetFullPath(appsRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                var full = Path.GetFullPath(exePath);
                if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return;
                var first = full[root.Length..].Split(Path.DirectorySeparatorChar)[0];
                if (Path.Combine(root, first) != full) retained.Add(Path.Combine(root, first));
            }
            catch { /* Ignore malformed legacy history; it must not interrupt a successful install. */ }
        }
        KeepVersion(existing?.Path);
        foreach (var prior in (existing?.History ?? new List<InstallHistoryEntry>()).Take(2))
            KeepVersion(prior.Path);

        foreach (var dir in Directory.EnumerateDirectories(appsRoot))
        {
            if (retained.Contains(Path.GetFullPath(dir))) continue;
            try { Directory.Delete(dir, recursive: true); } catch { /* in use; leave it for a later cleanup */ }
        }
    }

    /// <summary>
    /// The rollback list after installing <paramref name="record"/> over <paramref name="previous"/>: the replaced portable
    /// version first, when its signed exe is still on disk, then the older entries, at most three.
    /// </summary>
    public static List<InstallHistoryEntry> HistoryAfterInstall(InstallRecord? previous, InstallRecord record)
    {
        var history = previous?.History?.ToList() ?? new List<InstallHistoryEntry>();
        if (record.Kind == InstallKind.Portable && previous is { Kind: InstallKind.Portable, Path: { Length: > 0 } oldPath, SignerThumbprint: { Length: > 0 } oldSigner } && File.Exists(oldPath))
        {
            history.Insert(0, new InstallHistoryEntry
            {
                Version = previous.Version, Path = oldPath, ExeName = previous.ExeName ?? Path.GetFileName(oldPath),
                AssetName = previous.AssetName, StopCommand = previous.StopCommand, RegisterCommand = previous.RegisterCommand,
                SignerThumbprint = oldSigner, InstalledAt = previous.InstalledAt,
            });
        }
        return history
            .Where(h => !string.Equals(h.Path, record.Path, StringComparison.OrdinalIgnoreCase))
            .Take(3).ToList();
    }

    /// <summary>
    /// Returns once nothing of the app runs, so its files can be replaced or removed. A running app is asked to close only
    /// when it may be; otherwise, and when it stays open, this throws and nothing has been changed. Never force-closes.
    /// </summary>
    internal static async Task EnsureClosedAsync(CatalogEntry entry, InstallRecord? record, bool mayClose, Action<string> stage, CancellationToken ct)
    {
        if (!await Task.Run(() => RunningApps.IsRunning(entry, record), ct).ConfigureAwait(false)) return;
        if (!mayClose)
        {
            StartupDiagnostics.Write($"{entry.Name} is running, so its files were left alone.");
            throw new AppRunningException(entry.Name, askedToClose: false);
        }
        stage($"Closing {entry.Name}…");
        var closed = await RunningApps.CloseAsync(entry, record, ct).ConfigureAwait(false);
        StartupDiagnostics.Write(closed ? $"{entry.Name} was running and closed when asked." : $"{entry.Name} was asked to close and is still running, so its files were left alone.");
        if (!closed) throw new AppRunningException(entry.Name, askedToClose: true);
    }

    private static string? FindNamedExe(string folder, string exeName) =>
        Directory.EnumerateFiles(folder, exeName, SearchOption.AllDirectories)
            .OrderBy(p => p.Count(c => c == Path.DirectorySeparatorChar))
            .FirstOrDefault();

    private static void ExtractSafely(string zipPath, string destination, CancellationToken ct)
    {
        var root = Path.GetFullPath(destination).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        using var zip = ZipFile.OpenRead(zipPath);
        foreach (var entry in zip.Entries)
        {
            ct.ThrowIfCancellationRequested();
            var full = Path.GetFullPath(Path.Combine(destination, entry.FullName));
            // Refuse entries that would land outside the folder ("zip slip").
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new UserFacingException("The download contains files with unsafe paths, so it was not unpacked.");

            if (string.IsNullOrEmpty(entry.Name)) { Directory.CreateDirectory(full); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            entry.ExtractToFile(full, overwrite: true);
        }
    }

    private static string? FindMainExe(string folder, CatalogEntry entry)
    {
        var exes = Directory.EnumerateFiles(folder, "*.exe", SearchOption.AllDirectories)
            .Where(p =>
            {
                var n = Path.GetFileName(p).ToLowerInvariant();
                return !n.StartsWith("unins") && !n.Contains("vc_redist") && !n.Contains("crashpad") && !n.Contains("createdump");
            })
            .ToList();
        if (exes.Count == 0) return null;

        var byName = exes.FirstOrDefault(p => Path.GetFileNameWithoutExtension(p)
            .Equals(entry.Name, StringComparison.OrdinalIgnoreCase));
        if (byName is not null) return byName;

        // Otherwise the shallowest, then the largest.
        return exes.OrderBy(p => p.Count(c => c == Path.DirectorySeparatorChar))
                   .ThenByDescending(p => new FileInfo(p).Length)
                   .First();
    }

    // ----- setup exe / msi -----

    /// <summary>
    /// Before a setup program described by an integra-app.json runs: it must be validly signed by the certificate
    /// the manifest names and, when the installed version came from such a signed setup, by that same certificate,
    /// so a release published by someone else can't replace it. Returns the thumbprint to record. The certificate
    /// is never trusted or added to Windows; only its thumbprint is compared.
    /// </summary>
    public static string RequireSetupSigner(string setupPath, AppManifest manifest, InstallRecord? existing)
    {
        var expected = ReleaseManifest.NormalizeThumbprint(manifest.SignerThumbprint)
            ?? throw new UserFacingException($"{Path.GetFileName(setupPath)} has no valid signer in its release description, so Integra won't run it.");
        if (existing is { Kind: InstallKind.Installer, SignerThumbprint: { Length: > 0 } pinned }
            && !string.Equals(ReleaseManifest.NormalizeThumbprint(pinned), expected, StringComparison.OrdinalIgnoreCase))
            throw new UserFacingException(
                $"{Path.GetFileName(setupPath)} is signed by a different certificate ({expected}) than the version you have ({pinned}), so Integra won't run it.");
        SignatureVerifier.RequireSigner(setupPath, expected);
        return expected;
    }

    private static async Task<InstallRecord> RunSetupAsync(
        CatalogEntry entry, ReleaseInfo release, InstallRecord? existing, string file, string fileName, string ext, bool silent,
        string? signer, AppManifest? manifest, Func<Task> guard, Action<string> stage, CancellationToken ct)
    {
        // Before the setup starts: some replace files whether the app runs or not, and Capta's force-closes it first.
        await guard().ConfigureAwait(false);

        // The suite's own setups always run quietly: they ask nothing Integra doesn't already know.
        silent = silent || (!entry.IsThirdParty && entry.SilentArgs.Length > 0);
        stage(silent ? "Installing…" : "Waiting for setup…");
        // Silent only where the catalog knows the switches (an .msi always has them); everything else shows its own setup window.
        var psi = ext == ".msi"
            ? new ProcessStartInfo("msiexec.exe", silent ? $"/i \"{file}\" /qn /norestart" : $"/i \"{file}\"") { UseShellExecute = true }
            : silent && entry.SilentArgs.Length > 0
                ? new ProcessStartInfo(file, entry.SilentArgs) { UseShellExecute = true }
                : new ProcessStartInfo(file) { UseShellExecute = true };

        int code;
        try
        {
            using var proc = Process.Start(psi) ?? throw new UserFacingException("Windows didn't start the setup program.");
            await proc.WaitForExitAsync(ct).ConfigureAwait(false);
            code = proc.ExitCode;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            throw new UserFacingException("The setup was cancelled or couldn't start.");
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            throw new UserFacingException($"Windows wouldn't start {fileName} ({ex.Message.TrimEnd('.')}). Check that antivirus isn't blocking it, then try again.", ex);
        }

        if (code != 0)
            throw new UserFacingException($"The {entry.Name} setup didn't finish (exit code {code}).");

        if (existing is { Kind: InstallKind.Portable })
        {
            stage("Removing the old copy…");
            var oldDir = Path.Combine(AppPaths.Apps, entry.Id);
            try { await Task.Run(() => { if (Directory.Exists(oldDir)) Directory.Delete(oldDir, recursive: true); }, ct).ConfigureAwait(false); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* left for the next update; the new install works regardless */ }
        }

        // Windows' installed-programs list says where the setup put the app, so Open works and the next update can close it.
        stage("Finishing…");
        var found = entry.Detect is null
            ? new Dictionary<string, InstallRecord>()
            : await InstalledAppDetector.DetectAsync(new[] { entry }, ct).ConfigureAwait(false);
        found.TryGetValue(entry.Id, out var seen);

        return new InstallRecord
        {
            Id = entry.Id,
            Kind = InstallKind.Installer,
            Version = release.Version,
            Path = seen?.Path,
            ExeName = seen?.ExeName,
            StopCommand = entry.StopCommand.Length > 0 ? entry.StopCommand : null,
            RegisterCommand = manifest is { RegisterCommand.Length: > 0 } ? manifest.RegisterCommand : null,
            AssetName = fileName,
            SignerThumbprint = signer,
            InstalledAt = DateTimeOffset.UtcNow,
        };
    }

    /// <summary>
    /// Runs the uninstaller a suite app's setup registered (Inno Setup's QuietUninstallString) without windows, and
    /// waits until its program file is gone. False when Windows lists no quiet uninstaller for it.
    /// </summary>
    private static async Task<bool> RunQuietUninstallAsync(CatalogEntry entry, InstallRecord record, Action<string> stage, CancellationToken ct)
    {
        var program = InstalledAppDetector.MatchProgram(InstalledAppDetector.RuleFor(entry), await Task.Run(InstalledAppDetector.ReadRegistry, ct).ConfigureAwait(false));
        if (program?.QuietUninstallString is not { Length: > 0 } command) return false;
        var match = System.Text.RegularExpressions.Regex.Match(command.Trim(), "^\"([^\"]+)\"\\s*(.*)$");
        if (!match.Success || !File.Exists(match.Groups[1].Value)) return false;

        stage("Removing…");
        var psi = new ProcessStartInfo(match.Groups[1].Value, $"{match.Groups[2].Value} /VERYSILENT /SUPPRESSMSGBOXES /NORESTART".Trim())
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        using (var proc = Process.Start(psi) ?? throw new UserFacingException($"Windows didn't start {entry.Name}'s uninstaller."))
            await proc.WaitForExitAsync(ct).ConfigureAwait(false);

        // Inno's uninstaller hands over to a copy of itself and returns at once, so wait for the program to go.
        var until = DateTime.UtcNow + TimeSpan.FromMinutes(3);
        while (record.Path is { Length: > 0 } exe && File.Exists(exe))
        {
            if (DateTime.UtcNow > until)
                throw new UserFacingException($"{entry.Name}'s uninstaller didn't finish. Remove it from Settings > Apps > Installed apps.");
            await Task.Delay(TimeSpan.FromSeconds(1), ct).ConfigureAwait(false);
        }
        return true;
    }

    // ----- command-line tools (Vencord) -----

    private static async Task<InstallRecord> InstallToolAsync(
        CatalogEntry entry, ReleaseInfo release, string file, string fileName, Action<string> stage, CancellationToken ct)
    {
        var tool = entry.Tool!;
        if (tool.RequiresProgram.Length > 0 && !IsProgramInstalled(tool.RequiresProgram))
            throw new UserFacingException($"{entry.Name} changes {tool.RequiresProgram}, which isn't installed. Install {tool.RequiresProgram} first.");

        if (tool.ReadyPath.Length > 0 && !PathGlob.DirectoryExists(tool.ReadyPath))
        {
            // The program was just installed and is still downloading its own parts on first start.
            stage($"Waiting for {tool.RequiresProgram} to finish setting up…");
            var until = DateTime.UtcNow + TimeSpan.FromMinutes(4);
            while (!PathGlob.DirectoryExists(tool.ReadyPath))
            {
                if (DateTime.UtcNow > until)
                    throw new UserFacingException($"{tool.RequiresProgram} hasn't finished setting itself up. Let it open and finish, then try {entry.Name} again.");
                await Task.Delay(TimeSpan.FromSeconds(3), ct).ConfigureAwait(false);
            }
        }

        // The tool stays in Integra's own folder so it can repair or undo its change later.
        var dir = Path.Combine(AppPaths.Tools, entry.Id);
        Directory.CreateDirectory(dir);
        var exe = Path.Combine(dir, fileName);
        File.Copy(file, exe, overwrite: true);

        stage($"Applying {entry.Name}…");
        await RunToolAsync(exe, tool.InstallArgs, entry.Name, ct).ConfigureAwait(false);
        RequireApplied(entry);

        return new InstallRecord
        {
            Id = entry.Id,
            Kind = InstallKind.Tool,
            Version = release.Version,
            Path = exe,
            RepairArgs = tool.RepairArgs,
            UninstallArgs = tool.UninstallArgs,
            AssetName = fileName,
            InstalledAt = DateTimeOffset.UtcNow,
        };
    }

    /// <summary>Runs the saved tool again with its repair switches.</summary>
    public static async Task RepairToolAsync(CatalogEntry entry, InstallRecord record, CancellationToken ct)
    {
        if (record.Path is not { Length: > 0 } exe || !File.Exists(exe) || string.IsNullOrEmpty(record.RepairArgs))
            throw new UserFacingException($"Integra can't repair {entry.Name}: its tool is missing. Install it again.");
        await RunToolAsync(exe, record.RepairArgs, entry.Name, ct).ConfigureAwait(false);
        RequireApplied(entry);
    }

    /// <summary>
    /// Vencord's installer reports success even when it couldn't download Vencord and changed nothing, so the result is
    /// checked on disk rather than trusted.
    /// </summary>
    private static void RequireApplied(CatalogEntry entry)
    {
        if (entry.Tool?.IsApplied() == false)
            throw new UserFacingException($"{entry.Name}'s tool finished but {entry.Tool.RequiresProgram} wasn't changed. " +
                "Check the internet connection, close it and try again.");
    }

    private static async Task RunToolAsync(string exe, string args, string name, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(exe, args)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var proc = Process.Start(psi) ?? throw new UserFacingException($"Windows didn't start {name}'s tool.");
        var output = proc.StandardOutput.ReadToEndAsync(ct);
        var error = proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct).ConfigureAwait(false);
        if (proc.ExitCode != 0)
            throw new UserFacingException($"{name}'s tool didn't finish (code {proc.ExitCode}). {FirstLine(await error.ConfigureAwait(false) + await output.ConfigureAwait(false))}".Trim());
    }

    private static bool IsProgramInstalled(string displayName)
    {
        var rule = new DetectRule { DisplayName = displayName };
        return InstalledAppDetector.MatchProgram(rule, InstalledAppDetector.ReadRegistry()) is not null;
    }

    // ---------- open / uninstall ----------

    public static bool CanOpen(CatalogEntry entry, InstallRecord record) =>
        (entry.LaunchPath.Length > 0 && File.Exists(Environment.ExpandEnvironmentVariables(entry.LaunchPath))) || CanOpen(record);

    public static bool CanOpen(InstallRecord record) => record.Kind switch
    {
        InstallKind.Msix => !string.IsNullOrEmpty(record.LaunchTarget),
        InstallKind.Portable => !string.IsNullOrEmpty(record.Path) && File.Exists(record.Path),
        InstallKind.Installer => !string.IsNullOrEmpty(record.Path) && (File.Exists(record.Path) || PackageTarget(record) is not null),
        _ => false,
    };

    /// <summary>Capta's setup installs a Windows app package, whose files can't be started directly: its name to Windows, while its folder is there.</summary>
    internal static string? PackageTarget(InstallRecord record) =>
        record is { Kind: InstallKind.Installer, Path: { Length: > 0 } folder } && Directory.Exists(folder) ? PackagedApp.Id(folder) : null;

    /// <summary>The Settings address for an app's own page in Default apps. Windows alone may change a default, so Integra only takes the person there.</summary>
    public static string DefaultAppsUri(CatalogEntry entry)
    {
        var name = entry.DefaultAppName.Length > 0 ? entry.DefaultAppName : entry.Name;
        return "ms-settings:defaultapps?registeredAppUser=" + Uri.EscapeDataString(name);
    }

    public static void OpenDefaultApps(CatalogEntry entry) =>
        Process.Start(new ProcessStartInfo(DefaultAppsUri(entry)) { UseShellExecute = true });

    /// <summary>Starts the app through its catalog launcher when it has one (Discord's Update.exe), otherwise as <see cref="Open(InstallRecord, string?)"/>.</summary>
    public static void Open(CatalogEntry entry, InstallRecord record, string? arguments = null)
    {
        var launcher = entry.LaunchPath.Length > 0 ? Environment.ExpandEnvironmentVariables(entry.LaunchPath) : "";
        if (launcher.Length > 0 && File.Exists(launcher))
        {
            var args = string.Join(" ", new[] { entry.LaunchArgs, arguments ?? "" }.Where(a => a.Length > 0));
            Process.Start(new ProcessStartInfo(launcher, args)
            {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(launcher)!,
            });
            return;
        }
        Open(record, arguments);
    }

    public static void Open(InstallRecord record, string? arguments = null)
    {
        switch (record.Kind)
        {
            case InstallKind.Msix when !string.IsNullOrEmpty(record.LaunchTarget):
                Process.Start(new ProcessStartInfo("explorer.exe", $"shell:AppsFolder\\{record.LaunchTarget}") { UseShellExecute = true });
                break;
            case InstallKind.Installer when PackageTarget(record) is { } target:
                Process.Start(new ProcessStartInfo("explorer.exe", $"shell:AppsFolder\\{target}") { UseShellExecute = true });
                break;
            case InstallKind.Portable or InstallKind.Installer when !string.IsNullOrEmpty(record.Path) && File.Exists(record.Path):
                Process.Start(new ProcessStartInfo(record.Path, arguments ?? "")
                {
                    UseShellExecute = true,
                    WorkingDirectory = Path.GetDirectoryName(record.Path)!,
                });
                break;
            default:
                throw new UserFacingException("Integra doesn't know how to open this app. Start it from the Start menu.");
        }
    }

    /// <summary>Switches a portable app to a previously retained version after rechecking its publisher signature.</summary>
    public async Task<InstallRecord> RestorePortableAsync(
        CatalogEntry entry, InstallRecord current, InstallHistoryEntry target,
        Action<string> stage, CancellationToken ct)
    {
        current.History ??= new List<InstallHistoryEntry>();
        if (current.Kind != InstallKind.Portable || string.IsNullOrWhiteSpace(target.SignerThumbprint))
            throw new UserFacingException("This version doesn't have the signature information required for a safe rollback.");

        var appRoot = Path.GetFullPath(Path.Combine(AppPaths.Apps, entry.Id)).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var targetExe = Path.GetFullPath(target.Path);
        if (!targetExe.StartsWith(appRoot, StringComparison.OrdinalIgnoreCase) || !File.Exists(targetExe))
            throw new UserFacingException("The previous version is no longer available in Integra's app folder.");

        stage("Checking the previous version's signature…");
        await Task.Run(() =>
        {
            SignatureVerifier.RequireSigner(targetExe, target.SignerThumbprint);
            var sibling = Path.ChangeExtension(targetExe, ".dll");
            if (File.Exists(sibling)) SignatureVerifier.RequireSigner(sibling, target.SignerThumbprint);
        }, ct).ConfigureAwait(false);

        await EnsureClosedAsync(entry, current, mayClose: true, stage, ct).ConfigureAwait(false);
        var history = current.History
            .Where(h => !string.IsNullOrWhiteSpace(h.Path) &&
                !string.Equals(Path.GetFullPath(h.Path), targetExe, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (!string.IsNullOrWhiteSpace(current.SignerThumbprint) && current.Path is { Length: > 0 } currentPath && File.Exists(currentPath))
        {
            history.Insert(0, new InstallHistoryEntry
            {
                Version = current.Version, Path = currentPath, ExeName = current.ExeName ?? Path.GetFileName(currentPath),
                AssetName = current.AssetName, StopCommand = current.StopCommand, RegisterCommand = current.RegisterCommand,
                SignerThumbprint = current.SignerThumbprint, InstalledAt = current.InstalledAt,
            });
        }

        return new InstallRecord
        {
            Id = entry.Id, Kind = InstallKind.Portable, Version = target.Version,
            Path = targetExe, ExeName = target.ExeName, AssetName = target.AssetName,
            StopCommand = target.StopCommand, RegisterCommand = target.RegisterCommand, SignerThumbprint = target.SignerThumbprint,
            InstalledAt = target.InstalledAt,
            History = history.Take(3).ToList(),
        };
    }

    /// <summary>Removes the app. The app's own data and settings are left alone.</summary>
    public async Task UninstallAsync(CatalogEntry entry, InstallRecord record, Action<string> stage, CancellationToken ct)
    {
        if (record.IsDetected)
        {
            // Integra didn't install this copy, so Windows' own list is the place to remove it.
            Process.Start(new ProcessStartInfo("ms-settings:appsfeatures") { UseShellExecute = true });
            return;
        }

        await EnsureClosedAsync(entry, record, mayClose: true, stage, ct).ConfigureAwait(false);

        switch (record.Kind)
        {
            case InstallKind.Msix:
            {
                stage("Removing…");
                // Look the package up again so the name we remove is the one Windows has now.
                var current = record.PackageName is null ? null
                    : (await QueryPackagesAsync(new[] { record.PackageName }, ct).ConfigureAwait(false)).GetValueOrDefault(record.PackageName);
                var fullName = current?.FullName ?? record.PackageFullName;
                if (fullName is null) break; // already gone

                var result = await PowerShell.RunAsync(
                    "$ErrorActionPreference='Stop'; Remove-AppxPackage -Package $env:INTEGRA_FULLNAME",
                    new() { ["INTEGRA_FULLNAME"] = fullName }, ct).ConfigureAwait(false);
                if (result.ExitCode != 0)
                    throw new UserFacingException("Windows couldn't remove the package. " + FirstLine(result.Error));
                break;
            }
            case InstallKind.Portable:
            {
                stage("Removing…");
                await AppUninstallCleanup.RunAsync(entry, record, ct).ConfigureAwait(false);
                var dir = Path.Combine(AppPaths.Apps, entry.Id);
                await Task.Run(() => { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }, ct).ConfigureAwait(false);
                break;
            }
            case InstallKind.Tool:
            {
                stage("Undoing…");
                if (record.Path is { Length: > 0 } exe && File.Exists(exe) && !string.IsNullOrEmpty(record.UninstallArgs))
                    await RunToolAsync(exe, record.UninstallArgs, entry.Name, ct).ConfigureAwait(false);
                var dir = Path.Combine(AppPaths.Tools, entry.Id);
                await Task.Run(() => { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }, ct).ConfigureAwait(false);
                break;
            }
            case InstallKind.Installer when !string.IsNullOrEmpty(record.WingetId):
                stage("Removing with winget…");
                await Winget.UninstallAsync(record.WingetId, entry.Name, ct).ConfigureAwait(false);
                break;
            case InstallKind.Installer when !entry.IsThirdParty && await RunQuietUninstallAsync(entry, record, stage, ct).ConfigureAwait(false):
                break;
            default:
                // Integra didn't install this one, so Windows' own list is the right place to remove it.
                Process.Start(new ProcessStartInfo("ms-settings:appsfeatures") { UseShellExecute = true });
                break;
        }
    }

    // ---------- checking what Windows has ----------

    public sealed record PackageInfo(string Name, string Version, string FullName, string Family, string? Location, string? AppId, string? Executable);

    /// <summary>Looks up installed MSIX packages by identity name (one PowerShell call for the whole list).</summary>
    public static async Task<Dictionary<string, PackageInfo>> QueryPackagesAsync(IEnumerable<string> names, CancellationToken ct)
    {
        var list = names.Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var found = new Dictionary<string, PackageInfo>(StringComparer.OrdinalIgnoreCase);
        if (list.Count == 0) return found;

        const string script =
            "$ErrorActionPreference='Stop'; [Console]::OutputEncoding=[Text.Encoding]::UTF8; " +
            "$n = $env:INTEGRA_NAMES -split '\\|'; " +
            "$r = @(Get-AppxPackage | Where-Object { $n -contains $_.Name } | Sort-Object Version -Descending | " +
            "ForEach-Object { $app = $null; try { $app = @((Get-AppxPackageManifest -Package $_.PackageFullName).Package.Applications.Application)[0] } catch {}; " +
            "[pscustomobject]@{ Name=$_.Name; Version=[string]$_.Version; FullName=$_.PackageFullName; Family=$_.PackageFamilyName; Location=$_.InstallLocation; AppId=[string]$app.Id; Exe=[string]$app.Executable } }); " +
            "if ($r.Count -gt 0) { ConvertTo-Json -InputObject $r -Compress }";

        var result = await PowerShell.RunAsync(script, new() { ["INTEGRA_NAMES"] = string.Join('|', list) }, ct).ConfigureAwait(false);
        if (result.ExitCode != 0 || string.IsNullOrWhiteSpace(result.Output)) return found;

        using var doc = JsonDocument.Parse(result.Output);
        var items = doc.RootElement.ValueKind == JsonValueKind.Array
            ? doc.RootElement.EnumerateArray().ToList()
            : new List<JsonElement> { doc.RootElement };
        foreach (var e in items)
        {
            string S(string n) => e.TryGetProperty(n, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() ?? "" : "";
            var name = S("Name");
            if (found.ContainsKey(name)) continue; // newest first, keep the first
            var location = S("Location");
            string? appId = S("AppId") is { Length: > 0 } id ? id : null;
            string? exe = S("Exe") is { Length: > 0 } x ? Path.GetFileName(x) : null;
            if (appId is null) (appId, exe) = ReadManifestApp(location);
            found[name] = new PackageInfo(name, S("Version"), S("FullName"), S("Family"), location, appId, exe);
        }
        return found;
    }

    private static (string? AppId, string? Executable) ReadManifestApp(string location)
    {
        try
        {
            var manifest = Path.Combine(location, "AppxManifest.xml");
            if (!File.Exists(manifest)) return (null, null);
            var app = XDocument.Load(manifest).Descendants().FirstOrDefault(e => e.Name.LocalName == "Application");
            return (app?.Attribute("Id")?.Value, app?.Attribute("Executable")?.Value is { } x ? Path.GetFileName(x) : null);
        }
        catch { return (null, null); }
    }

    private static string? ReadPackageIdentityName(string packagePath)
    {
        try
        {
            using var zip = ZipFile.OpenRead(packagePath);
            var entry = zip.GetEntry("AppxManifest.xml") ?? zip.GetEntry("AppxMetadata/AppxBundleManifest.xml");
            if (entry is null) return null;
            using var s = entry.Open();
            var identity = XDocument.Load(s).Descendants().FirstOrDefault(e => e.Name.LocalName == "Identity");
            return identity?.Attribute("Name")?.Value;
        }
        catch { return null; }
    }

    private static async Task<bool> FindRunningAsync(string packageName, CancellationToken ct)
    {
        var info = (await QueryPackagesAsync(new[] { packageName }, ct).ConfigureAwait(false)).GetValueOrDefault(packageName);
        return info?.Executable is { Length: > 0 } exe && AppStopper.IsRunning(exe);
    }

    // ---------- helpers ----------

    private static string SafeSegment(string text)
    {
        var sb = new StringBuilder();
        foreach (var c in text) sb.Append(char.IsLetterOrDigit(c) || c is '.' or '-' or '_' ? c : '_');
        return sb.Length == 0 ? "current" : sb.ToString();
    }

    private static string FirstLine(string text)
    {
        var line = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "";
        return line.Length > 300 ? line[..300] + "…" : line;
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { /* ignore */ }
    }
}

/// <summary>Runs a PowerShell command with values passed as environment variables (never spliced into the script text).</summary>
internal static class PowerShell
{
    public sealed record Result(int ExitCode, string Output, string Error);

    public static async Task<Result> RunAsync(string script, Dictionary<string, string> env, CancellationToken ct)
    {
        var psi = new ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        psi.ArgumentList.Add("-NoProfile");
        psi.ArgumentList.Add("-NonInteractive");
        psi.ArgumentList.Add("-ExecutionPolicy");
        psi.ArgumentList.Add("Bypass");
        psi.ArgumentList.Add("-Command");
        psi.ArgumentList.Add(script);
        foreach (var (k, v) in env) psi.Environment[k] = v;

        using var proc = Process.Start(psi) ?? throw new UserFacingException("Couldn't start Windows PowerShell.");
        var stdout = proc.StandardOutput.ReadToEndAsync(ct);
        var stderr = proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct).ConfigureAwait(false);
        return new Result(proc.ExitCode, (await stdout.ConfigureAwait(false)).Trim(), (await stderr.ConfigureAwait(false)).Trim());
    }
}
