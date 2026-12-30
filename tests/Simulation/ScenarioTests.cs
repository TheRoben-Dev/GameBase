using App.Core.Focus;
using App.Core.Games;
using App.Core.Session;
using App.Platform.Sim;

namespace App.Tests.Simulation;

public class ScenarioTests
{
    private const string Game = "5000";

    [Fact]
    public void Normal_launch_reaches_the_game_and_returns_to_the_ui()
    {
        using var rig = new SimRig();
        Assert.False(rig.World.ShellRunning);
        rig.Launch(SimScenarios.Normal);
        Assert.Equal(SessionState.Launching, rig.View.State);
        rig.Run(1000);
        Assert.Equal((SessionState.Launching, "ui"), (rig.View.State, rig.FrontProcess));
        rig.Run(2000);
        Assert.Equal((SessionState.InGame, Game), (rig.View.State, rig.FrontProcess));

        rig.Engine.CloseGame(force: false);
        rig.Run(1000);
        Assert.Equal("ui", rig.FrontProcess);
        rig.Run(2500);
        Assert.Equal(SessionState.Home, rig.View.State);
        Assert.Equal(0, rig.WorstStolenMs);
    }

    [Fact]
    public void Slow_launch_offers_choices_and_keep_waiting_works()
    {
        using var rig = new SimRig();
        rig.Launch(SimScenarios.Slow);
        rig.Run(44_000);
        Assert.False(rig.View.LaunchTimedOut);
        rig.Run(2000);
        Assert.True(rig.View.LaunchTimedOut);
        rig.Engine.Choose(LaunchChoice.KeepWaiting);
        rig.Run(1000);
        Assert.False(rig.View.LaunchTimedOut);
        rig.Run(20_000);
        Assert.Equal(SessionState.InGame, rig.View.State);
    }

    [Fact]
    public void Slow_launch_can_be_cancelled()
    {
        using var rig = new SimRig();
        rig.Launch(SimScenarios.Slow);
        rig.Run(46_000);
        rig.Engine.Choose(LaunchChoice.Cancel);
        rig.Run(1000);
        Assert.Equal((SessionState.Home, "ui"), (rig.View.State, rig.FrontProcess));
        Assert.DoesNotContain(rig.World.Processes, p => p.Name == Game);
    }

    [Fact]
    public void Handoff_follows_the_real_game()
    {
        using var rig = new SimRig();
        rig.Launch(SimScenarios.Handoff);
        rig.Run(6000);
        Assert.Equal((SessionState.InGame, Game), (rig.View.State, rig.FrontProcess));
        Assert.DoesNotContain(rig.World.Processes, p => p.Name == "publisherlauncher");
        rig.Run(60_000);
        Assert.Equal(SessionState.InGame, rig.View.State);
    }

    [Fact]
    public void Restart_does_not_leave_the_game()
    {
        using var rig = new SimRig();
        rig.Launch(SimScenarios.Restart);
        rig.Run(10_000);
        Assert.Equal((SessionState.InGame, Game), (rig.View.State, rig.FrontProcess));
        Assert.Contains(rig.History, v => v.Phase == GamePhase.ExitPending);
        Assert.Equal(SessionState.InGame, rig.History.SkipWhile(v => v.State != SessionState.InGame).Select(v => v.State).Distinct().Single());
    }

    [Fact]
    public void Focus_steals_are_corrected_and_a_fight_is_given_up()
    {
        using var rig = new SimRig();
        rig.Launch(SimScenarios.FocusSteal);
        rig.Run(7000);
        Assert.Equal((SessionState.InGame, Game), (rig.View.State, rig.FrontProcess));
        Assert.Empty(rig.View.Attention);
        rig.Run(3000);
        Assert.Equal(Game, rig.FrontProcess);
        Assert.Equal("unknown", Assert.Single(rig.View.Attention).Reason);
        Assert.Equal(0, rig.WorstStolenMs);

        rig.Run(5000);
        var fight = Assert.Single(rig.View.Attention, a => a.Process == "pushyupdater");
        Assert.Equal("focus-fight", fight.Reason);
        Assert.Equal(4, rig.Engine.Timeline.Records.Count(r => r.Window.ProcessName == "pushyupdater" && r.Action == FocusAction.Correct));
    }

