using System.Runtime.CompilerServices;
using System.Text;
using Integra.Services;
using Xunit;

namespace Integra.Tests;

/// <summary>
/// Apps installed for all users update together under one administrator prompt, only when the person clicks the button,
/// skipping apps that are running. All apps here are made up.
/// </summary>
public class AllUsersUpdateTests : IDisposable
{
    private readonly Func<string, CancellationToken, Task<int>> _original = AllUsersUpdate.Runner;
    public void Dispose() => AllUsersUpdate.Runner = _original;

    private static string Decode(string arguments) =>
        Encoding.Unicode.GetString(Convert.FromBase64String(arguments[(arguments.LastIndexOf(' ') + 1)..]));

    [Fact]
    public void One_script_upgrades_every_app_in_turn_and_writes_each_result()
    {
        var script = AllUsersUpdate.Script(new[] { "Example.Player", "Example.Browser" }, @"C:\Temp\results.txt");
        Assert.Equal(2, script.Split('\n').Count(l => l.StartsWith("winget upgrade --id ")));
        Assert.Contains("winget upgrade --id Example.Player --exact --source winget --silent --accept-package-agreements --accept-source-agreements --disable-interactivity", script);
        Assert.Contains("Add-Content -LiteralPath 'C:\\Temp\\results.txt' -Value (\"Example.Browser=\" + $LASTEXITCODE)", script);
        Assert.True(script.IndexOf("Example.Player", StringComparison.Ordinal) < script.IndexOf("Example.Browser", StringComparison.Ordinal));
    }

    [Fact]
    public void Nothing_but_valid_ids_and_a_quoted_path_gets_into_the_script()
    {
        Assert.Throws<ArgumentException>(() => AllUsersUpdate.Script(new[] { "Example.Player; Remove-Item C:\\" }, "r.txt"));
        Assert.Throws<ArgumentException>(() => AllUsersUpdate.Script(Array.Empty<string>(), "r.txt"));
        Assert.Contains("-LiteralPath 'C:\\it''s\\r.txt'", AllUsersUpdate.Script(new[] { "Example.Player" }, @"C:\it's\r.txt"));
    }

    [Fact]
    public void The_script_goes_encoded_on_the_command_line_not_in_a_file()
    {
        var script = AllUsersUpdate.Script(new[] { "Example.Player" }, @"C:\Temp\r.txt");
        var arguments = AllUsersUpdate.Arguments(script);
        Assert.StartsWith("-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -EncodedCommand ", arguments);
        Assert.Equal(script, Decode(arguments));
    }

    [Fact]
    public void Results_are_read_per_app_and_junk_is_ignored()
    {
        var results = AllUsersUpdate.ParseResults("Example.Player=0\r\nExample.Browser=-1978335189\r\nnot a line\r\n--bad=0\r\n");
        Assert.Equal(new Dictionary<string, int> { ["Example.Player"] = 0, ["Example.Browser"] = -1978335189 }, results);
    }

    [Fact]
    public async Task One_run_covers_all_the_apps_and_their_results_come_back()
    {
        var runs = new List<string>();
        AllUsersUpdate.Runner = (arguments, _) =>
        {
            runs.Add(arguments);
            var script = Decode(arguments);
            var path = script[(script.IndexOf("-LiteralPath '", StringComparison.Ordinal) + 14)..];
            path = path[..path.IndexOf("' ", StringComparison.Ordinal)].Replace("''", "'");
            File.WriteAllText(path, "Example.Player=0\nExample.Browser=1\n");
            return Task.FromResult(0);
        };
        var results = await AllUsersUpdate.RunAsync(new[] { "Example.Player", "Example.Browser" }, CancellationToken.None);
        Assert.Single(runs);   // one prompt
        Assert.Equal(0, results["Example.Player"]);
        Assert.Equal(1, results["Example.Browser"]);
    }

    [Fact]
    public async Task Saying_no_at_the_prompt_updates_nothing()
    {
        AllUsersUpdate.Runner = (_, _) => throw new OperationCanceledException();
        await Assert.ThrowsAsync<OperationCanceledException>(() => AllUsersUpdate.RunAsync(new[] { "Example.Player" }, CancellationToken.None));
    }

    private static string RepoFile(string relative, [CallerFilePath] string here = "") =>
        File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", relative))).Replace("\r\n", "\n");

    [Fact]
    public void Nothing_runs_as_administrator_unless_the_button_is_clicked()
    {
        var src = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", "src", "Integra"));
        var files = Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .ToDictionary(f => Path.GetRelativePath(src, f).Replace('\\', '/'), f => File.ReadAllText(f));
        // "runas" appears only where the elevated run starts.
        Assert.Equal(new[] { "Services/AllUsersUpdate.cs" }, files.Where(f => f.Value.Contains("\"runas\"")).Select(f => f.Key));
        Assert.Equal(new[] { "ViewModels/SuiteManager.cs" }, files.Where(f => f.Value.Contains("AllUsersUpdate.RunAsync(")).Select(f => f.Key));
        Assert.Equal(new[] { "Pages/UpdatesPage.xaml.cs" }, files.Where(f => f.Value.Contains("UpdateAllUsersAppsAsync()") && !f.Key.StartsWith("ViewModels/")).Select(f => f.Key));
        var suite = files["ViewModels/SuiteManager.cs"];
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(suite, @"UpdateAllUsersAppsAsync\("));   // defined, never called from inside
        Assert.Contains("Click=\"UpdateAllUsers_Click\"", RepoFile("src/Integra/Pages/UpdatesPage.xaml"));
    }

    [Fact]
    public void Running_apps_are_skipped_and_named()
    {
        var suite = RepoFile("src/Integra/ViewModels/SuiteManager.cs");
        Assert.Contains("var skipped = apps.Where(IsRunning).ToList();", suite);
        Assert.Contains("var due = apps.Except(skipped).ToList();", suite);
        Assert.Contains("$\" Skipped {NotificationPlanner.JoinNames(skipped.Select(a => a.Name).ToList())}:", suite);
        var section = suite[suite.IndexOf("// ---------- apps installed for all users", StringComparison.Ordinal)..suite.IndexOf("private static bool CanRestartForUpdate", StringComparison.Ordinal)];
        Assert.DoesNotContain("CloseAsync", section);
        Assert.DoesNotContain("StopAsync", section);
    }

    private static string Here([CallerFilePath] string here = "") => here;
}
