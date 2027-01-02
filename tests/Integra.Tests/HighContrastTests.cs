using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;
using Xunit.Abstractions;

namespace Integra.Tests;

/// <summary>Changes the colors of the whole PC, so it runs only on a GitHub build machine (build.yml).</summary>
public sealed class BuildMachineFactAttribute : FactAttribute
{
    public BuildMachineFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("INTEGRA_CONTRAST") != "1" || Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true")
            Skip = "Turns on high contrast for the whole PC; runs on GitHub's build machine only.";
    }
}

/// <summary>Everything can be read in Windows' four contrast themes: Aquatic, Desert, Dusk and Night sky.</summary>
public class HighContrastTests(ITestOutputHelper output)
{
    private static readonly string[] Themes = ["Aquatic", "Desert", "Dusk", "NightSky"];
    private static string Repo([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    /// <summary>Starts the built Integra.exe with tests/Integra.Contrast inside it, which turns on each theme and measures every text on every page.</summary>
    [BuildMachineFact]
    public void Every_text_reaches_4_5_to_1_in_all_four_contrast_themes()
    {
        var app = Path.Combine(Repo(), "src", "Integra", "bin", "x64", "Release", "net10.0-windows10.0.19041.0", "win-x64", "Integra.exe");
        var hook = Path.Combine(Repo(), "tests", "Integra.Contrast", "bin", "x64", "Release", "net10.0-windows10.0.19041.0", "Integra.Contrast.dll");
        var results = Environment.GetEnvironmentVariable("INTEGRA_CONTRAST_OUT") ?? Directory.CreateTempSubdirectory("integra-contrast-").FullName;
        Directory.CreateDirectory(results);
        Assert.True(File.Exists(app) && File.Exists(hook), "Build Integra and tests/Integra.Contrast first.");

        var start = new ProcessStartInfo(app) { UseShellExecute = false, Environment = { ["DOTNET_STARTUP_HOOKS"] = hook, ["INTEGRA_CONTRAST_OUT"] = results } };
        foreach (var proxy in new[] { "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY" }) start.Environment[proxy] = "http://127.0.0.1:9"; // nothing is downloaded
        using (var run = Process.Start(start)!)
            if (!run.WaitForExit(240_000)) { run.Kill(); Assert.Fail("It didn't finish."); }

        var log = File.ReadAllLines(Path.Combine(results, "log.txt"));
        foreach (var line in log) output.WriteLine(line);
        Assert.Contains("done", log);
        Assert.Empty(log.Where(l => l.StartsWith("BAD ") || l.StartsWith("FAIL ")));
        foreach (var theme in Themes)
        {
            Assert.Contains(log, l => l.StartsWith($"theme {theme}: on=True"));
            var pages = log.Select(l => Regex.Match(l, $@"^{theme}\S*: (\d+) texts")).Where(m => m.Success).ToList();
            Assert.True(pages.Count >= 20, $"{theme}: only {pages.Count} pictures");
            Assert.All(pages, m => Assert.True(int.Parse(m.Groups[1].Value) >= 20, m.Value));
        }
    }

    /// <summary>Runs everywhere: a fixed text color inside a row would stay behind when high contrast fills the row.</summary>
    [Fact]
    public void Text_in_a_row_has_no_color_of_its_own_in_high_contrast()
    {
        var page = File.ReadAllText(Path.Combine(Repo(), "src", "Integra", "Pages", "AppsPage.xaml"));
        var row = Regex.Match(page, "x:Key=\"AppRowTemplate\".*?</DataTemplate>", RegexOptions.Singleline).Value;
        Assert.Contains("IntegraRowText", row);
        Assert.DoesNotContain("Foreground=", row);
        var app = File.ReadAllText(Path.Combine(Repo(), "src", "Integra", "App.xaml"));
        var contrast = Regex.Match(app, "x:Key=\"HighContrast\">.*?</ResourceDictionary>", RegexOptions.Singleline).Value;
        Assert.Contains("<Style x:Key=\"IntegraRowText\" TargetType=\"TextBlock\" />", contrast);
        Assert.DoesNotMatch("Color=\"#", contrast);
    }
}
