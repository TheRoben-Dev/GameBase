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
    [InlineData(0x0400, 0, 0, 0, 0, false)]   // not a button
    [InlineData(-1, 0, 0, 0, 0, false)]
    [InlineData(0x10000, 0, 0, 0, 0, false)]
    [InlineData(0, 1.5, 0, 0, 0, false)]
    [InlineData(0, 0, double.NaN, 0, 0, false)]
    [InlineData(0, 0, 0, double.PositiveInfinity, 0, false)]
    public void Only_what_a_controller_could_say_is_taken_as_a_report(int buttons, double lx, double ly, double rx, double ry, bool valid) =>
        Assert.Equal(valid, ReportedPad.IsValid(buttons, lx, ly, rx, ry));
}
