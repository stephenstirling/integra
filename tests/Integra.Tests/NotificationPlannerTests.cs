using Integra.Services;
using Xunit;
using static Integra.Services.NotificationPlanner;

namespace Integra.Tests;

public class NotificationPlannerTests
{
    private static readonly PendingUpdate Porta = new("porta", "Porta", "0.3.1");
    private static readonly PendingUpdate Vlc = new("vlc", "VLC media player", "3.0.22");
    private static readonly PendingRepair Vencord = new("vencord", "Vencord", "Discord");

    [Fact]
    public void One_new_update_is_named_with_an_update_button()
    {
        var (show, remember) = Plan(new[] { Porta }, Array.Empty<PendingRepair>(), Array.Empty<string>());

        var n = Assert.Single(show);
        Assert.Equal("Porta 0.3.1 is available", n.Title);
        Assert.Equal("update", n.Action);
        Assert.Equal("porta", n.AppId);
        Assert.Contains("update:porta:0.3.1", remember);
    }

    [Fact]
    public void Several_new_updates_become_one_notification()
    {
        var (show, _) = Plan(new[] { Porta, Vlc }, Array.Empty<PendingRepair>(), Array.Empty<string>());

        var n = Assert.Single(show);
        Assert.Equal("2 updates available", n.Title);
        Assert.Equal("Porta and VLC media player", n.Body);
        Assert.Equal("updateall", n.Action);
    }

    [Fact]
    public void An_update_already_notified_is_not_said_again()
    {
        var (_, remember) = Plan(new[] { Porta }, Array.Empty<PendingRepair>(), Array.Empty<string>());
        var (show, _) = Plan(new[] { Porta }, Array.Empty<PendingRepair>(), remember);

        Assert.Empty(show);
    }

    [Fact]
    public void A_newer_version_of_the_same_app_is_said()
    {
        var (_, remember) = Plan(new[] { Porta }, Array.Empty<PendingRepair>(), Array.Empty<string>());
        var (show, _) = Plan(new[] { Porta with { Version = "0.3.2" } }, Array.Empty<PendingRepair>(), remember);

        Assert.Equal("Porta 0.3.2 is available", Assert.Single(show).Title);
    }

    [Fact]
    public void A_failed_check_does_not_make_integra_repeat_an_update_later()
    {
        var (_, first) = Plan(new[] { Porta }, Array.Empty<PendingRepair>(), Array.Empty<string>());
        var (_, offline) = Plan(Array.Empty<PendingUpdate>(), Array.Empty<PendingRepair>(), first);
        var (show, _) = Plan(new[] { Porta }, Array.Empty<PendingRepair>(), offline);

        Assert.Empty(show);
    }

    [Fact]
    public void A_repair_is_said_once_while_it_lasts_and_again_when_it_happens_again()
    {
        var (show1, r1) = Plan(Array.Empty<PendingUpdate>(), new[] { Vencord }, Array.Empty<string>());
        var (show2, r2) = Plan(Array.Empty<PendingUpdate>(), new[] { Vencord }, r1);
        var (_, repaired) = Plan(Array.Empty<PendingUpdate>(), Array.Empty<PendingRepair>(), r2);
        var (show3, _) = Plan(Array.Empty<PendingUpdate>(), new[] { Vencord }, repaired);

        Assert.Equal("Vencord needs repair", Assert.Single(show1).Title);
        Assert.Equal("repair", show1[0].Action);
        Assert.Empty(show2);
        Assert.Single(show3);
    }

    [Fact]
    public void Remembered_updates_are_capped()
    {
        var old = Enumerable.Range(0, MaxRememberedUpdates + 50).Select(i => $"update:app{i}:1.0").ToList();

        var (_, remember) = Plan(new[] { Porta }, Array.Empty<PendingRepair>(), old);

        Assert.Equal(MaxRememberedUpdates, remember.Count);
        Assert.Contains("update:porta:0.3.1", remember);
        Assert.Contains(old[^1], remember);
    }

    [Fact]
    public void Automatic_updates_that_all_worked_are_listed()
    {
        var n = AfterAutomaticUpdates(new[] { ("Porta", "0.3.1"), ("Capta", "1.2.0") }, Array.Empty<(string, string)>());

        Assert.Equal("Updated 2 apps", n!.Title);
        Assert.Equal("Porta 0.3.1 and Capta 1.2.0", n.Body);
    }

    [Fact]
    public void A_single_failure_gives_its_reason()
    {
        var n = AfterAutomaticUpdates(Array.Empty<(string, string)>(), new[] { ("VLC media player", "The setup was busy.") });

        Assert.Equal("Couldn't update VLC media player", n!.Title);
        Assert.Equal("The setup was busy.", n.Body);
        Assert.Equal("open", n.Action);
    }

    [Fact]
    public void Mixed_results_say_both()
    {
        var n = AfterAutomaticUpdates(new[] { ("Porta", "0.3.1") }, new[] { ("VLC media player", "x"), ("Capta", "y") });

        Assert.Equal("2 updates didn't finish", n!.Title);
        Assert.Equal("Updated Porta 0.3.1. Didn't finish: VLC media player and Capta.", n.Body);
    }

    [Fact]
    public void Nothing_ran_means_no_notification()
    {
        Assert.Null(AfterAutomaticUpdates(Array.Empty<(string, string)>(), Array.Empty<(string, string)>()));
    }

    [Theory]
    [InlineData(new string[0], "")]
    [InlineData(new[] { "A" }, "A")]
    [InlineData(new[] { "A", "B" }, "A and B")]
    [InlineData(new[] { "A", "B", "C" }, "A, B and C")]
    public void Names_join_in_plain_english(string[] names, string expected)
    {
        Assert.Equal(expected, JoinNames(names));
    }
}
