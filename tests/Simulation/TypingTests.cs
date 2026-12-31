using App.Core.Input;
using App.Core.Session;
using App.Platform.Sim;

namespace App.Tests.Simulation;

/// <summary>
/// Writing into a launcher's window with the controller: one button on the controller-as-mouse brings our keyboard
/// to the front, and what is written there is typed into the window it was asked for, and nowhere else.
/// </summary>
public class TypingTests
{
    private static SimRig WithLauncher(out SimWindow launcher, ListLog? log = null)
    {
        var rig = new SimRig(new() { ["launch.surfaceAfterMs"] = "0" }, log: log);
        rig.Launch(SimScenarios.Slow);
        rig.Run(500);
        var process = rig.World.StartProcess("eadesktop", @"C:\Program Files\eadesktop\eadesktop.exe");
        launcher = rig.World.OpenWindow(process.Pid, "Sign in to EA", "Window", true, 0, width: 1280, height: 720);
        rig.Run(100);
        Assert.Equal((SessionState.Launching, launcher.Handle, true), (rig.View.State, rig.World.Foreground, rig.World.PointerMode));
        return rig;
    }

    private static void Ask(SimRig rig)
    {
        rig.World.Signal(InputSignal.Type);
        rig.Run(50);
    }

    [Fact]
    public void The_keyboard_comes_to_the_front_and_what_is_written_is_typed_into_the_launcher()
    {
        using var rig = WithLauncher(out var launcher);
        var signals = new List<InputSignal>();
        rig.Engine.Signal += signals.Add;
        Ask(rig);
        Assert.Equal((rig.Ui, false, "Sign in to EA"), (rig.World.Foreground, rig.World.PointerMode, rig.Engine.TypeTitle));
        Assert.Equal([InputSignal.Type], signals);
        Assert.Equal(SessionState.Launching, rig.View.State);

        rig.Engine.TypeText("player@example.com");
        rig.Run(100);
        // The window is back first; the text follows once it is really in front.
        Assert.Equal(launcher.Handle, rig.World.Foreground);
        rig.Run(300);
        Assert.Equal([(launcher.Handle, "player@example.com")], rig.World.Typed);
        Assert.True(rig.World.PointerMode);
        Assert.Null(rig.Engine.TypeTitle);
        Assert.DoesNotContain("text-not-typed", rig.View.Notices);
    }

    [Fact]
    public void What_is_written_is_in_no_log_line_and_not_in_the_timeline()
    {
        const string secret = "S3cret-Pa55-phrase";
        var log = new ListLog();
        using var rig = WithLauncher(out var launcher, log);
        Ask(rig);
        rig.Engine.TypeText(secret);
        rig.Run(500);
        // Once typed, and once more where it is dropped on the way.
        Ask(rig);
        rig.World.RefuseFocusFor = launcher.Handle;
        rig.Engine.TypeText(secret);
        rig.Run(3000);
        Assert.Equal([(launcher.Handle, secret)], rig.World.Typed);
        lock (log.Lines)
        {
            Assert.Contains(log.Lines, l => l.StartsWith("input.text-typed", StringComparison.Ordinal) && l.Contains($"characters={secret.Length}"));
            Assert.Contains(log.Lines, l => l.StartsWith("input.text-dropped", StringComparison.Ordinal));
            Assert.DoesNotContain(log.Lines, l => l.Contains(secret) || l.Contains("S3cret"));
        }
        Assert.DoesNotContain(secret, System.Text.Json.JsonSerializer.Serialize(rig.Engine.Timeline.Records));
    }

    [Fact]
    public void Giving_up_brings_the_launcher_back_and_types_nothing()
    {
        using var rig = WithLauncher(out var launcher);
        Ask(rig);
        rig.Engine.TypeText(null);
        rig.Run(500);
        Assert.Equal(launcher.Handle, rig.World.Foreground);
        Assert.Empty(rig.World.Typed);
        Assert.DoesNotContain("text-not-typed", rig.View.Notices);
    }

    [Fact]
    public void Text_without_a_question_goes_nowhere()
    {
        using var rig = WithLauncher(out var launcher);
        rig.Engine.TypeText("anything");
        rig.Run(500);
        Assert.Empty(rig.World.Typed);
        Assert.Equal(launcher.Handle, rig.World.Foreground);
        // And one answer is used once.
        Ask(rig);
        rig.Engine.TypeText("once");
        rig.Engine.TypeText("twice");
        rig.Run(500);
        Assert.Equal([(launcher.Handle, "once")], rig.World.Typed);
    }

    [Fact]
    public void A_game_is_never_written_into()
    {
        using var rig = new SimRig();
        rig.Launch(SimScenarios.Normal);
        rig.Run(3000);
        // The user's own switch makes the controller a mouse on the game. The keyboard still does not come.
        rig.World.Signal(InputSignal.Pointer);
        rig.Run(50);
        Assert.True(rig.World.PointerMode);
        var game = rig.World.Foreground;
        Ask(rig);
        Assert.Equal((SessionState.InGame, game), (rig.View.State, rig.World.Foreground));
        Assert.Null(rig.Engine.TypeTitle);
        rig.Engine.TypeText("into the game");
        rig.Run(500);
        Assert.Empty(rig.World.Typed);
    }

    [Fact]
    public void Without_the_controller_as_a_mouse_nothing_is_asked()
    {
        using var rig = new SimRig();
        Ask(rig);
        Assert.Null(rig.Engine.TypeTitle);
        Assert.Equal(rig.Ui, rig.World.Foreground);
    }

