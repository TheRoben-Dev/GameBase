using App.Core.Focus;
using App.Core.Input;
using App.Core.Platform;

namespace App.Tests.Unit;

public class PadPointerTests
{
    private const float Frame = 1 / 120f;

    private static PadState Stick(float x, float y, PadButtons buttons = PadButtons.None) => new(buttons, x, y, 0, 0);
    private static PadState Buttons(PadButtons buttons) => new(buttons, 0, 0, 0, 0);

    private static (int X, int Y) Travel(PadPointer pointer, PadState pad, int frames)
    {
        var (x, y) = (0, 0);
        for (var i = 0; i < frames; i++)
        {
            var a = pointer.Update(pad, Frame);
            (x, y) = (x + a.MoveX, y + a.MoveY);
        }
        return (x, y);
    }

    [Fact]
    public void A_resting_or_worn_stick_moves_nothing()
    {
        var pointer = new PadPointer();
        Assert.Equal((0, 0), Travel(pointer, Stick(0.2f, -0.12f), 600));
        Assert.True(pointer.Update(Stick(0.1f, 0.1f), Frame).IsNothing);
    }

    [Fact]
    public void A_full_push_travels_at_the_top_speed_and_up_on_the_stick_is_up_on_the_screen()
    {
        var (x, y) = Travel(new PadPointer(), Stick(1, 0), 120);
        Assert.InRange(x, 1495, 1500);
        Assert.Equal(0, y);
        (x, y) = Travel(new PadPointer(), Stick(0, 1), 120);
        Assert.Equal(0, x);
        Assert.InRange(y, -1500, -1495);
    }

    [Fact]
    public void A_small_push_is_much_finer_than_its_share_of_the_way()
    {
        // Halfway between the dead zone and the edge gives well under half the speed, which is what makes small targets reachable.
        var (x, _) = Travel(new PadPointer(), Stick(0.62f, 0), 120);
        Assert.InRange(x, 200, 450);
    }

    [Fact]
    public void Movement_starts_from_zero_at_the_edge_of_the_dead_zone()
    {
        var (x, _) = Travel(new PadPointer(), Stick(0.25f, 0), 120);
        Assert.InRange(x, 0, 2);
    }

    [Fact]
    public void Slow_movement_adds_up_instead_of_being_rounded_away()
    {
        var pointer = new PadPointer();
        var pad = Stick(0.4f, 0);
        var single = pointer.Update(pad, Frame);
        Assert.Equal(0, single.MoveX);
        var (x, _) = Travel(pointer, pad, 240);
        Assert.InRange(x, 20, 200);
    }

    [Fact]
    public void A_diagonal_push_is_no_faster_than_a_straight_one()
    {
        var (x, y) = Travel(new PadPointer(), Stick(1, 1), 120);
        Assert.InRange(Math.Sqrt(x * x + y * y), 1480, 1502);
    }

    [Fact]
    public void A_is_the_left_button_and_holding_it_drags()
    {
        var pointer = new PadPointer();
        Assert.Equal(MouseButtons.Left, pointer.Update(Buttons(PadButtons.A), Frame).Press);
        var held = pointer.Update(Stick(1, 0, PadButtons.A), Frame);
        Assert.Equal((MouseButtons.None, MouseButtons.None), (held.Press, held.Release));
        Assert.True(held.MoveX > 0);
        Assert.Equal(MouseButtons.Left, pointer.Update(Buttons(PadButtons.None), Frame).Release);
    }

    [Fact]
    public void X_is_the_right_button()
    {
        var pointer = new PadPointer();
        Assert.Equal(MouseButtons.Right, pointer.Update(Buttons(PadButtons.X), Frame).Press);
        Assert.Equal(MouseButtons.Right, pointer.Update(Buttons(PadButtons.None), Frame).Release);
    }

    [Fact]
    public void B_and_Y_send_escape_and_enter_once_however_long_they_are_held()
    {
        var pointer = new PadPointer();
        Assert.Equal([0x1B], pointer.Update(Buttons(PadButtons.B), Frame).Keys);
        for (var i = 0; i < 300; i++) Assert.Empty(pointer.Update(Buttons(PadButtons.B), Frame).Keys);
        pointer.Update(Buttons(PadButtons.None), Frame);
        Assert.Equal([0x0D], pointer.Update(Buttons(PadButtons.Y), Frame).Keys);
    }

    [Fact]
    public void The_dpad_sends_arrow_keys_that_repeat_after_a_pause()
    {
        var pointer = new PadPointer();
        var keys = new List<(int Frame, int Key)>();
        for (var i = 0; i < 120; i++)
            foreach (var key in pointer.Update(Buttons(PadButtons.DpadDown), Frame).Keys) keys.Add((i, key));
        Assert.All(keys, k => Assert.Equal(0x28, k.Key));
        Assert.Equal(0, keys[0].Frame);
        // Nothing for 0.4 seconds, then about eleven a second: 1 + (1.0 - 0.4) / 0.09 presses within the second.
        Assert.InRange(keys[1].Frame, 46, 50);
        Assert.InRange(keys.Count, 7, 9);
    }

