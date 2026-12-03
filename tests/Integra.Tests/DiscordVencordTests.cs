using Integra.Models;
using Integra.Services;
using Xunit;

namespace Integra.Tests;

public class DiscordVencordTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "integra-discord-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    private static List<CatalogEntry> Catalog()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Integra", "Assets", "catalog.json");
        return System.Text.Json.JsonSerializer.Deserialize<List<CatalogEntry>>(File.ReadAllText(path),
            new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
    }

    private string AppFolder(string version, bool patched)
    {
        var resources = Path.Combine(_root, "Discord", "app-" + version, "resources");
        Directory.CreateDirectory(resources);
        File.WriteAllText(Path.Combine(resources, "app.asar"), "");
        if (patched) File.WriteAllText(Path.Combine(resources, "_app.asar"), "");
        return resources;
    }

    private bool? Applied() => PathGlob.ExistsInNewest(Path.Combine(_root, "Discord", "app-*"), Path.Combine("resources", "_app.asar"));

    [Theory]
    [InlineData("app-1.0.9999", "app-1.0.10000")]
    [InlineData("app-1.0.9", "app-1.0.10")]
    [InlineData("App-1.0.1", "app-1.0.2")]
    public void Versioned_folders_order_by_their_numbers(string older, string newer)
    {
        Assert.True(VersionedNameComparer.Instance.Compare(older, newer) < 0);
        Assert.True(VersionedNameComparer.Instance.Compare(newer, older) > 0);
    }

    [Fact]
    public void Vencord_counts_as_applied_when_the_newest_discord_is_patched()
    {
        AppFolder("1.0.9200", patched: false);
        AppFolder("1.0.9201", patched: true);

        Assert.True(Applied());
    }

    [Fact]
    public void A_discord_update_without_the_patch_needs_repair_even_though_the_old_folder_still_has_it()
    {
        AppFolder("1.0.9999", patched: true);
        AppFolder("1.0.10000", patched: false);

        Assert.False(Applied());
    }

    [Fact]
    public void A_folder_without_resources_is_not_the_running_discord()
    {
        AppFolder("1.0.9200", patched: true);
        Directory.CreateDirectory(Path.Combine(_root, "Discord", "app-1.0.9201")); // half-downloaded update

        Assert.True(Applied());
    }

    [Fact]
    public void No_discord_means_integra_cannot_tell()
    {
        Assert.Null(Applied());
    }

    [Fact]
    public void Find_file_picks_the_newest_numbered_folder()
    {
        AppFolder("1.0.9999", patched: false);
        AppFolder("1.0.10000", patched: false);
        foreach (var v in new[] { "1.0.9999", "1.0.10000" })
            File.WriteAllText(Path.Combine(_root, "Discord", "app-" + v, "Discord.exe"), "");

        Assert.Equal(Path.Combine(_root, "Discord", "app-1.0.10000", "Discord.exe"),
            PathGlob.FindFile(Path.Combine(_root, "Discord", "app-*", "Discord.exe")));
    }

    [Fact]
    public void The_catalog_checks_vencord_in_discords_newest_folder_and_opens_discord_through_its_updater()
    {
        var catalog = Catalog();
        var vencord = catalog.Single(e => e.Id == "vencord").Tool!;
        var discord = catalog.Single(e => e.Id == "discord");

        Assert.Equal(@"%LOCALAPPDATA%\Discord\app-*", vencord.AppliedIn);
        Assert.Equal(@"resources\_app.asar", vencord.AppliedFile);
        Assert.Equal(@"%LOCALAPPDATA%\Discord\Update.exe", discord.LaunchPath);
        Assert.Equal("--processStart Discord.exe", discord.LaunchArgs);
        Assert.True(discord.SelfUpdates);
    }

    [Fact]
    public void A_self_updated_app_takes_the_version_windows_now_lists()
    {
        var own = new InstallRecord { Id = "discord", Kind = InstallKind.Installer, Version = "1.0.9200", Path = null };
        var seen = new InstallRecord { Id = "discord", Kind = InstallKind.Installer, Version = "1.0.9201" };

        Assert.True(RecordRefresh.Apply(own, seen, selfUpdates: true));
        Assert.Equal("1.0.9201", own.Version);
    }

    [Fact]
    public void A_self_updated_app_follows_its_program_file_to_the_new_folder()
    {
        var oldExe = Path.Combine(AppFolder("1.0.9200", false), "..", "Discord.exe");
        var newExe = Path.Combine(AppFolder("1.0.9201", false), "..", "Discord.exe");
        File.WriteAllText(oldExe, "");
        File.WriteAllText(newExe, "");
        var own = new InstallRecord { Kind = InstallKind.Installer, Version = "1.0.9201", Path = oldExe, ExeName = "Discord.exe" };
        var seen = new InstallRecord { Kind = InstallKind.Installer, Version = "1.0.9201", Path = newExe, ExeName = "Discord.exe" };

        Assert.True(RecordRefresh.Apply(own, seen, selfUpdates: true));
        Assert.Equal(newExe, own.Path);
    }

    [Fact]
    public void An_app_integra_updates_keeps_its_program_file_while_it_exists()
    {
        var exe = Path.Combine(_root, "Vlc.exe");
        var other = Path.Combine(_root, "Other.exe");
        Directory.CreateDirectory(_root);
        File.WriteAllText(exe, "");
        File.WriteAllText(other, "");
        var own = new InstallRecord { Kind = InstallKind.Installer, Version = "3.0.21", Path = exe };
        var seen = new InstallRecord { Kind = InstallKind.Installer, Version = "3.0.21", Path = other };

        Assert.False(RecordRefresh.Apply(own, seen, selfUpdates: false));
        Assert.Equal(exe, own.Path);
    }

    [Fact]
    public void A_version_windows_cannot_read_is_ignored()
    {
        var own = new InstallRecord { Kind = InstallKind.Installer, Version = "2.10.91.91" };
        var seen = new InstallRecord { Kind = InstallKind.Installer, Version = "" };

        Assert.False(RecordRefresh.Apply(own, seen, selfUpdates: true));
        Assert.Equal("2.10.91.91", own.Version);
    }
}
