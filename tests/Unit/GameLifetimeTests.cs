using App.Core.Config;
using App.Core.Games;

namespace App.Tests.Unit;

public class GameLifetimeTests
{
    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly GameObservation Nothing = new(false, false, null), Window = new(true, true, null), NoWindow = new(true, false, null);

    private static GameLifetime New(string mode = "auto") =>
        new(new(new Dictionary<string, string> { ["focus.exitDetection"] = mode }), T0);

    private static DateTimeOffset At(double s) => T0.AddSeconds(s);

    [Fact]
    public void Window_makes_it_running_and_absence_ends_it_after_the_grace_period()
    {
        var g = New();
        Assert.Equal(GamePhase.Starting, g.Observe(Nothing, At(0)));
        Assert.Equal(GamePhase.Starting, g.Observe(NoWindow, At(1)));
        Assert.Equal(GamePhase.Running, g.Observe(Window, At(2)));
        Assert.Equal(GamePhase.ExitPending, g.Observe(Nothing, At(10)));
        Assert.Equal(GamePhase.ExitPending, g.Observe(Nothing, At(11.9)));
        Assert.Equal(GamePhase.Exited, g.Observe(Nothing, At(12)));
        Assert.False(g.FailedToStart);
    }

    [Fact]
    public void A_restart_inside_the_grace_period_is_the_same_game()
    {
        var g = New();
        g.Observe(Window, At(1));
        g.Observe(Nothing, At(5));
        Assert.Equal(GamePhase.Running, g.Observe(NoWindow, At(6.5)));
        Assert.Equal(GamePhase.ExitPending, g.Observe(Nothing, At(20)));
        Assert.Equal(GamePhase.ExitPending, g.Observe(Nothing, At(21)));
    }

    [Fact]
    public void Dying_before_any_window_is_a_failed_start()
    {
        var g = New();
        g.Observe(NoWindow, At(1));
        g.Observe(Nothing, At(2));
        g.Observe(Nothing, At(5));
        Assert.True(g.FailedToStart);
    }

    [Fact]
    public void Launch_timeout_can_be_extended()
    {
        var g = New();
        g.Observe(NoWindow, At(46));
        Assert.True(g.TimedOut);
        g.KeepWaiting(At(46));
        g.Observe(NoWindow, At(60));
        Assert.False(g.TimedOut);
        g.Observe(NoWindow, At(92));
        Assert.True(g.TimedOut);
    }

    [Fact]
    public void Stale_steam_value_can_not_hold_the_session_forever()
    {
        var g = New();
        g.Observe(new(true, true, true), At(1));
        Assert.Equal(GamePhase.Running, g.Observe(new(false, false, true), At(5)));
        Assert.Equal(GamePhase.ExitPending, g.Observe(new(false, false, true), At(12)));
        Assert.Equal(GamePhase.Exited, g.Observe(new(false, false, true), At(15)));
    }

    [Theory]
    [InlineData("process", GamePhase.ExitPending)]
    [InlineData("steam", GamePhase.Running)]
    public void Detection_mode_picks_the_signal(string mode, GamePhase expected)
    {
        var g = New(mode);
        g.Observe(new(true, true, true), At(1));
        Assert.Equal(expected, g.Observe(new(false, false, true), At(2)));
    }

    [Fact]
    public void Steam_mode_falls_back_to_processes_without_a_steam_value()
    {
        var g = New("steam");
        Assert.Equal(GamePhase.Running, g.Observe(Window, At(1)));
    }
}