    [Fact]
    public void Attention_items_can_be_shown()
    {
        using var rig = new SimRig();
        rig.Launch(SimScenarios.FocusSteal);
        rig.Run(9000);
        rig.Engine.ResolveAttention(rig.View.Attention.Single().Id, show: true);
        rig.Run(1000);
        Assert.Equal("mysterytool", rig.FrontProcess);
        Assert.Empty(rig.View.Attention);
    }

    [Fact]
    public void Required_dialog_stays_in_front_until_answered()
    {
        using var rig = new SimRig();
        rig.Launch(SimScenarios.RequiredDialog);
        rig.Run(3000);
        Assert.Equal("steam", rig.FrontProcess);
        Assert.Equal("required", Assert.Single(rig.View.Attention).Reason);
        rig.Run(6000);
        Assert.Equal((SessionState.InGame, Game), (rig.View.State, rig.FrontProcess));
        Assert.Empty(rig.View.Attention);
    }

    [Fact]
    public void Crash_returns_to_the_ui_at_once()
    {
        using var rig = new SimRig();
        rig.Launch(SimScenarios.Crash);
        rig.Run(6500);
        Assert.Equal("ui", rig.FrontProcess);
        rig.Run(2500);
        Assert.Equal(SessionState.Home, rig.View.State);
        Assert.Equal(0, rig.WorstStolenMs);
    }

    [Fact]
    public void Network_loss_does_not_disturb_the_game()
    {
        using var rig = new SimRig();
        rig.Launch(SimScenarios.NetworkLoss);
        rig.Run(6000);
        Assert.Equal((SessionState.InGame, false), (rig.View.State, rig.View.Online));
        rig.Run(8000);
        Assert.Equal((SessionState.InGame, true), (rig.View.State, rig.View.Online));
    }

    [Fact]
    public void Opening_the_ui_over_a_game_and_going_back()
    {
        using var rig = new SimRig();
        rig.Launch(SimScenarios.Normal);
        rig.Run(3000);
        rig.Engine.OpenUi();
        rig.Run(2000);
        Assert.Equal((SessionState.Overlay, "ui"), (rig.View.State, rig.FrontProcess));
        rig.Engine.ReturnToGame();
        rig.Run(100);
        Assert.Equal((SessionState.InGame, Game), (rig.View.State, rig.FrontProcess));
    }

    [Fact]
    public void A_store_that_throws_brings_the_user_home()
    {
        using var rig = new SimRig();
        rig.Engine.StartGame(SimStore.Library[0], _ => throw new InvalidOperationException("boom"));
        for (var i = 0; i < 200 && rig.View.LastError is null; i++) { rig.Run(200); Thread.Sleep(5); }
        Assert.Equal((SessionState.Home, "launch-failed"), (rig.View.State, rig.View.LastError));
    }

    [Theory]
    [MemberData(nameof(Scenarios))]
    public void Exit_restores_the_shell_at_any_moment(string scenario)
    {
        for (var at = 0; at <= 14_000; at += 700)
        {
            using var rig = new SimRig();
            rig.Launch(scenario);
            rig.Run(at);
            rig.Engine.Exit("test");
            rig.Run(100);
            Assert.True(rig.World.ShellRunning);
            Assert.Equal(SessionState.Desktop, rig.View.State);
        }
    }

    public static TheoryData<string> Scenarios => [.. SimScenarios.All];

    [Fact]
    public void Library_is_large_and_unique()
    {
        Assert.True(SimStore.Library.Count >= 200);
        Assert.Equal(SimStore.Library.Count, SimStore.Library.Select(g => g.Title).Distinct().Count());
    }
}
