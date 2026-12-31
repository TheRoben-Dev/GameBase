using App.Core.Diagnostics;
using App.Core.Platform;
using App.Core.Safety;
using App.Core.Session;
using App.Platform.Sim;

namespace App.Tests.Simulation;

public class SafetySessionTests
{
    /// <summary>A safety net whose guard can be made to fail, on top of the direct one.</summary>
    private sealed class FlakyNet(SimRig rig) : ISafetyNet
    {
        private readonly DirectSafetyNet _inner = new(rig.Snapshot, rig.Os, NullLog.Instance);
        public bool CanArm = true, Beating = true, CanRearm = true;
        public int Rearms;

        public bool Arm(SessionSnapshot snapshot) => CanArm && _inner.Arm(snapshot);
        public bool Armed => _inner.Armed;
        public bool Heartbeat() => Beating;
        public bool Rearm() { Rearms++; return Beating = CanRearm; }
        public ShellCloseResult CloseShell(string method) => _inner.CloseShell(method);
        public bool RestoreShell() => _inner.RestoreShell();
        public RestoreReport Disarm() => _inner.Disarm();
        public void Dispose() { }
    }

    [Fact]
    public void Enter_saves_the_snapshot_before_closing_the_shell_and_exit_undoes_everything()
    {
        using var rig = new SimRig(enter: false);
        var before = rig.Os.Display.Capture()[0];
        var plan = rig.Os.Power.ActivePlan;
        Assert.False(rig.Snapshot.Exists);
        rig.Engine.Enter();
        rig.Run(100);
        Assert.True(rig.View.Guarded);
        Assert.Equal((true, false), (rig.Snapshot.Exists, rig.World.ShellRunning));
        Assert.Equal(before, rig.Snapshot.Load()!.Displays[0]);

        // What a game or a per-game setting might change during the session.
        rig.Os.Display.Apply(before with { Width = 1280, Height = 720, Hdr = true });
        rig.Os.Power.SetActivePlan(Guid.NewGuid());
        rig.Engine.Exit("test");
        rig.Run(100);
        Assert.Equal((SessionState.Desktop, false, true, true), (rig.View.State, rig.Snapshot.Exists, rig.World.ShellRunning, rig.World.TaskbarVisible));
        Assert.Equal((before, plan), (rig.Os.Display.Capture()[0], rig.Os.Power.ActivePlan));
        Assert.Null(rig.View.LastError);
    }

    [Fact]
    public void Safe_mode_changes_nothing_at_all()
    {
        using var rig = new SimRig(safeMode: true);
        rig.Launch(SimScenarios.Normal, keepExplorer: true);
        rig.Run(10_000);
        Assert.Equal((SessionState.InGame, false, null), (rig.View.State, rig.View.Guarded, rig.View.LastError));
        Assert.Equal((true, true, false), (rig.World.ShellRunning, rig.World.TaskbarVisible, rig.Snapshot.Exists));
        rig.Engine.Exit("test");
        rig.Run(100);
        Assert.Equal(SessionState.Desktop, rig.View.State);
    }

    [Fact]
    public void The_safe_mode_flag_works_like_the_option()
    {
        using var rig = new SimRig(new() { ["session.safeMode"] = "on" });
        Assert.Equal((false, true), (rig.View.Guarded, rig.World.ShellRunning));
    }

    [Fact]
    public void An_elevated_host_leaves_the_shell_alone_and_says_why()
    {
        using var rig = new SimRig(elevated: true);
        Assert.Equal((false, "elevated", true), (rig.View.Guarded, rig.View.LastError, rig.World.ShellRunning));
    }

    [Fact]
    public void Without_a_working_watchdog_nothing_is_changed_but_the_session_works()
    {
        using var rig = new SimRig(safety: r => new FlakyNet(r) { CanArm = false });
        Assert.Equal((SessionState.Home, false, "watchdog-failed"), (rig.View.State, rig.View.Guarded, rig.View.LastError));
        Assert.True(rig.World.ShellRunning);
        rig.Launch(SimScenarios.Normal);
        rig.Run(3000);
        Assert.Equal(SessionState.InGame, rig.View.State);
    }

    [Fact]
    public void Explorer_coming_back_is_closed_again_but_not_forever()
    {
        using var rig = new SimRig();
        for (var i = 0; i < 3; i++)
        {
            rig.World.ShellRunning = true;
            rig.Run(2500);
            Assert.False(rig.World.ShellRunning);
        }
        rig.World.ShellRunning = rig.World.TaskbarVisible = true;
        rig.Run(2500);
        // The limit is reached: Explorer stays, only its taskbar is hidden.
        Assert.Equal((true, false, true), (rig.World.ShellRunning, rig.World.TaskbarVisible, rig.View.Guarded));

        // A new game gets a new allowance.
        rig.Launch(SimScenarios.Normal);
        rig.Run(2500);
        Assert.False(rig.World.ShellRunning);
    }