    [Fact]
    public void A_window_that_closed_meanwhile_gets_nothing_and_the_user_is_told()
    {
        using var rig = WithLauncher(out var launcher);
        Ask(rig);
        rig.World.CloseWindow(launcher.Handle);
        rig.Run(50);
        rig.Engine.TypeText("secret");
        rig.Run(3000);
        Assert.Empty(rig.World.Typed);
        Assert.Contains("text-not-typed", rig.View.Notices);
        Assert.Equal(rig.Ui, rig.World.Foreground);
    }

    [Fact]
    public void Text_is_dropped_when_the_window_does_not_come_to_the_front()
    {
        using var rig = WithLauncher(out var launcher);
        Ask(rig);
        rig.World.RefuseFocusFor = launcher.Handle;
        rig.Engine.TypeText("secret");
        rig.Run(3000);
        // Never into whatever else happens to be in front.
        Assert.Empty(rig.World.Typed);
        Assert.Contains("text-not-typed", rig.View.Notices);
    }

    [Fact]
    public void Windows_refusing_the_keys_is_told_to_the_user_and_the_next_try_starts_clean()
    {
        using var rig = WithLauncher(out var launcher);
        rig.World.TypingRefused = true;
        Ask(rig);
        rig.Engine.TypeText("secret");
        rig.Run(500);
        Assert.Contains("text-not-typed", rig.View.Notices);
        rig.World.TypingRefused = false;
        Ask(rig);
        Assert.DoesNotContain("text-not-typed", rig.View.Notices);
        rig.Engine.TypeText("again");
        rig.Run(500);
        Assert.Equal([(launcher.Handle, "again")], rig.World.Typed);
    }

    [Fact]
    public void Over_a_running_game_the_dialog_gets_the_text_and_the_session_is_in_the_game_again()
    {
        using var rig = new SimRig();
        rig.Launch(SimScenarios.Normal);
        rig.Run(3000);
        var process = rig.World.StartProcess("redeem", @"C:\Games\Redeem\redeem.exe");
        var dialog = rig.World.OpenWindow(process.Pid, "Enter your code", "Window", true, 0, width: 800, height: 400);
        rig.Run(100);
        // The focus rules keep it behind the game and list it; the user brings it forward from the quick menu.
        var listed = Assert.Single(rig.View.Attention);
        rig.Engine.ResolveAttention(listed.Id, true);
        rig.Run(100);
        Assert.Equal((dialog.Handle, true), (rig.World.Foreground, rig.World.PointerMode));
        var before = rig.View.State;
        Ask(rig);
        Assert.Equal((rig.Ui, "Enter your code"), (rig.World.Foreground, rig.Engine.TypeTitle));
        Assert.NotEqual(SessionState.InGame, rig.View.State);
        rig.Engine.TypeText("ABCD-1234");
        rig.Run(500);
        Assert.Equal(before, rig.View.State);
        Assert.Equal([(dialog.Handle, "ABCD-1234")], rig.World.Typed);
    }

    [Fact]
    public void Leaving_the_session_forgets_the_question_and_text_on_its_way()
    {
        using var rig = WithLauncher(out var launcher);
        Ask(rig);
        rig.Engine.TypeText("secret");
        rig.Engine.Exit("test");
        rig.Run(3000);
        Assert.Empty(rig.World.Typed);
        Assert.Null(rig.Engine.TypeTitle);
    }

    [Theory]
    [InlineData("a", true), InlineData("Pa$$ w0rd ñ€", true), InlineData("", false), InlineData(null, false), InlineData("two\nlines", false),
     InlineData("tab\there", false), InlineData("bell\a", false)]
    public void Only_one_line_of_real_characters_counts_as_text(string? text, bool valid) => Assert.Equal(valid, TypedText.IsValid(text));

    [Fact]
    public void Text_has_an_end()
    {
        Assert.True(TypedText.IsValid(new string('x', TypedText.MaxLength)));
        Assert.False(TypedText.IsValid(new string('x', TypedText.MaxLength + 1)));
    }

    [Fact]
    public void The_keyboard_button_counts_only_when_pressed_and_let_go_alone()
    {
        var button = new TextButton();
        Assert.False(button.Update(PadButtons.RightThumb));
        Assert.True(button.Update(PadButtons.None));
        // Joined by another button, it is the combination that switches the mouse mode, in whichever order.
        Assert.False(button.Update(PadButtons.RightThumb));
        Assert.False(button.Update(PadButtons.RightThumb | PadButtons.Back));
        Assert.False(button.Update(PadButtons.RightThumb));
        Assert.False(button.Update(PadButtons.None));
        Assert.False(button.Update(PadButtons.Back));
        Assert.False(button.Update(PadButtons.Back | PadButtons.RightThumb));
        Assert.False(button.Update(PadButtons.RightThumb));
        Assert.False(button.Update(PadButtons.None));
        // Held when the mode began: letting go asks nothing.
        button.Begin(PadButtons.RightThumb);
        Assert.False(button.Update(PadButtons.None));
        // While it is down, the other buttons do their own work and it still does not ask.
        Assert.False(button.Update(PadButtons.RightThumb));
        Assert.False(button.Update(PadButtons.RightThumb | PadButtons.A));
        Assert.False(button.Update(PadButtons.A));
        Assert.False(button.Update(PadButtons.None));
    }
}
