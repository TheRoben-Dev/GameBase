using App.Core.Focus;
using App.Core.Input;
using App.Core.Session;
using App.Platform.Sim;

namespace App.Tests.Simulation;

/// <summary>
/// A game's launcher may stop and wait for a click before the game starts. These tests keep the promise that such a
/// window never leaves the user locked behind the splash.
/// </summary>
public class LauncherTests
{
    private const string Game = "5000";

    /// <summary>A launch that produces nothing by itself, so each test decides what appears.</summary>
    private static SimRig Launching(Dictionary<string, string>? flags = null)
    {
        var rig = new SimRig(flags);
        rig.Launch(SimScenarios.Slow);
        rig.Run(200);
        Assert.Equal((SessionState.Launching, "ui"), (rig.View.State, rig.FrontProcess));
        return rig;
    }

    private static SimWindow Open(SimRig rig, string process, string title, bool activate, int steals = 0)
    {
        var p = rig.World.Processes.FirstOrDefault(x => x.Name == process) ?? rig.World.StartProcess(process, $@"C:\Program Files\{process}\{process}.exe");
        return rig.World.OpenWindow(p.Pid, title, "Window", activate, steals, width: 1280, height: 720);
    }

    private static string[] Overrides(SimRig rig) => [.. rig.Engine.Timeline.Records.Where(r => r.Override is not null).Select(r => $"{r.Window.ProcessName}:{r.Override}")];

    [Fact]
    public void The_scripted_launcher_that_waits_for_a_click_ends_in_the_game()
    {
        using var rig = new SimRig();
        rig.Launch(SimScenarios.LauncherClick);
        rig.Run(3000);
        // Not yet: the window has waited for less than three seconds.
        Assert.Equal((SessionState.Launching, "ui", false), (rig.View.State, rig.FrontProcess, rig.World.PointerMode));
        rig.Run(1000);
        Assert.Equal((SessionState.Launching, "eadesktop", true), (rig.View.State, rig.FrontProcess, rig.World.PointerMode));
        Assert.Equal(["launcher-window", "pointer"], rig.View.Notices);
        Assert.Empty(rig.View.Attention);
        rig.Run(4000);
        Assert.Equal((SessionState.InGame, Game, false), (rig.View.State, rig.FrontProcess, rig.World.PointerMode));
        Assert.Empty(rig.View.Notices);
        Assert.Equal(["eadesktop:launcher-surfaced"], Overrides(rig));
    }

    [Fact]
    public void A_window_that_opens_behind_the_splash_without_asking_for_focus_is_brought_forward()
    {
        using var rig = Launching();
        var window = Open(rig, "gamelauncher", "Choose a version", activate: false);
        rig.Run(2900);
        Assert.Equal("ui", rig.FrontProcess);
        rig.Run(200);
        Assert.Equal(window.Handle, rig.World.Foreground);
        // And it stays there. Nothing takes it away while the user reads.
        rig.Run(20_000);
        Assert.Equal((window.Handle, SessionState.Launching), (rig.World.Foreground, rig.View.State));
    }

    [Fact]
    public void A_window_that_takes_focus_goes_behind_first_and_comes_back_when_it_keeps_waiting()
    {
        using var rig = Launching();
        var window = Open(rig, "eadesktop", "Update available", activate: true);
        rig.Run(100);
        Assert.Equal("ui", rig.FrontProcess);
        rig.Run(3000);
        Assert.Equal(window.Handle, rig.World.Foreground);
        Assert.Equal(["eadesktop:launcher-surfaced"], Overrides(rig));
    }

    [Fact]
    public void A_window_that_only_passes_by_never_reaches_the_front()
    {
        using var rig = Launching();
        var window = Open(rig, "eadesktop", "Preparing", activate: true);
        rig.Run(1500);
        rig.World.CloseWindow(window.Handle);
        rig.Run(5000);
        Assert.Equal("ui", rig.FrontProcess);
        Assert.Empty(Overrides(rig));
        Assert.DoesNotContain("launcher-window", rig.View.Notices);
        Assert.Equal(0, rig.WorstStolenMs);
    }