    [Fact]
    public void The_bumpers_are_backspace_and_tab_and_only_backspace_repeats()
    {
        var pointer = new PadPointer();
        var keys = new List<int>();
        for (var i = 0; i < 120; i++) keys.AddRange(pointer.Update(Buttons(PadButtons.LeftShoulder), Frame).Keys);
        Assert.All(keys, k => Assert.Equal(0x08, k));
        Assert.InRange(keys.Count, 7, 9);
        pointer.Update(Buttons(PadButtons.None), Frame);
        keys.Clear();
        for (var i = 0; i < 120; i++) keys.AddRange(pointer.Update(Buttons(PadButtons.RightShoulder), Frame).Keys);
        Assert.Equal([0x09], keys);
    }

    [Fact]
    public void Pressing_the_right_stick_alone_asks_for_the_keyboard_once_and_sends_nothing_to_windows()
    {
        var pointer = new PadPointer();
        var down = pointer.Update(Buttons(PadButtons.RightThumb), Frame);
        Assert.True(down is { IsNothing: true, AskText: false });
        var up = pointer.Update(Buttons(PadButtons.None), Frame);
        Assert.True(up is { IsNothing: true, AskText: true });
        Assert.False(pointer.Update(Buttons(PadButtons.None), Frame).AskText);
        // Held when the mode began, as after the combination that switched it on: that press is not a question.
        pointer.Begin(PadButtons.RightThumb | PadButtons.Back);
        Assert.False(pointer.Update(Buttons(PadButtons.RightThumb), Frame).AskText);
        Assert.False(pointer.Update(Buttons(PadButtons.None), Frame).AskText);
    }

    [Fact]
    public void The_right_stick_scrolls_and_up_scrolls_up()
    {
        var pointer = new PadPointer();
        var wheel = 0;
        for (var i = 0; i < 120; i++) wheel += pointer.Update(new(PadButtons.None, 0, 0, 0, 1), Frame).Wheel;
        Assert.InRange(wheel, 13 * 120, 14 * 120);
        wheel = 0;
        for (var i = 0; i < 120; i++) wheel += pointer.Update(new(PadButtons.None, 0, 0, 0, -1), Frame).Wheel;
        Assert.InRange(wheel, -14 * 120, -13 * 120);
    }

    [Fact]
    public void Buttons_that_were_down_when_the_mode_began_do_not_click()
    {
        var pointer = new PadPointer();
        pointer.Begin(PadButtons.A | PadButtons.Back | PadButtons.RightThumb);
        var first = pointer.Update(Buttons(PadButtons.A | PadButtons.Back | PadButtons.RightThumb), Frame);
        Assert.True(first.IsNothing);
        // Letting go of a button that never went down as a click is no click either.
        pointer.Begin(PadButtons.B);
        Assert.Empty(pointer.Update(Buttons(PadButtons.B), Frame).Keys);
    }

    [Fact]
    public void Ending_the_mode_lets_go_of_a_held_button()
    {
        var pointer = new PadPointer();
        pointer.Update(Buttons(PadButtons.A | PadButtons.X), Frame);
        Assert.Equal(MouseButtons.Left | MouseButtons.Right, pointer.Release().Release);
        Assert.True(pointer.Release().IsNothing);
    }

    [Theory]
    [InlineData("steam", "Hollow Harbor", true)]
    [InlineData("eadesktop", "EA", true)]
    [InlineData("upc", "Ubisoft Connect", true)]
    [InlineData("epicgameslauncher", "Epic Games Launcher", true)]
    [InlineData("galaxyclient", "GOG Galaxy", true)]
    [InlineData("battle.net", "Battle.net", true)]
    [InlineData("discord", "Discord", false)]
    [InlineData("msiexec", "Installing", false)]
    [InlineData("nvcontainer", "NVIDIA", false)]
    [InlineData("searchhost", "Search", false)]
    public void Only_game_launchers_are_marked_as_such(string process, string title, bool launcher)
    {
        var window = new WindowInfo(new(1), 50, process, "Window", title, true, false, false, 800, 600);
        var classification = new WindowClassifier(WindowClassifier.BuiltInRules()).Classify(window, new("steam:1", new HashSet<int>(), new HashSet<int> { 1 }));
        Assert.Equal((WindowClass.Noise, launcher), (classification.Class, classification.Launcher));
    }

    [Fact]
    public void A_user_rule_can_mark_a_launcher()
    {
        var rules = WindowClassifier.ParseRules("""[{ "id": "mine", "class": "Noise", "launcher": true, "process": "^mylauncher$" }]""");
        var window = new WindowInfo(new(1), 50, "mylauncher", "Window", "Play", true, false, false, 800, 600);
        Assert.True(new WindowClassifier(rules).Classify(window, new(null, new HashSet<int>(), new HashSet<int>())).Launcher);
    }
}
