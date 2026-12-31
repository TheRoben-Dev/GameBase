using App.Core.Input;

namespace App.Tests.Unit;

public class InputTests
{
    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private const PadButtons Combo = PadButtons.Back | PadButtons.Start;

    [Theory]
    [InlineData("ctrl+alt+backspace", KeyModifiers.Control | KeyModifiers.Alt, 0x08)]
    [InlineData(" Ctrl + Shift + F12 ", KeyModifiers.Control | KeyModifiers.Shift, 0x7B)]
    [InlineData("win+alt+q", KeyModifiers.Win | KeyModifiers.Alt, 0x51)]
    [InlineData("alt+7", KeyModifiers.Alt, 0x37)]
    public void Shortcuts_are_read(string text, KeyModifiers modifiers, int key) =>
        Assert.Equal(new Shortcut(modifiers, key), Shortcut.Parse(text));

    [Theory]
    [InlineData("")]
    [InlineData("backspace")]
    [InlineData("ctrl+alt")]
    [InlineData("ctrl+a+b")]
    [InlineData("ctrl+f25")]
    [InlineData("ctrl+plus")]
    public void Unusable_shortcuts_are_refused(string text) => Assert.Null(Shortcut.Parse(text));

    [Fact]
    public void Button_combinations_are_read()
    {
        Assert.Equal(Combo, Shortcut.ParseButtons("back+start"));
        Assert.Equal(PadButtons.LeftThumb | PadButtons.RightThumb, Shortcut.ParseButtons("LeftThumb + RightThumb"));
        Assert.Null(Shortcut.ParseButtons("guide"));
        Assert.Null(Shortcut.ParseButtons("none"));
        Assert.Null(Shortcut.ParseButtons("48"));
        Assert.Null(Shortcut.ParseButtons(""));
    }

    private static List<(double At, InputSignal Signal)> Feed(HoldDetector detector, params (double From, double To, PadButtons Held)[] spans)
    {
        var signals = new List<(double, InputSignal)>();
        foreach (var (from, to, held) in spans)
            for (var tenth = (int)Math.Round(from * 10); tenth < (int)Math.Round(to * 10); tenth++)
                if (detector.Update(held, T0.AddMilliseconds(tenth * 100)) is { } signal) signals.Add((tenth / 10.0, signal));
        return signals;
    }

    private static HoldDetector New() => new(Combo, TimeSpan.FromMilliseconds(600), TimeSpan.FromSeconds(3));

    [Fact]
    public void A_press_of_the_guide_button_is_the_menu_signal_once_per_press_and_only_where_asked_for()
    {
        HoldDetector Guided() => new(Combo, TimeSpan.FromMilliseconds(600), TimeSpan.FromSeconds(3), guide: true);
        Assert.Equal([(0.0, InputSignal.Menu), (1.0, InputSignal.Menu)],
            Feed(Guided(), (0, 0.5, PadButtons.Guide), (0.5, 1, PadButtons.None), (1, 5, PadButtons.Guide | PadButtons.A)));
        Assert.Empty(Feed(New(), (0, 5, PadButtons.Guide)));
        // The held combination is not disturbed by it, and the way out still comes.
        Assert.Equal([(0.0, InputSignal.Menu), (0.6, InputSignal.Menu), (3.0, InputSignal.Exit)], Feed(Guided(), (0, 4, Combo | PadButtons.Guide)));
        Assert.Equal([(0.6, InputSignal.Menu), (1.0, InputSignal.Menu), (3.0, InputSignal.Exit)], Feed(Guided(), (0, 1, Combo), (1, 4, Combo | PadButtons.Guide)));
    }

    [Fact]
    public void A_short_hold_opens_the_menu_once()
    {
        var signals = Feed(New(), (0, 1.5, Combo | PadButtons.A), (1.5, 2, PadButtons.None));
        Assert.Equal([(0.6, InputSignal.Menu)], signals);
    }

    [Fact]
    public void A_long_hold_exits_once_and_a_new_press_starts_over()
    {
        var signals = Feed(New(), (0, 10, Combo), (10, 10.5, PadButtons.None), (10.5, 11.5, Combo));
        Assert.Equal([(0.6, InputSignal.Menu), (3.0, InputSignal.Exit), (11.1, InputSignal.Menu)], signals);
    }

    [Fact]
    public void Taps_and_single_buttons_do_nothing()
    {
        Assert.Empty(Feed(New(), (0, 0.4, Combo), (0.4, 0.5, PadButtons.None), (0.5, 0.9, Combo), (0.9, 60, PadButtons.Start)));
    }

    [Fact]
    public void A_controller_that_first_reports_late_still_exits()
    {
        // The first reading already comes after both thresholds, as after a stalled poll.
        var detector = New();
        detector.Update(Combo, T0);
        Assert.Equal(InputSignal.Exit, detector.Update(Combo, T0.AddSeconds(30)));
        Assert.Null(detector.Update(Combo, T0.AddSeconds(31)));
    }

    [Fact]
    public void Each_part_can_be_turned_off()
    {
        Assert.Equal([(3.0, InputSignal.Exit)], Feed(new(Combo, TimeSpan.Zero, TimeSpan.FromSeconds(3)), (0, 5, Combo)));
        Assert.Equal([(0.6, InputSignal.Menu)], Feed(new(Combo, TimeSpan.FromMilliseconds(600), TimeSpan.Zero), (0, 5, Combo)));
    }