    [Fact]
    public void Once_the_user_deals_with_a_launcher_its_next_window_comes_through_at_once()
    {
        using var rig = Launching();
        var first = Open(rig, "eadesktop", "Choose a version", activate: false);
        rig.Run(3200);
        Assert.Equal(first.Handle, rig.World.Foreground);
        rig.World.CloseWindow(first.Handle);
        var second = Open(rig, "eadesktop", "Accept the terms", activate: true);
        rig.Run(100);
        Assert.Equal(second.Handle, rig.World.Foreground);
        Assert.Equal(["eadesktop:launcher-surfaced", "eadesktop:launcher-surfaced"], Overrides(rig));
    }

    [Fact]
    public void Overlays_and_other_known_noise_are_never_brought_forward()
    {
        using var rig = Launching();
        // A chat program's notification is known noise, and no launcher.
        var chat = Open(rig, "discord", "Discord", activate: true);
        rig.Run(50);
        Assert.Contains(rig.Engine.Timeline.Records, r => r is { Class: WindowClass.Noise, Action: FocusAction.Correct, Window.ProcessName: "discord" });
        rig.Run(10_000);
        Assert.Equal("ui", rig.FrontProcess);
        Assert.Contains(rig.World.Windows, w => w.Handle == chat.Handle);
        Assert.Empty(Overrides(rig));
    }

    [Fact]
    public void A_window_the_user_asked_for_at_home_stays_in_front_and_only_that_one()
    {
        using var rig = new SimRig();
        // Unasked, a window nobody knows is sent behind our screen.
        var unasked = Open(rig, "systemsettings", "Settings", activate: true);
        rig.Run(200);
        Assert.Equal("ui", rig.FrontProcess);
        rig.World.CloseWindow(unasked.Handle);

        rig.Engine.WelcomeNextWindow();
        rig.Run(50);
        var asked = Open(rig, "systemsettings", "Settings", activate: true);
        rig.Run(200);
        Assert.Equal((asked.Handle, true), (rig.World.Foreground, rig.World.PointerMode));
        // The welcome is for one window, not for whatever comes next.
        var other = Open(rig, "someotherprogram", "Hello", activate: true);
        rig.Run(200);
        Assert.NotEqual(other.Handle, rig.World.Foreground);
        Assert.Contains(rig.View.Attention, a => a.Process == "someotherprogram");
    }

    [Fact]
    public void At_home_the_menu_button_brings_our_screen_back_over_another_programs_window()
    {
        using var rig = new SimRig();
        rig.Engine.WelcomeNextWindow();
        rig.Run(50);
        var settings = Open(rig, "systemsettings", "Settings", activate: true);
        rig.Run(200);
        Assert.Equal(settings.Handle, rig.World.Foreground);
        rig.World.Signal(InputSignal.Menu);
        rig.Run(100);
        Assert.Equal((SessionState.Home, "ui", false), (rig.View.State, rig.FrontProcess, rig.World.PointerMode));
        // The window is still there, behind.
        Assert.Contains(rig.World.Windows, w => w.Handle == settings.Handle);
    }

    private const string Steam = "^steam(webhelper)?$";

    [Fact]
    public void Steams_chat_is_pushed_away_unasked_and_stays_in_front_when_it_was_asked_for()
    {
        using var rig = new SimRig();
        var unasked = Open(rig, "steamwebhelper", "Mara", activate: true);
        rig.Run(200);
        Assert.Equal("ui", rig.FrontProcess);
        rig.World.CloseWindow(unasked.Handle);

        rig.Engine.InviteWindow(Steam, "Mara");
        rig.Run(50);
        var chat = Open(rig, "steamwebhelper", "Mara", activate: true);
        rig.Run(5000);
        Assert.Equal((chat.Handle, true), (rig.World.Foreground, rig.World.PointerMode));
        Assert.Empty(rig.View.Attention);
        // Another program gains nothing from it.
        var other = Open(rig, "discord", "Discord", activate: true);
        rig.Run(200);
        Assert.NotEqual(other.Handle, rig.World.Foreground);
    }

