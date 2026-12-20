using System.Diagnostics;
using System.Text;

namespace Integra.Services;

/// <summary>
/// Updates apps installed for all users (in Program Files) together, under one Windows administrator prompt: a single
/// elevated PowerShell runs winget's upgrade for each app in turn and writes each exit code to a results file Integra reads
/// back. Started only from the Updates page's "Update all-users apps" button, never by an automatic update.
/// </summary>
public static class AllUsersUpdate
{
    /// <summary>Windows' answer when the person chose No at the administrator prompt.</summary>
    public const int Cancelled = 1223;

    /// <summary>
    /// The script the elevated PowerShell runs. Only valid winget ids get in, and the results path is quoted as a literal,
    /// so nothing in it can become a command. Passed with -EncodedCommand, never saved to a file another program could change.
    /// </summary>
    public static string Script(IReadOnlyList<string> wingetIds, string resultsPath)
    {
        if (wingetIds.Count == 0 || wingetIds.Any(id => !Winget.IsValidId(id))) throw new ArgumentException("Only valid winget ids can be updated.", nameof(wingetIds));
        var path = "'" + resultsPath.Replace("'", "''") + "'";
        var script = new StringBuilder("$ErrorActionPreference = 'Continue'\n");
        foreach (var id in wingetIds)
        {
            script.Append($"winget upgrade --id {id} --exact --source winget --silent --accept-package-agreements --accept-source-agreements --disable-interactivity | Out-Null\n");
            script.Append($"Add-Content -LiteralPath {path} -Value (\"{id}=\" + $LASTEXITCODE)\n");
        }
        return script.ToString();
    }

    public static string Arguments(string script) =>
        "-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -EncodedCommand " +
        Convert.ToBase64String(Encoding.Unicode.GetBytes(script));

    /// <summary>Each id's winget exit code from the results file ("Vendor.App=0" per line); an id without a line didn't finish.</summary>
    public static Dictionary<string, int> ParseResults(string text)
    {
        var results = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in text.Split('\n'))
        {
            var at = line.IndexOf('=');
            if (at <= 0 || !int.TryParse(line[(at + 1)..].Trim(), out var code)) continue;
            var id = line[..at].Trim();
            if (Winget.IsValidId(id)) results[id] = code;
        }
        return results;
    }

    /// <summary>Tests only: replaces starting the elevated process (arguments in, exit code out).</summary>
    internal static Func<string, CancellationToken, Task<int>> Runner = RunElevatedAsync;

    /// <summary>
    /// Runs winget's upgrade for each id under one administrator prompt and returns each id's exit code. Throws
    /// <see cref="OperationCanceledException"/> when the person says No at the prompt.
    /// </summary>
    public static async Task<Dictionary<string, int>> RunAsync(IReadOnlyList<string> wingetIds, CancellationToken ct)
    {
        var results = Path.Combine(Path.GetTempPath(), $"integra-all-users-{Guid.NewGuid():N}.txt");
        try
        {
            await Runner(Arguments(Script(wingetIds, results)), ct).ConfigureAwait(false);
            return ParseResults(File.Exists(results) ? await File.ReadAllTextAsync(results, ct).ConfigureAwait(false) : "");
        }
        finally
        {
            try { File.Delete(results); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static async Task<int> RunElevatedAsync(string arguments, CancellationToken ct)
    {
        var psi = new ProcessStartInfo("powershell.exe", arguments)
        {
            UseShellExecute = true,
            Verb = "runas",   // the one administrator prompt
            WindowStyle = ProcessWindowStyle.Hidden,
        };
        try
        {
            using var process = Process.Start(psi) ?? throw new InvalidOperationException("PowerShell did not start.");
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
            return process.ExitCode;
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == Cancelled)
        {
            throw new OperationCanceledException("The administrator prompt was declined.", ex);
        }
    }
}