    [Fact]
    public void A_game_that_needs_explorer_gets_it_with_the_taskbar_hidden()
    {
        using var rig = new SimRig();
        rig.Launch(SimScenarios.Crash, keepExplorer: true);
        rig.Run(5000);
        Assert.Equal((SessionState.InGame, true, false), (rig.View.State, rig.World.ShellRunning, rig.World.TaskbarVisible));
        rig.Run(6000);
        Assert.Equal((SessionState.Home, false), (rig.View.State, rig.World.ShellRunning));
        rig.Engine.Exit("test");
        rig.Run(100);
        Assert.Equal((true, true), (rig.World.ShellRunning, rig.World.TaskbarVisible));
    }

    // A game's own display settings.
    private static readonly DisplayState Usual = new("SIM-1", 1920, 1080, 60, false, Primary: true);

    [Fact]
    public void A_game_that_asks_for_a_display_mode_gets_it_and_the_display_is_put_back_when_it_ends()
    {
        using var rig = new SimRig();
        rig.Launch(SimScenarios.Crash, display: new(2560, 1440, 120, Hdr: true));
        rig.Run(5000);
        Assert.Equal((SessionState.InGame, Usual with { Width = 2560, Height = 1440, RefreshHz = 120, Hdr = true }), (rig.View.State, rig.Screen.DisplayNow));
        rig.Run(6000);
        // The game crashed. Home again, on the display as it was.
        Assert.Equal((SessionState.Home, Usual), (rig.View.State, rig.Screen.DisplayNow));
        Assert.Equal(2, rig.Screen.DisplayChanges.Count);
        Assert.DoesNotContain("display-not-set", rig.History.SelectMany(v => v.Notices));
    }

    [Fact]
    public void Only_the_part_a_game_asks_for_changes()
    {
        using var rig = new SimRig();
        rig.Launch(SimScenarios.Normal, display: new(RefreshHz: 144));
        rig.Run(5000);
        Assert.Equal(Usual with { RefreshHz = 144 }, rig.Screen.DisplayNow);
    }

    [Fact]
    public void A_game_without_a_wish_and_a_wish_for_what_is_set_already_leave_the_display_alone()
    {
        using var rig = new SimRig();
        rig.Launch(SimScenarios.Crash);
        rig.Run(12_000);
        rig.Launch(SimScenarios.Crash, display: new(1920, 1080, 60, Hdr: false));
        rig.Run(12_000);
        Assert.Equal(SessionState.Home, rig.View.State);
        Assert.Empty(rig.Screen.DisplayChanges);
    }

    [Fact]
    public void Leaving_the_session_while_the_game_runs_puts_the_display_back_too()
    {
        using var rig = new SimRig();
        rig.Launch(SimScenarios.Normal, display: new(1280, 720, 120));
        rig.Run(5000);
        Assert.Equal((1280, 720, 120), (rig.Screen.DisplayNow.Width, rig.Screen.DisplayNow.Height, rig.Screen.DisplayNow.RefreshHz));
        rig.Engine.Exit("test");
        rig.Run(100);
        Assert.Equal((SessionState.Desktop, Usual, false), (rig.View.State, rig.Screen.DisplayNow, rig.Snapshot.Exists));
    }

    [Fact]
    public void After_a_host_that_died_mid_game_the_snapshot_puts_the_display_back()
    {
        using var rig = new SimRig();
        rig.Launch(SimScenarios.Normal, display: new(1280, 720, 120));
        rig.Run(5000);
        Assert.NotEqual(Usual, rig.Screen.DisplayNow);
        // Nothing of the engine runs any more. This is what the Watchdog, or the next start, does.
        Assert.True(SystemRestorer.RestoreAndClear(rig.Snapshot, rig.Os.Shell, rig.Os.Display, rig.Os.Power, NullLog.Instance).Complete);
        Assert.Equal(Usual, rig.Screen.DisplayNow);
    }

    [Fact]
    public void Safe_mode_never_touches_the_display()
    {
        using var rig = new SimRig(safeMode: true);
        rig.Launch(SimScenarios.Normal, display: new(1280, 720, 120, Hdr: true));
        rig.Run(5000);
        Assert.Equal((SessionState.InGame, Usual), (rig.View.State, rig.Screen.DisplayNow));
        Assert.Empty(rig.Screen.DisplayChanges);
    }

