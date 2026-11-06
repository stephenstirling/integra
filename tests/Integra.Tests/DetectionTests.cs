using Integra.Models;
using Integra.Services;
using Xunit;

namespace Integra.Tests;

public class DetectionTests
{
    private static CatalogEntry Suite(string name = "Capta", DetectRule? detect = null) =>
        new() { Id = name.ToLowerInvariant(), Name = name, Owner = "o", Repo = "r", Detect = detect };

    private static CatalogEntry Third(string name = "ArtCraft") =>
        new() { Id = name.ToLowerInvariant(), Name = name, Owner = "o", Repo = "r", Source = "thirdParty", Detect = new DetectRule { DisplayName = name } };

    private static InstalledProgram Prog(string name, string? publisher = null, string? version = null, string? icon = null, string? dir = null) =>
        new(name, publisher, version, dir, icon);

    [Fact]
    public void Suite_apps_must_come_from_the_suite_publisher()
    {
        var rule = InstalledAppDetector.RuleFor(Suite());
        var other = Prog("Capta", "Someone Else", "1.0.0");
        var mine = Prog("Capta", "Stephen Stirling", "1.2.0");

        Assert.Null(InstalledAppDetector.MatchProgram(rule, new[] { other }));
        Assert.Same(mine, InstalledAppDetector.MatchProgram(rule, new[] { other, mine }));
    }

    [Fact]
    public void Third_party_rule_matches_by_name_alone()
    {
        var rule = InstalledAppDetector.RuleFor(Third());
        var found = InstalledAppDetector.MatchProgram(rule, new[] { Prog("ArtCraft", null, "0.32.0") });

        Assert.NotNull(found);
    }

    [Fact]
    public void A_name_followed_by_a_version_matches_but_a_longer_name_does_not()
    {
        var rule = InstalledAppDetector.RuleFor(Third());

        Assert.NotNull(InstalledAppDetector.MatchProgram(rule, new[] { Prog("ArtCraft 0.32.0") }));
        Assert.Null(InstalledAppDetector.MatchProgram(rule, new[] { Prog("ArtCraft Studio Pro") }));
        Assert.Null(InstalledAppDetector.MatchProgram(rule, new[] { Prog("Not ArtCraft") }));
    }

    [Fact]
    public void The_highest_version_wins_when_several_entries_match()
    {
        var rule = InstalledAppDetector.RuleFor(Third());
        var best = InstalledAppDetector.MatchProgram(rule, new[] { Prog("ArtCraft", null, "0.9.0"), Prog("ArtCraft", null, "0.32.0"), Prog("ArtCraft", null, "0.10.0") });

        Assert.Equal("0.32.0", best!.Version);
    }

    [Theory]
    [InlineData("\"C:\\Apps\\ArtCraft\\artcraft.exe\",0", "C:\\Apps\\ArtCraft\\artcraft.exe")]
    [InlineData("C:\\Apps\\ArtCraft\\artcraft.exe", "C:\\Apps\\ArtCraft\\artcraft.exe")]
    [InlineData("C:\\Apps\\ArtCraft\\unins000.exe", null)]
    [InlineData("C:\\Apps\\x\\icon.ico", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void The_exe_comes_from_the_display_icon(string? icon, string? expected) =>
        Assert.Equal(expected, InstalledAppDetector.ExeFromDisplayIcon(icon));

    [Fact]
    public void A_detected_record_is_in_memory_only_and_keeps_a_readable_version()
    {
        var entry = Third();
        var record = InstalledAppDetector.FromProgram(entry, InstalledAppDetector.RuleFor(entry),
            Prog("ArtCraft", null, "v0.32.0", "C:\\A\\artcraft.exe,0"));

        Assert.True(record.IsDetected);
        Assert.Equal(InstallKind.Installer, record.Kind);
        Assert.Equal("0.32.0", record.Version);
        Assert.Equal("artcraft.exe", record.ExeName);
    }

    [Fact]
    public void An_unreadable_version_is_left_empty()
    {
        var entry = Third();
        var record = InstalledAppDetector.FromProgram(entry, InstalledAppDetector.RuleFor(entry), Prog("ArtCraft", null, "nightly"));

        Assert.Equal("", record.Version);
    }

    [Fact]
    public void The_exe_name_in_the_rule_is_used_when_the_entry_has_no_icon()
    {
        var entry = Suite("Ocula", new DetectRule { ExeName = "Ocula.exe", Publisher = "Stephen Stirling" });
        var rule = InstalledAppDetector.RuleFor(entry);
        var record = InstalledAppDetector.FromProgram(entry, rule, Prog("Ocula", "Stephen Stirling", "1.0.0", dir: "C:\\Ocula"));

        Assert.Equal(Path.Combine("C:\\Ocula", "Ocula.exe"), record.Path);
    }

    [Fact]
    public void Detected_records_are_not_serialised_as_integra_installs()
    {
        var record = new InstallRecord { Id = "x", Origin = InstallRecord.DetectedOrigin };

        Assert.True(record.IsDetected);
        Assert.False(new InstallRecord().IsDetected);
    }
}

public class ExePathTests
{
    [Fact]
    public void FromProgram_FindsExeFromUsualLocations()
    {
        var dir = Path.Combine(Path.GetTempPath(), "integra-exe-" + Guid.NewGuid().ToString("N"));
        var app = Path.Combine(dir, "app-1.2.3");
        Directory.CreateDirectory(app);
        File.WriteAllText(Path.Combine(app, "Thing.exe"), "");
        try
        {
            var rule = new DetectRule { DisplayName = "Thing", ExePaths = new[] { Path.Combine(dir, "app-*", "Thing.exe") } };
            var entry = new CatalogEntry { Id = "thing", Name = "Thing" };
            var record = InstalledAppDetector.FromProgram(entry, rule, new InstalledProgram("Thing", null, "1.2.3", null, null));
            Assert.Equal(Path.Combine(app, "Thing.exe"), record.Path);
        }
        finally { Directory.Delete(dir, true); }
    }
}