    [Fact]
    public void A_chat_that_opens_behind_our_screen_is_fetched()
    {
        using var rig = new SimRig();
        // Steam's own window was there before and is not what was asked for.
        var client = Open(rig, "steamwebhelper", "Steam", activate: false);
        rig.Run(200);
        rig.Engine.InviteWindow(Steam, "Mara");
        rig.Run(50);
        Assert.Equal("ui", rig.FrontProcess);
        var chat = Open(rig, "steamwebhelper", "Mara", activate: false);
        rig.Run(1500);
        Assert.Equal((chat.Handle, true), (rig.World.Foreground, rig.World.PointerMode));
        Assert.NotEqual(client.Handle, rig.World.Foreground);
    }

    [Fact]
    public void Closing_the_chat_or_pressing_the_menu_button_leads_back_and_asking_again_fetches_the_same_window()
    {
        using var rig = new SimRig();
        Open(rig, "steamwebhelper", "Steam", activate: false);
        rig.Engine.InviteWindow(Steam, "Mara");
        rig.Run(50);
        // Steam may call the window something else than the friend.
        var chat = Open(rig, "steamwebhelper", "Chat", activate: false);
        rig.Run(1500);
        Assert.Equal(chat.Handle, rig.World.Foreground);

        rig.World.Signal(InputSignal.Menu);
        rig.Run(5000);
        Assert.Equal((SessionState.Home, "ui", false), (rig.View.State, rig.FrontProcess, rig.World.PointerMode));

        // The window is still open. Steam shows nothing new for the second request, and cannot put it in front.
        rig.Engine.InviteWindow(Steam, "Mara");
        rig.Run(3000);
        Assert.Equal((chat.Handle, true), (rig.World.Foreground, rig.World.PointerMode));

        rig.World.CloseWindow(chat.Handle);
        rig.Run(2000);
        Assert.Equal((SessionState.Home, "ui", false), (rig.View.State, rig.FrontProcess, rig.World.PointerMode));
        Assert.DoesNotContain("ui-alone", rig.View.Notices);
    }

    [Fact]
    public void What_the_user_opens_from_an_invited_window_stays_in_front_however_late_and_nothing_else_does()
    {
        using var rig = new SimRig();
        rig.Engine.InviteWindow(Steam, "Friends");
        rig.Run(50);
        var list = Open(rig, "steamwebhelper", "Friends List", activate: true);
        // Long after the invitation ran out, the user clicks a friend in that list, and Steam opens the chat.
        rig.Run(40_000);
        Assert.Equal((list.Handle, true), (rig.World.Foreground, rig.World.PointerMode));
        var chat = Open(rig, "steamwebhelper", "Mara", activate: true);
        rig.Run(2000);
        Assert.Equal((chat.Handle, true), (rig.World.Foreground, rig.World.PointerMode));
        Assert.Empty(rig.View.Attention);
        // Another program that comes in front of it is no part of this.
        var other = Open(rig, "discord", "Discord", activate: true);
        rig.Run(500);
        Assert.NotEqual(other.Handle, rig.World.Foreground);
        rig.World.CloseWindow(other.Handle);

        // Back at our own screen, a window of Steam's that comes by itself is pushed away as ever.
        rig.World.Signal(InputSignal.Menu);
        rig.Run(3000);
        Assert.Equal((SessionState.Home, "ui"), (rig.View.State, rig.FrontProcess));
        var unasked = Open(rig, "steamwebhelper", "Steam News", activate: true);
        rig.Run(500);
        Assert.NotEqual(unasked.Handle, rig.World.Foreground);
        Assert.Equal("ui", rig.FrontProcess);
    }