    [Fact]
    public void A_mode_the_display_does_not_list_is_never_asked_for_and_the_game_starts_anyway()
    {
        using var rig = new SimRig();
        // 3840 x 2160 is listed at 60 only.
        rig.Launch(SimScenarios.Normal, display: new(3840, 2160, 144));
        rig.Run(5000);
        Assert.Equal((SessionState.InGame, Usual), (rig.View.State, rig.Screen.DisplayNow));
        Assert.Empty(rig.Screen.DisplayChanges);
        Assert.Contains("display-not-set", rig.View.Notices);
    }

    [Fact]
    public void A_display_that_refuses_the_change_is_said_and_the_game_starts_anyway()
    {
        using var rig = new SimRig();
        rig.World.DisplayRefuses = true;
        rig.Launch(SimScenarios.Normal, display: new(1280, 720, 120));
        rig.Run(5000);
        Assert.Equal((SessionState.InGame, Usual), (rig.View.State, rig.Screen.DisplayNow));
        Assert.Contains("display-not-set", rig.View.Notices);
    }

    [Fact]
    public void A_display_without_hdr_is_not_asked_for_it()
    {
        using var rig = new SimRig();
        rig.Screen.Apply(Usual with { Hdr = null });
        rig.Screen.DisplayChanges.Clear();
        rig.Launch(SimScenarios.Normal, display: new(Hdr: true));
        rig.Run(5000);
        Assert.Equal(SessionState.InGame, rig.View.State);
        Assert.Empty(rig.Screen.DisplayChanges);
    }

    // Strict mode: the Host lives on a desktop of its own. "The shell runs" then means that the user's own desktop
    // is the one on screen.
    [Fact]
    public void On_a_desktop_of_its_own_the_session_shows_that_desktop_and_leaving_goes_back()
    {
        using var rig = new SimRig(sessionDesktop: true);
        Assert.Equal((SessionState.Home, true, false, true), (rig.View.State, rig.View.Guarded, rig.World.ShellRunning, rig.Snapshot.Exists));
        // There is no shell to bring back for a game here: Explorer was never closed.
        rig.Launch(SimScenarios.Normal, keepExplorer: true);
        rig.Run(10_000);
        Assert.Equal((SessionState.InGame, false), (rig.View.State, rig.World.ShellRunning));
        rig.Engine.Exit("test");
        rig.Run(100);
        Assert.Equal((SessionState.Desktop, true, false, null), (rig.View.State, rig.World.ShellRunning, rig.Snapshot.Exists, rig.View.LastError));
    }

    [Fact]
    public void A_session_desktop_that_windows_will_not_show_ends_the_session_and_says_why()
    {
        using var rig = new SimRig(sessionDesktop: true, shellStays: true);
        Assert.Equal((SessionState.Desktop, "strict-failed", false, true), (rig.View.State, rig.View.LastError, rig.Snapshot.Exists, rig.World.ShellRunning));
        Assert.False(rig.View.Guarded);
    }

    [Fact]
    public void A_screen_that_keeps_leaving_the_session_desktop_ends_the_session()
    {
        using var rig = new SimRig(new() { ["explorer.recloseLimit"] = "2" }, sessionDesktop: true);
        for (var i = 0; i < 2; i++)
        {
            rig.World.ShellRunning = true;
            rig.Run(2_500);
            Assert.Equal((SessionState.Home, false), (rig.View.State, rig.World.ShellRunning));
        }
        rig.World.ShellRunning = true;
        rig.Run(2_500);
        Assert.Equal((SessionState.Desktop, true, false), (rig.View.State, rig.World.ShellRunning, rig.Snapshot.Exists));
    }

    [Fact]
    public void After_the_restore_command_the_session_stops_changing_the_system()
    {
        using var rig = new SimRig();
        // What the standalone restore command does.
        SystemRestorer.RestoreAndClear(rig.Snapshot, rig.Os.Shell, rig.Os.Display, rig.Os.Power, NullLog.Instance);
        rig.Run(10_000);
        Assert.Equal((true, true), (rig.World.ShellRunning, rig.World.TaskbarVisible));
        Assert.Equal((false, "restored-externally"), (rig.View.Guarded, rig.View.LastError));
    }

    [Fact]
    public void A_lost_watchdog_is_replaced()
    {
        FlakyNet? net = null;
        using var rig = new SimRig(safety: r => net = new(r));
        net!.Beating = false;
        rig.Run(2500);
        Assert.Equal((1, true, false), (net.Rearms, rig.View.Guarded, rig.World.ShellRunning));
        Assert.Null(rig.View.LastError);
    }

