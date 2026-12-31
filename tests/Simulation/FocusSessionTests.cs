using App.Core.Focus;
using App.Core.Input;
using App.Core.Session;
using App.Core.Stores;
using App.Platform.Sim;

namespace App.Tests.Simulation;

public class FocusSessionTests
{
    private const string Game = "5000";

    private static SimRig InGame(Dictionary<string, string>? flags = null)
    {
        var rig = new SimRig(flags);
        rig.Launch(SimScenarios.Normal);
        rig.Run(3000);
        Assert.Equal((SessionState.InGame, Game), (rig.View.State, rig.FrontProcess));
        return rig;
    }

    [Fact]
    public void The_menu_signal_opens_the_ui_over_the_game_and_closes_it_again()
    {
        using var rig = InGame();
        var signals = new List<InputSignal>();
        rig.Engine.Signal += signals.Add;
        rig.World.Signal(InputSignal.Menu);
        rig.Run(100);
        Assert.Equal((SessionState.Overlay, "ui"), (rig.View.State, rig.FrontProcess));
        rig.World.Signal(InputSignal.Menu);
        rig.Run(100);
        Assert.Equal((SessionState.InGame, Game), (rig.View.State, rig.FrontProcess));
        Assert.Equal([InputSignal.Menu, InputSignal.Menu], signals);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1000)]
    [InlineData(3000)]
    public void The_exit_signal_returns_to_the_desktop_from_anywhere(int afterMs)
    {
        using var rig = new SimRig();
        rig.Launch(SimScenarios.Normal);
        rig.Run(afterMs);
        rig.World.Signal(InputSignal.Exit);
        rig.Run(100);
        Assert.Equal((SessionState.Desktop, true, false), (rig.View.State, rig.World.ShellRunning, rig.Snapshot.Exists));
        Assert.Null(rig.World.InputGuard);
    }

    [Fact]
    public void A_controller_the_ui_reports_opens_the_menu_and_leaves_like_any_other()
    {
        using var rig = new SimRig();
        rig.Launch(SimScenarios.Normal);
        rig.Run(3000);
        var combo = new PadState(PadButtons.Back | PadButtons.Start, 0, 0, 0, 0);
        // The UI repeats what is held every tenth of a second.
        void Hold(int ms) { for (var t = 0; t < ms; t += 100) { rig.World.ReportPad(combo); rig.Run(100); } }
        Hold(500);
        Assert.Equal(SessionState.InGame, rig.View.State);
        Hold(300);
        Assert.Equal(SessionState.Overlay, rig.View.State);
        // Let go and hold again, this time for the three seconds that mean leaving.
        rig.World.ReportPad(default);
        rig.Run(200);
        Hold(2800);
        Assert.NotEqual(SessionState.Desktop, rig.View.State);
        Hold(400);
        Assert.Equal((SessionState.Desktop, true), (rig.View.State, rig.World.ShellRunning));
        // Outside a session a report is taken and does nothing.
        rig.World.ReportPad(combo);
        rig.Run(100);
        Assert.Equal(SessionState.Desktop, rig.View.State);
    }

    [Fact]
    public void Signals_outside_a_session_do_nothing()
    {
        using var rig = new SimRig(enter: false);
        rig.World.Signal(InputSignal.Exit);
        rig.Run(100);
        Assert.Equal(SessionState.Desktop, rig.View.State);
    }

    [Fact]
    public void System_keys_are_blocked_in_a_session_but_not_in_safe_mode_or_when_switched_off()
    {
        using (var rig = new SimRig()) Assert.True(rig.World.InputGuard!.BlockSystemKeys);
        using (var rig = new SimRig(safeMode: true)) Assert.False(rig.World.InputGuard!.BlockSystemKeys);
        using (var rig = new SimRig(new() { ["input.blockKeys"] = "off" }))
        {
            Assert.False(rig.World.InputGuard!.BlockSystemKeys);
            // The exit signals stay, whatever else is switched off.
            Assert.NotNull(rig.World.InputGuard.ExitShortcut);
        }
    }

    [Fact]
    public void Unreadable_input_settings_fall_back_to_the_defaults()
    {
        using var rig = new SimRig(new() { ["input.combo"] = "guide", ["input.exitShortcut"] = "backspace" });
        Assert.Equal(PadButtons.Back | PadButtons.Start, rig.World.InputGuard!.Combo);
        Assert.Equal(Shortcut.Parse("ctrl+alt+backspace"), rig.World.InputGuard.ExitShortcut);
    }

    [Fact]
    public void A_game_from_another_launcher_is_adopted_instead_of_pushed_behind()
    {
        using var rig = new SimRig();
        rig.Launch(SimScenarios.Detached);
        rig.Run(4000);
        Assert.Equal((SessionState.InGame, "othergame"), (rig.View.State, rig.FrontProcess));
        Assert.Empty(rig.View.Attention);
        Assert.Contains(rig.Engine.Timeline.Records, r => r.Rule == "adopted-fullscreen" && r.Action == FocusAction.Allow);
        rig.Run(9000);
        Assert.Equal((SessionState.Home, "ui"), (rig.View.State, rig.FrontProcess));
    }

    [Fact]
    public void Without_adoption_the_same_game_is_an_unknown_window()
    {
        using var rig = new SimRig(new() { ["focus.adoptFullscreen"] = "off" });
        rig.Launch(SimScenarios.Detached);
        rig.Run(4000);
        Assert.Equal((SessionState.Launching, "ui"), (rig.View.State, rig.FrontProcess));
        Assert.Equal("unknown", Assert.Single(rig.View.Attention).Reason);
    }

    [Fact]
    public void A_program_from_before_the_launch_and_a_small_window_are_never_adopted()
    {
        using var rig = new SimRig();
        var old = rig.World.StartProcess("oldapp", @"C:\Apps\oldapp.exe");
        rig.Run(1000);
        rig.Launch(SimScenarios.Slow);
        rig.Run(500);
        rig.World.OpenWindow(old.Pid, "Old app, fullscreen");
        rig.Run(300);
        var fresh = rig.World.StartProcess("newapp", @"C:\Apps\newapp.exe");
        rig.World.OpenWindow(fresh.Pid, "New app, small", width: 640, height: 480);
        rig.Run(300);
        Assert.Equal((SessionState.Launching, "ui", 2), (rig.View.State, rig.FrontProcess, rig.View.Attention.Count));
    }

    [Fact]
    public void A_missed_event_is_caught_by_the_next_check()
    {
        using var rig = InGame();
        var thief = rig.World.StartProcess("silentthief", @"C:\Apps\silentthief.exe");
        rig.World.MuteEvents = true;
        rig.World.OpenWindow(thief.Pid, "No event for this one", width: 500, height: 300);
        rig.World.MuteEvents = false;
        Assert.Equal("silentthief", rig.FrontProcess);
        rig.Run(600);
        Assert.Equal(Game, rig.FrontProcess);
        Assert.Contains(rig.View.Attention, a => a.Process == "silentthief");
    }

    [Fact]
    public void With_the_check_switched_off_only_events_count()
    {
        using var rig = InGame(new() { ["focus.pollMs"] = "0" });
        var thief = rig.World.StartProcess("silentthief", @"C:\Apps\silentthief.exe");
        rig.World.MuteEvents = true;
        rig.World.OpenWindow(thief.Pid, "No event for this one", width: 500, height: 300);
        rig.World.MuteEvents = false;
        rig.Run(3000);
        Assert.Equal("silentthief", rig.FrontProcess);
    }

    [Fact]
    public void The_ui_sits_directly_behind_the_game()
    {
        using var rig = new SimRig();
        var other = rig.World.StartProcess("discord", @"C:\Apps\discord.exe");
        rig.Launch(SimScenarios.Normal);
        rig.Run(1000);
        // Open, pushed behind as noise, and now somewhere in the stack.
        rig.World.OpenWindow(other.Pid, "Discord", width: 800, height: 600);
        rig.Run(2000);
        var order = rig.World.Windows.Select(w => rig.World.Processes.First(p => p.Pid == w.Pid).Name).ToList();
        Assert.Equal([Game, "ui", "discord"], order);

        // So when the game's window goes away, Windows itself lands on the UI.
        rig.World.CloseWindow(rig.World.Foreground);
        Assert.Equal("ui", rig.FrontProcess);
    }

    [Fact]
    public void A_game_that_keeps_handing_focus_to_the_ui_ends_in_the_quick_menu()
    {
        using var rig = InGame();
        for (var i = 0; i < 4; i++)
        {
            rig.World.Activate(rig.Ui);
            rig.Run(100);
            Assert.Equal((SessionState.InGame, Game), (rig.View.State, rig.FrontProcess));
        }
        rig.World.Activate(rig.Ui);
        rig.Run(100);
        Assert.Equal((SessionState.Overlay, "ui"), (rig.View.State, rig.FrontProcess));
        rig.Engine.ReturnToGame();
        rig.Run(100);
        Assert.Equal((SessionState.InGame, Game), (rig.View.State, rig.FrontProcess));
    }

    [Fact]
    public void A_game_window_that_comes_back_without_focus_gets_it()
    {
        using var rig = InGame();
        var pid = rig.World.Windows.First(w => w.Handle == rig.World.Foreground).Pid;
        // The game replaces its window, as some do when the resolution changes.
        rig.World.CloseWindow(rig.World.Foreground);
        Assert.Equal("ui", rig.FrontProcess);
        rig.Run(300);
        rig.World.OpenWindow(pid, "Game, second window", activate: false);
        rig.Run(1200);
        Assert.Equal((SessionState.InGame, Game), (rig.View.State, rig.FrontProcess));
    }

    [Fact]
    public void Returning_to_a_game_without_a_window_is_ignored()
    {
        using var rig = InGame();
        rig.Engine.OpenUi();
        rig.Run(100);
        rig.World.CloseWindow(rig.World.Windows.First(w => w.ClassName == "SimGame").Handle);
        rig.Engine.ReturnToGame();
        rig.Run(100);
        Assert.Equal((SessionState.Overlay, "ui"), (rig.View.State, rig.FrontProcess));
    }

    // From a real PC, version 1.0.0: in the first full session the home screen took no input at all. Nothing on
    // screen stood before it, and at the home screen nobody looked at who had the keyboard.

    [Fact]
    public void At_the_home_screen_a_window_out_of_sight_never_keeps_the_keyboard_however_often_it_takes_it()
    {
        using var rig = new SimRig();
        var thief = rig.World.StartProcess("steamwebhelper", @"C:\Steam\steamwebhelper.exe");
        // It takes the keyboard back more often than a window is pushed away before the user is asked.
        rig.World.OpenWindow(thief.Pid, "", "Chrome_WidgetWin_0", steals: 12, hidden: true);
        // Met at once at first, then less and less often, so that a window that never gives up costs nothing.
        rig.Run(60_000);
        Assert.Equal((SessionState.Home, "ui"), (rig.View.State, rig.FrontProcess));
        Assert.Equal(0, rig.World.Windows.Single(w => w.Pid == thief.Pid).StealsLeft);
        // A window nobody can see is nothing to click on and nothing to list for the user.
        Assert.False(rig.World.PointerMode);
        Assert.DoesNotContain("pointer", rig.View.Notices);
        Assert.Empty(rig.View.Attention);
    }

    [Fact]
    public void At_the_home_screen_the_ui_hears_the_controller_while_a_window_out_of_sight_holds_the_keyboard()
    {
        using var rig = new SimRig();
        var thief = rig.World.StartProcess("unseen", @"C:\Apps\unseen.exe");
        // Windows will not give the keyboard back, whatever is tried.
        rig.World.RefuseFocusFor = rig.Ui;
        rig.World.OpenWindow(thief.Pid, "", width: 1, height: 1);
        rig.Run(2000);
        Assert.Equal("unseen", rig.FrontProcess);
        Assert.Contains("ui-alone", rig.View.Notices);
        Assert.DoesNotContain("pointer", rig.View.Notices);
        // The moment Windows allows it, the keyboard is back, and nothing needs saying any more.
        rig.World.RefuseFocusFor = default;
        rig.Run(1000);
        Assert.Equal("ui", rig.FrontProcess);
        Assert.DoesNotContain("ui-alone", rig.View.Notices);
    }

    [Fact]
    public void At_the_home_screen_a_window_that_was_pushed_away_and_kept_the_keyboard_is_tried_again()
    {
        using var rig = new SimRig();
        var thief = rig.World.StartProcess("stubborn", @"C:\Apps\stubborn.exe");
        rig.World.RefuseFocusFor = rig.Ui;
        rig.World.OpenWindow(thief.Pid, "Stays where it is", width: 800, height: 600);
        rig.Run(1000);
        Assert.Equal("stubborn", rig.FrontProcess);
        // It can be seen, so the UI is not told that it has the screen to itself.
        Assert.DoesNotContain("ui-alone", rig.View.Notices);
        rig.World.RefuseFocusFor = default;
        rig.Run(1000);
        Assert.Equal("ui", rig.FrontProcess);
    }

    [Fact]
    public void At_the_home_screen_the_keyboard_never_stays_with_nobody()
    {
        using var rig = new SimRig();
        Assert.Equal("ui", rig.FrontProcess);
        rig.World.LoseForeground();
        Assert.Equal("none", rig.FrontProcess);
        rig.Run(1500);
        Assert.Equal("ui", rig.FrontProcess);
    }

    [Fact]
    public void A_window_the_user_can_see_and_chose_keeps_the_keyboard_at_the_home_screen()
    {
        using var rig = new SimRig();
        rig.Engine.WelcomeNextWindow();
        var settings = rig.World.StartProcess("systemsettings", @"C:\Windows\ImmersiveControlPanel\SystemSettings.exe");
        rig.World.OpenWindow(settings.Pid, "Settings", "ApplicationFrameWindow", width: 1200, height: 800);
        rig.Run(10_000);
        Assert.Equal("systemsettings", rig.FrontProcess);
        Assert.DoesNotContain("ui-alone", rig.View.Notices);
    }

    [Fact]
    public void A_game_running_as_administrator_is_followed_and_flagged()
    {
        using var rig = new SimRig();
        var game = SimStore.Library[0];
        var process = rig.World.StartProcess("admingame", @"C:\Games\5000\admingame.exe", job: "j1", elevated: true);
        rig.Start(game, new LaunchSession { Game = game with { InstallDir = null }, JobId = "j1" });
        rig.Run(100);
        rig.World.OpenWindow(process.Pid, "Admin game");
        rig.Run(1000);
        Assert.Equal((SessionState.InGame, "admingame"), (rig.View.State, rig.FrontProcess));
        Assert.Equal(["game-elevated"], rig.View.Notices);
        rig.World.EndProcess(process.Pid);
        rig.Run(3000);
        Assert.Equal(SessionState.Home, rig.View.State);
        Assert.Empty(rig.View.Notices);
    }
}
