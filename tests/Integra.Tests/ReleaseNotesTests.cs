using System.Diagnostics;
using System.Runtime.CompilerServices;
using Xunit;

namespace Integra.Tests;

/// <summary>
/// tools/New-ReleaseNotes.ps1 only tells people to run `gh attestation verify` when the release workflow made an
/// attestation (it can't for a private repository), so the notes never point at a check that would fail.
/// </summary>
public class ReleaseNotesTests
{
    private static string RepoFile(string relative, [CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", relative));

    private static string Run(string exe, string args, string dir)
    {
        var start = new ProcessStartInfo(exe, args)
        {
            WorkingDirectory = dir, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
        };
        using var p = Process.Start(start)!;
        var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        p.WaitForExit();
        Assert.True(p.ExitCode == 0, $"{exe} {args} failed: {output}");
        return output;
    }

    /// <summary>Runs the script in a scratch repository with one commit, and returns the notes it writes.</summary>
    private static string Notes(bool attested)
    {
        var dir = Path.Combine(Path.GetTempPath(), "integra-notes-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            Run("git", "init -q", dir);
            Run("git", "-c user.name=Test -c user.email=test@example.com commit -q --allow-empty -m \"A change\"", dir);
            var output = Path.Combine(dir, "notes.md");
            Run("powershell.exe", $"-NoProfile -ExecutionPolicy Bypass -File \"{RepoFile("tools/New-ReleaseNotes.ps1")}\" " +
                $"-Version 1.2.3 -Thumbprint ABC123 -OutFile \"{output}\"" + (attested ? " -Attested" : ""), dir);
            return File.ReadAllText(output);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    [Fact]
    public void Without_an_attestation_the_notes_do_not_mention_one()
    {
        var notes = Notes(attested: false);
        Assert.DoesNotContain("attestation", notes);
        Assert.DoesNotContain("Who built it", notes);
        Assert.Contains("- **Checksum:**", notes);
        Assert.Contains("\n- **Signature:**", notes);                         // the list carries on with no gap
        Assert.Contains("ABC123", notes);
    }

    [Fact]
    public void With_an_attestation_the_notes_say_how_to_check_it()
    {
        var notes = Notes(attested: true);
        Assert.Contains("- **Who built it:** with the [GitHub CLI](https://cli.github.com/), run `gh attestation verify .\\Integra-1.2.3-win-x64.zip -R stephenstirling/integra`.", notes);
        Assert.Contains("SHA256SUMS.txt**.\n- **Who built it:**", notes);
        Assert.Contains("repository's release workflow.\n- **Signature:**", notes);
    }

    [Fact]
    public void The_workflow_passes_Attested_by_the_same_rule_as_its_attest_step()
    {
        var workflow = File.ReadAllText(RepoFile(".github/workflows/release.yml"));
        Assert.Contains("if: ${{ !github.event.repository.private }}", workflow);     // the attest step
        Assert.Contains("PRIVATE: ${{ github.event.repository.private }}", workflow);
        Assert.Contains("if ($env:PRIVATE -ne 'true') { $notesArgs.Attested = $true }", workflow);
    }
}
