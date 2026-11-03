using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Integra.Models;
using Integra.Services;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Integra.Tests;

/// <summary>
/// Runs only when INTEGRA_FIXTURES points at a folder of stand-in Porta releases (one sub-folder per version holding
/// the zip, SHA256SUMS.txt, integra-app.json and Porta-signing.cer). These tests start and stop a real Porta.
/// </summary>
public sealed class FixtureFactAttribute : FactAttribute
{
    public FixtureFactAttribute()
    {
        if (Fx.Dir is null) Skip = "Set INTEGRA_FIXTURES to run this test.";
        else if (Process.GetProcessesByName("Porta").Length > 0) Skip = "Porta is running on this PC; close it first.";
    }
}

/// <summary>Runs only when INTEGRA_LIVE=1: talks to the real GitHub and also needs the fixtures.</summary>
public sealed class LiveFactAttribute : FactAttribute
{
    public LiveFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("INTEGRA_LIVE") != "1") Skip = "Set INTEGRA_LIVE=1 (and INTEGRA_FIXTURES) to run this test against GitHub.";
        else if (Fx.Dir is null) Skip = "Set INTEGRA_FIXTURES too.";
        else if (Process.GetProcessesByName("Porta").Length > 0) Skip = "Porta is running on this PC; close it first.";
    }
}

internal static class Fx
{
    public static string? Dir => Environment.GetEnvironmentVariable("INTEGRA_FIXTURES") is { Length: > 0 } d && Directory.Exists(d) ? d : null;

    public static readonly CatalogEntry Porta = new() { Id = "porta", Name = "Porta", Owner = "stephenstirling", Repo = "porta" };

    /// <summary>A throw-away copy of one fixture release folder, so a test can damage it.</summary>
    public static string CopyRelease(string version, string into)
    {
        var dest = Path.Combine(into, version);
        Directory.CreateDirectory(dest);
        foreach (var f in Directory.GetFiles(Path.Combine(Dir!, version))) File.Copy(f, Path.Combine(dest, Path.GetFileName(f)));
        return dest;
    }

    public static string Sha256(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();

    /// <summary>Rewrites SHA256SUMS.txt so it describes the files as they are now.</summary>
    public static void RewriteSums(string releaseDir)
    {
        var lines = Directory.GetFiles(releaseDir)
            .Where(f => Path.GetFileName(f) is not "SHA256SUMS.txt")
            .Select(f => $"{Sha256(f)}  {Path.GetFileName(f)}");
        File.WriteAllText(Path.Combine(releaseDir, "SHA256SUMS.txt"), string.Join("\n", lines) + "\n");
    }

    public static string ZipOf(string releaseDir) => Directory.GetFiles(releaseDir, "*.zip").Single();
}

/// <summary>A pretend github.com: serves release files from disk and describes them the way GitHub's API does.</summary>
internal sealed class FakeGitHub : HttpMessageHandler
{
    private readonly Dictionary<string, string> _files = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Adds the files in <paramref name="dir"/> as the release <paramref name="tag"/> and returns what GitHub's API would say about it.</summary>
    public ReleaseInfo Add(string tag, string dir, Func<string, bool>? withoutDigest = null, Func<string, bool>? hidden = null)
    {
        var assets = new List<object>();
        foreach (var f in Directory.GetFiles(dir).OrderBy(f => f))
        {
            var name = Path.GetFileName(f);
            if (hidden?.Invoke(name) == true) continue;
            var url = $"https://github.com/stephenstirling/porta/releases/download/{tag}/{name}";
            _files[url] = f;
            assets.Add(new
            {
                name, size = new FileInfo(f).Length, browser_download_url = url,
                digest = withoutDigest?.Invoke(name) == true ? null : "sha256:" + Fx.Sha256(f),
            });
        }
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(new { tag_name = tag, html_url = "", body = "", assets }));
        return GitHubReleaseClient.Parse(doc.RootElement);
    }

    public void Install() => GitHubReleaseClient.UseHandlerForTests(this);

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (request.RequestUri is { } uri && _files.TryGetValue(uri.ToString(), out var path))
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = request, Content = new ByteArrayContent(File.ReadAllBytes(path)) };
            return Task.FromResult(response);
        }
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = request });
    }
}

/// <summary>Gives each test its own Integra data folder (never the real one) and makes sure no Porta is left running.</summary>
public abstract class IsolatedInstallTest : IDisposable
{
    protected readonly string Work = Path.Combine(Path.GetTempPath(), "integra-test-" + Guid.NewGuid().ToString("N"));
    private readonly string _originalRoot = AppPaths.Root;
    protected readonly InstallerService Installer = new();

    protected IsolatedInstallTest()
    {
        Directory.CreateDirectory(Work);
        AppPaths.Root = Path.Combine(Work, "IntegraData");
    }

    protected Task<InstallRecord> InstallAsync(ReleaseInfo release, InstallRecord? existing = null, Action<string>? stage = null) =>
        Installer.InstallAsync(Fx.Porta, release, existing, new Progress<double>(), stage ?? (_ => { }), CancellationToken.None);

    protected static string Run(string exe, string args, out int exitCode)
    {
        var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
        using var p = Process.Start(psi)!;
        var text = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        exitCode = p.ExitCode;
        return text.Trim();
    }

    /// <summary>Starts Porta and waits until it is really up (0.2.0 and later answer --status).</summary>
    protected static void StartPorta(string exe, bool waitForStatus = true)
    {
        Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! })!.Dispose();
        var until = DateTime.UtcNow.AddSeconds(15);
        while (DateTime.UtcNow < until)
        {
            Thread.Sleep(300);
            if (Process.GetProcessesByName("Porta").Length == 0) continue;
            if (!waitForStatus) { Thread.Sleep(3000); return; }
            Run(exe, "--status", out var code);
            if (code == 0) return;
        }
        throw new TimeoutException("Porta didn't start.");
    }

    protected static bool PortaRunning() => Process.GetProcessesByName("Porta").Length > 0;

    public void Dispose()
    {
        foreach (var p in Process.GetProcessesByName("Porta")) { try { p.Kill(); p.WaitForExit(5000); } catch { } p.Dispose(); }
        AppPaths.Root = _originalRoot;
        try { Directory.Delete(Work, recursive: true); } catch { }
    }
}