    [Fact]
    public void A_chat_that_takes_its_time_still_comes_in_front_of_the_window_that_was_fetched_meanwhile()
    {
        using var rig = new SimRig();
        // Only Steam's main window is there. It is fetched as the only candidate, and the chat shows seconds later.
        var client = Open(rig, "steamwebhelper", "Steam", activate: false);
        rig.Run(200);
        rig.Engine.InviteWindow(Steam, "Mara");
        rig.Run(2500);
        Assert.Equal(client.Handle, rig.World.Foreground);
        rig.Run(6000);
        var chat = Open(rig, "steamwebhelper", "Mara", activate: true);
        rig.Run(2000);
        Assert.Equal((chat.Handle, true), (rig.World.Foreground, rig.World.PointerMode));
    }

    [Fact]
    public void An_invitation_runs_out_and_never_fetches_a_window_that_was_not_asked_for()
    {
        using var rig = new SimRig();
        Open(rig, "steamwebhelper", "Steam", activate: false);
        Open(rig, "steamwebhelper", "Friends List", activate: false);
        rig.Run(200);
        // Two windows were there, neither is named, none is new: nothing can be told apart, so nothing is fetched.
        rig.Engine.InviteWindow(Steam, "Mara");
        rig.Run(20_000);
        Assert.Equal("ui", rig.FrontProcess);
        Open(rig, "steamwebhelper", "Mara", activate: true);
        rig.Run(200);
        Assert.Equal("ui", rig.FrontProcess);
    }

    [Fact]
    public void A_welcome_that_nobody_takes_runs_out()
    {
        using var rig = new SimRig();
        rig.Engine.WelcomeNextWindow();
        rig.Run(20_000);
        Open(rig, "systemsettings", "Settings", activate: true);
        rig.Run(200);
        Assert.Equal("ui", rig.FrontProcess);
    }

    [Fact]
    public void A_required_dialog_that_opens_in_the_background_gets_the_screen_at_once()
    {
        using var rig = Launching();
        var prompt = Open(rig, "consent", "User Account Control", activate: false);
        rig.Run(100);
        Assert.Equal((prompt.Handle, true), (rig.World.Foreground, rig.World.PointerMode));
        Assert.Contains(rig.View.Attention, a => a.Reason == "required");
    }

    [Fact]
    public void With_zero_delay_every_candidate_comes_through_immediately()
    {
        using var rig = Launching(new() { ["launch.surfaceAfterMs"] = "0" });
        var window = Open(rig, "eadesktop", "Play", activate: true);
        rig.Run(50);
        Assert.Equal(window.Handle, rig.World.Foreground);
    }

    [Fact]
    public void Switched_off_the_window_stays_behind_and_the_timeout_still_offers_a_way_out()
    {
        using var rig = Launching(new() { ["launch.surfaceWindows"] = "off" });
        Open(rig, "eadesktop", "Play", activate: true);
        rig.Run(40_000);
        Assert.Equal(("ui", false), (rig.FrontProcess, rig.World.PointerMode));
        rig.Run(6000);
        Assert.True(rig.View.LaunchTimedOut);
    }

    [Fact]
    public void When_the_game_shows_the_launcher_is_noise_again_and_the_controller_is_a_controller()
    {
        using var rig = new SimRig();
        rig.Launch(SimScenarios.Normal);
        var launcher = Open(rig, "eadesktop", "Play", activate: false);
        rig.Run(1000);
        // The game's window is not there yet, the launcher has waited for a second. Make it wait long enough.
        Assert.Equal(SessionState.Launching, rig.View.State);
        rig.Run(1100);
        Assert.Equal(SessionState.Launching, rig.View.State);
        rig.Run(300);
        Assert.Equal((SessionState.InGame, Game, false), (rig.View.State, rig.FrontProcess, rig.World.PointerMode));
        // The same launcher window pushing in now is an interruption like any other.
        rig.World.Activate(launcher.Handle);
        rig.Run(100);
        Assert.Equal(Game, rig.FrontProcess);
    }