    [Fact]
    public void If_the_watchdog_can_not_be_replaced_the_desktop_comes_back_and_the_session_goes_on()
    {
        FlakyNet? net = null;
        using var rig = new SimRig(safety: r => net = new(r));
        rig.Launch(SimScenarios.Normal);
        rig.Run(3000);
        net!.Beating = net.CanRearm = false;
        rig.Run(2500);
        Assert.Equal((SessionState.InGame, false, "watchdog-lost"), (rig.View.State, rig.View.Guarded, rig.View.LastError));
        Assert.Equal((true, true, false), (rig.World.ShellRunning, rig.World.TaskbarVisible, rig.Snapshot.Exists));
        rig.Run(10_000);
        Assert.True(rig.World.ShellRunning);
    }

    [Fact]
    public void Stopping_the_host_restores_without_the_session_thread()
    {
        using var rig = new SimRig();
        rig.Launch(SimScenarios.Normal);
        rig.Run(3000);
        rig.Engine.Shutdown("host-stopping");
        Assert.Equal((SessionState.Desktop, true, false), (rig.View.State, rig.World.ShellRunning, rig.Snapshot.Exists));
    }

    [Fact]
    public void A_failing_driver_does_not_stop_the_session_thread()
    {
        var failing = false;
        using var rig = new SimRig(safety: r => new ThrowingNet(new DirectSafetyNet(r.Snapshot, r.Os, NullLog.Instance), () => failing));
        failing = true;
        rig.Run(5000);
        rig.Launch(SimScenarios.Normal);
        rig.Run(3000);
        Assert.Equal(SessionState.InGame, rig.View.State);
        rig.Engine.Exit("test");
        rig.Run(100);
        // Even the restore path failed, and the shell still came back.
        Assert.Equal((SessionState.Desktop, true), (rig.View.State, rig.World.ShellRunning));
    }

    private sealed class ThrowingNet(ISafetyNet inner, Func<bool> failing) : ISafetyNet
    {
        private T Do<T>(Func<T> call) => failing() ? throw new InvalidOperationException("driver") : call();
        public bool Arm(SessionSnapshot snapshot) => inner.Arm(snapshot);
        public bool Armed => Do(() => inner.Armed);
        public bool Heartbeat() => Do(inner.Heartbeat);
        public bool Rearm() => Do(inner.Rearm);
        public ShellCloseResult CloseShell(string method) => Do(() => inner.CloseShell(method));
        public bool RestoreShell() => Do(inner.RestoreShell);
        public RestoreReport Disarm() => Do(inner.Disarm);
        public void Dispose() { }
    }
}

public class SelfTestTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Self_test_passes_on_the_simulator_and_leaves_nothing_behind(bool withExplorer)
    {
        var home = Directory.CreateTempSubdirectory("gm-selftest-").FullName;
        try
        {
            var world = new SimWorld(TimeProvider.System);
            var os = SimPlatform.Create(world);
            var results = new SelfTest(os, new(home), store => new DirectSafetyNet(store, os, NullLog.Instance), withExplorer).Run();
            Assert.DoesNotContain(results, r => r.Status == CheckStatus.Fail);
            Assert.Equal(withExplorer ? CheckStatus.Pass : CheckStatus.Skipped, results.Single(r => r.Name.StartsWith("Explorer closes")).Status);
            Assert.True(world.ShellRunning);
            Assert.Empty(Directory.GetFiles(home));
        }
        finally { Directory.Delete(home, recursive: true); }
    }

    [Fact]
    public void A_missing_watchdog_fails_its_check_and_skips_the_explorer_test()
    {
        var home = Directory.CreateTempSubdirectory("gm-selftest-").FullName;
        try
        {
            var world = new SimWorld(TimeProvider.System);
            var os = SimPlatform.Create(world);
            var results = new SelfTest(os, new(home),
                store => new WatchdogSafetyNet(store, () => throw new FileNotFoundException(), os, NullLog.Instance), withExplorer: true).Run();
            Assert.Equal(CheckStatus.Fail, results.Single(r => r.Name.StartsWith("Watchdog")).Status);
            Assert.Equal(CheckStatus.Skipped, results.Single(r => r.Name.StartsWith("Explorer closes")).Status);
            Assert.True(world.ShellRunning);
            Assert.Empty(Directory.GetFiles(home));
        }
        finally { Directory.Delete(home, recursive: true); }
    }
}