    [Fact]
    public void A_reported_controller_counts_only_for_a_moment()
    {
        long now = 1000;
        var pad = new ReportedPad(() => now);
        Assert.Null(pad.Read());
        pad.Report(new(Combo, 0.5f, 0, 0, 0));
        Assert.Equal(Combo, pad.Held);
        now += 300;
        Assert.Equal(0.5f, pad.Read()!.Value.LeftX);
        // The UI stopped talking: nothing is held any more, whatever it said last.
        now += 200;
        Assert.Null(pad.Read());
        Assert.Equal(PadButtons.None, pad.Held);
    }

    [Theory]
    [InlineData(0x0030, 0, 0, 0, 0, true)]
    [InlineData(0xF3FF, 1, -1, 0.5, -0.5, true)]
    [InlineData(0x0400, 0, 0, 0, 0, true)]    // the Guide button, which only the UI can report
    [InlineData(0x0800, 0, 0, 0, 0, false)]   // not a button
    [InlineData(-1, 0, 0, 0, 0, false)]
    [InlineData(0x10000, 0, 0, 0, 0, false)]
    [InlineData(0, 1.5, 0, 0, 0, false)]
    [InlineData(0, 0, double.NaN, 0, 0, false)]
    [InlineData(0, 0, 0, double.PositiveInfinity, 0, false)]
    public void Only_what_a_controller_could_say_is_taken_as_a_report(int buttons, double lx, double ly, double rx, double ry, bool valid) =>
        Assert.Equal(valid, ReportedPad.IsValid(buttons, lx, ly, rx, ry));
}

public class SystemKeyFilterTests
{
    private const int Win = SystemKeyFilter.LeftWin, D = 0x44, Backspace = 0x08, Control = 0x11, Alt = 0x12;
    private static SystemKeyFilter Filter() => new(Shortcut.Parse("ctrl+alt+backspace"));

    [Fact]
    public void The_windows_key_alone_is_kept_from_windows_and_asks_for_the_menu()
    {
        var filter = Filter();
        Assert.Equal((true, null), filter.Key(Win, down: true, false, false, false));
        Assert.Equal((true, InputSignal.Menu), filter.Key(Win, down: false, false, false, false));
    }

    [Fact]
    public void A_combination_with_the_windows_key_is_kept_back_and_asks_for_nothing()
    {
        var filter = Filter();
        filter.Key(Win, true, false, false, false);
        Assert.Equal((true, null), filter.Key(D, true, false, false, false));
        // The other key's release passes, so that nothing can stay stuck in a game.
        Assert.Equal((false, null), filter.Key(D, false, false, false, false));
        Assert.Equal((true, null), filter.Key(Win, false, false, false, false));
        Assert.Equal((false, null), filter.Key(D, true, false, false, false));
    }

    // A release that is swallowed while its press got through leaves the key held for all of Windows. Every key
    // after it is then a Windows shortcut, and Ctrl+Alt+Backspace is no longer the registered exit shortcut.
    [Fact]
    public void A_windows_key_that_was_down_before_the_session_is_let_go_for_windows_too()
    {
        var filter = Filter();
        Assert.Equal((false, null), filter.Key(Win, down: false, false, false, false));
        // And the next press is an ordinary one again.
        Assert.Equal((true, null), filter.Key(Win, true, false, false, false));
        Assert.Equal((true, InputSignal.Menu), filter.Key(Win, false, false, false, false));
    }

    [Fact]
    public void Task_manager_always_passes_and_the_switchers_never_do()
    {
        var filter = Filter();
        Assert.False(filter.Key(SystemKeyFilter.Escape, true, alt: false, control: true, shift: true).Block);
        Assert.True(filter.Key(SystemKeyFilter.Escape, true, alt: false, control: true, shift: false).Block);
        Assert.True(filter.Key(SystemKeyFilter.Escape, true, alt: true, control: false, shift: false).Block);
        Assert.True(filter.Key(SystemKeyFilter.Tab, true, alt: true, control: false, shift: false).Block);
        Assert.False(filter.Key(SystemKeyFilter.Tab, true, alt: false, control: false, shift: false).Block);
        Assert.False(filter.Key(SystemKeyFilter.Escape, true, alt: false, control: false, shift: false).Block);
    }

    [Fact]
    public void The_exit_shortcut_is_seen_with_exactly_its_own_keys_and_passes_on()
    {
        var filter = Filter();
        Assert.Equal((false, null), filter.Key(Control, true, false, true, false));
        Assert.Equal((false, null), filter.Key(Alt, true, true, true, false));
        Assert.Equal((false, InputSignal.Exit), filter.Key(Backspace, true, alt: true, control: true, shift: false));
        // Its release asks for nothing, and neither does the key with one modifier more or less.
        Assert.Null(filter.Key(Backspace, false, true, true, false).Signal);
        Assert.Null(filter.Key(Backspace, true, alt: true, control: true, shift: true).Signal);
        Assert.Null(filter.Key(Backspace, true, alt: false, control: true, shift: false).Signal);
        Assert.Null(new SystemKeyFilter(null).Key(Backspace, true, true, true, false).Signal);
    }
}