    [Fact]
    public void A_surfaced_launcher_loses_its_place_once_the_game_runs()
    {
        using var rig = new SimRig(new() { ["launch.surfaceAfterMs"] = "500" });
        rig.Launch(SimScenarios.Normal);
        var launcher = Open(rig, "eadesktop", "Play", activate: false);
        rig.Run(1000);
        Assert.Equal((launcher.Handle, true), (rig.World.Foreground, rig.World.PointerMode));
        rig.Run(2000);
        Assert.Equal((SessionState.InGame, Game, false), (rig.View.State, rig.FrontProcess, rig.World.PointerMode));
        rig.World.Activate(launcher.Handle);
        rig.Run(100);
        Assert.Equal(Game, rig.FrontProcess);
    }

    [Fact]
    public void The_pointer_switch_turns_the_mode_on_for_the_window_in_front_and_off_again()
    {
        using var rig = new SimRig();
        rig.Launch(SimScenarios.Normal);
        rig.Run(3000);
        Assert.Equal((SessionState.InGame, false), (rig.View.State, rig.World.PointerMode));
        // A game's own launcher counts as the game, so only the user can say that it needs a mouse.
        rig.World.Signal(InputSignal.Pointer);
        rig.Run(50);
        Assert.Equal((true, true), (rig.World.PointerMode, rig.View.Notices.Contains("pointer")));
        rig.World.Signal(InputSignal.Pointer);
        rig.Run(50);
        Assert.Equal((false, false), (rig.World.PointerMode, rig.View.Notices.Contains("pointer")));
    }

    [Fact]
    public void A_manual_pointer_ends_when_another_window_takes_over()
    {
        using var rig = new SimRig();
        rig.Launch(SimScenarios.Normal);
        rig.Run(3000);
        rig.World.Signal(InputSignal.Pointer);
        rig.Run(50);
        Assert.True(rig.World.PointerMode);
        rig.World.Signal(InputSignal.Menu);
        rig.Run(100);
        Assert.Equal((SessionState.Overlay, false), (rig.View.State, rig.World.PointerMode));
    }

    [Fact]
    public void The_user_can_switch_the_pointer_off_on_a_launcher_and_it_stays_off()
    {
        using var rig = Launching(new() { ["launch.surfaceAfterMs"] = "0" });
        var window = Open(rig, "eadesktop", "Play", activate: true);
        rig.Run(50);
        Assert.True(rig.World.PointerMode);
        rig.World.Signal(InputSignal.Pointer);
        rig.Run(500);
        Assert.False(rig.World.PointerMode);
        // Also when the same window comes to the front once more.
        rig.World.Activate(rig.Ui);
        rig.Run(50);
        rig.World.Activate(window.Handle);
        rig.Run(50);
        Assert.Equal((window.Handle, false), (rig.World.Foreground, rig.World.PointerMode));
    }

    [Fact]
    public void The_pointer_switch_does_nothing_while_our_own_ui_is_in_front()
    {
        using var rig = new SimRig();
        rig.World.Signal(InputSignal.Pointer);
        rig.Run(50);
        Assert.Equal(("ui", false), (rig.FrontProcess, rig.World.PointerMode));
        Assert.DoesNotContain("pointer", rig.View.Notices);
    }

    [Fact]
    public void Leaving_the_session_always_ends_pointer_mode()
    {
        using var rig = Launching(new() { ["launch.surfaceAfterMs"] = "0" });
        Open(rig, "eadesktop", "Play", activate: true);
        rig.Run(50);
        Assert.True(rig.World.PointerMode);
        rig.World.Signal(InputSignal.Exit);
        rig.Run(100);
        Assert.Equal((SessionState.Desktop, false), (rig.View.State, rig.World.PointerMode));
    }

    [Fact]
    public void With_the_automatic_pointer_off_only_the_switch_turns_it_on()
    {
        using var rig = Launching(new() { ["launch.surfaceAfterMs"] = "0", ["input.pointerAuto"] = "off" });
        var window = Open(rig, "eadesktop", "Play", activate: true);
        rig.Run(50);
        Assert.Equal((window.Handle, false), (rig.World.Foreground, rig.World.PointerMode));
        rig.World.Signal(InputSignal.Pointer);
        rig.Run(50);
        Assert.True(rig.World.PointerMode);
    }
}
