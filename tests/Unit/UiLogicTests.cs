using App.Ui.Logic;

namespace App.Tests.Unit;

public class SpringTests
{
    private static float Settle(ref Spring spring, float target, SpringTuning tuning, float dt, float seconds)
    {
        var peak = spring.Value;
        for (var t = 0f; t < seconds; t += dt) peak = MathF.Max(peak, spring.Step(target, dt, tuning));
        return peak;
    }

    [Theory]
    [InlineData(0.82f)]
    [InlineData(1f)]
    [InlineData(1.6f)]
    public void It_arrives_and_rests(float damping)
    {
        var spring = new Spring(0);
        Settle(ref spring, 100, new(3, damping), 1 / 120f, 3);
        Assert.True(spring.IsSettled(100, 0.01f), $"value {spring.Value}, velocity {spring.Velocity}");
    }

    [Fact]
    public void Below_critical_damping_it_overshoots_a_little_and_at_it_never()
    {
        var lively = new Spring(0);
        Assert.InRange(Settle(ref lively, 100, SpringTuning.Snappy, 1 / 240f, 2), 100.2f, 103f);
        var calm = new Spring(0);
        Assert.InRange(Settle(ref calm, 100, SpringTuning.Gentle, 1 / 240f, 4), 99.9f, 100.0001f);
    }

    [Theory]
    [InlineData(1 / 30f)]
    [InlineData(1 / 60f)]
    [InlineData(1 / 144f)]
    [InlineData(1 / 240f)]
    public void The_path_is_the_same_at_every_refresh_rate(float dt)
    {
        // Exact integration: where the value is after half a second does not depend on how many frames it took.
        var reference = new Spring(0);
        reference.Step(100, 0.5f, SpringTuning.Snappy);
        var spring = new Spring(0);
        for (var i = 0; i < (int)MathF.Round(0.5f / dt); i++) spring.Step(100, dt, SpringTuning.Snappy);
        Assert.InRange(spring.Value, reference.Value - 0.05f, reference.Value + 0.05f);
        Assert.InRange(spring.Velocity, reference.Velocity - 1f, reference.Velocity + 1f);
    }

    [Fact]
    public void A_new_target_mid_flight_keeps_the_speed()
    {
        var spring = new Spring(0);
        for (var i = 0; i < 6; i++) spring.Step(100, 1 / 60f, SpringTuning.Snappy);
        var (value, velocity) = (spring.Value, spring.Velocity);
        Assert.True(velocity > 100);
        // Turned around: the very next moment it still moves forward, only slower. No jump, no stop.
        spring.Step(0, 1 / 1000f, SpringTuning.Snappy);
        Assert.InRange(spring.Value, value, value + velocity / 1000f);
        Assert.InRange(spring.Velocity, velocity * 0.5f, velocity);
    }

    [Fact]
    public void A_stalled_frame_can_not_make_it_explode()
    {
        var spring = new Spring(0);
        spring.Step(100, 5f, SpringTuning.Snappy);
        Assert.True(spring.IsSettled(100, 0.01f));
        spring.Step(100, 0, SpringTuning.Snappy);
        spring.Step(100, -1, SpringTuning.Snappy);
        Assert.Equal(100, spring.Value, 2);
    }
}

public class NavRepeatTests
{
    [Fact]
    public void A_tap_steps_in_the_frame_it_arrives()
    {
        var nav = new NavRepeat();
        Assert.Equal(1, nav.Update(1, 1 / 60f));
        Assert.Equal(0, nav.Update(0, 1 / 60f));
        Assert.Equal(1, nav.Update(-1, 1 / 60f));
    }

    [Fact]
    public void Holding_repeats_after_a_pause_and_then_gets_faster()
    {
        var nav = new NavRepeat();
        var frames = new List<int>();
        for (var i = 0; i < 240; i++)
            for (var s = nav.Update(1, 1 / 120f); s > 0; s--) frames.Add(i);
        Assert.Equal(0, frames[0]);
        Assert.InRange(frames[1], 35, 38); // 0.30 s
        var early = frames[3] - frames[2];
        var late = frames[^1] - frames[^2];
        Assert.True(late < early, $"{early} then {late}");
        Assert.InRange(late, 6, 8); // 0.055 s
    }

    [Fact]
    public void Changing_direction_while_held_answers_at_once()
    {
        var nav = new NavRepeat();
        nav.Update(1, 1 / 60f);
        Assert.Equal(0, nav.Update(1, 1 / 60f));
        Assert.Equal(1, nav.Update(-1, 1 / 60f));
    }

    [Fact]
    public void A_long_frame_never_causes_a_burst()
    {
        var nav = new NavRepeat();
        nav.Update(1, 1 / 60f);
        Assert.InRange(nav.Update(1, 2f), 1, 3);
        Assert.InRange(nav.Update(1, 1 / 60f), 0, 1);
    }
}

public class ShelfModelTests
{
    private static readonly ShelfMetrics Metrics = new();

    [Fact]
    public void Focus_moves_and_stops_at_both_ends()
    {
        var shelf = new ShelfModel(3, Metrics);
        Assert.False(shelf.Move(-1));
        Assert.True(shelf.Move(1));
        Assert.True(shelf.Move(5));
        Assert.Equal(2, shelf.Focus);
        Assert.False(shelf.Move(1));
    }

    [Fact]
    public void The_focused_card_is_the_anchor_and_neighbors_make_room_for_its_size()
    {
        var shelf = new ShelfModel(5, Metrics);
        shelf.FocusOn(2);
        Assert.Equal(0, shelf.OffsetOf(2));
        Assert.Equal(-shelf.OffsetOf(1), shelf.OffsetOf(3));
        // Edge to edge: the scaled card's half, the gap, the neighbor's half.
        var expected = Metrics.CardWidth * Metrics.FocusScale / 2 + Metrics.Gap + Metrics.CardWidth / 2;
        Assert.Equal(expected, shelf.OffsetOf(3), 3);
        Assert.Equal(Metrics.CardWidth + Metrics.Gap, shelf.OffsetOf(4) - shelf.OffsetOf(3), 3);
        Assert.Equal((Metrics.FocusScale, 1f), (shelf.ScaleOf(2), shelf.ScaleOf(3)));
    }

    [Fact]
    public void Only_cards_near_the_screen_need_artwork()
    {
        var shelf = new ShelfModel(200, Metrics);
        shelf.FocusOn(100);
        Assert.True(shelf.IsNear(104, 1920));
        Assert.False(shelf.IsNear(120, 1920));
        Assert.False(shelf.IsNear(80, 1920));
    }

    [Fact]
    public void A_shrinking_library_keeps_the_focus_inside()
    {
        var shelf = new ShelfModel(10, Metrics);
        shelf.FocusOn(9);
        shelf.Resize(4);
        Assert.Equal(3, shelf.Focus);
        shelf.Resize(0);
        Assert.Equal(0, shelf.Focus);
        Assert.False(shelf.Move(1));
    }
}

public class LruBudgetTests
{
    [Fact]
    public void The_least_recently_used_entries_go_first()
    {
        var cache = new LruBudget<string>(300);
        cache.Add("a", 100);
        cache.Add("b", 100);
        cache.Add("c", 100);
        cache.Touch("a");
        Assert.Equal(["b"], cache.Add("d", 100));
        Assert.Equal((300L, 3), (cache.Used, cache.Count));
        Assert.True(cache.Contains("a"));
    }

    [Fact]
    public void Pinned_entries_stay_even_when_that_exceeds_the_budget()
    {
        var cache = new LruBudget<string>(200);
        cache.Add("on-screen", 150);
        Assert.Empty(cache.Add("also-on-screen", 150, pinned: _ => true));
        Assert.Equal(300, cache.Used);
        // As soon as one is no longer needed, the next trim takes it.
        Assert.Equal(["on-screen"], cache.Trim(pinned: k => k == "also-on-screen"));
    }

    [Fact]
    public void The_entry_just_added_is_never_its_own_victim()
    {
        var cache = new LruBudget<string>(100);
        Assert.Empty(cache.Add("huge", 500));
        Assert.True(cache.Contains("huge"));
        Assert.Equal(["huge"], cache.Add("next", 50));
    }

    [Fact]
    public void Replacing_an_entry_counts_its_new_size_only()
    {
        var cache = new LruBudget<string>(1000);
        cache.Add("a", 400);
        cache.Add("a", 100);
        Assert.Equal((100L, 1), (cache.Used, cache.Count));
    }

    [Fact]
    public void Everything_matching_can_be_given_back_at_once()
    {
        var cache = new LruBudget<string>(1000);
        cache.Add("cover:1", 100);
        cache.Add("hero:1", 400);
        cache.Add("hero:2", 400);
        Assert.Equal(["hero:1", "hero:2"], cache.RemoveWhere(k => k.StartsWith("hero:")).Order());
        Assert.Equal(100, cache.Used);
    }
}

public class CoverTests
{
    [Fact]
    public void A_game_gets_the_same_cover_on_every_start()
    {
        Assert.Equal(CoverDesign.For("steam:570"), CoverDesign.For("steam:570"));
        Assert.Equal(CoverPainter.Paint(CoverDesign.For("steam:570"), 64, 96), CoverPainter.Paint(CoverDesign.For("steam:570"), 64, 96));
        // Fixed numbers, so a change to the hash would be noticed: it would repaint every user's library.
        Assert.Equal(0x811C9DC5u, CoverDesign.Hash(""));
        Assert.Equal(0xE40C292Cu, CoverDesign.Hash("a"));
    }

    [Fact]
    public void Different_games_look_different_and_use_every_motif()
    {
        var designs = Enumerable.Range(0, 240).Select(i => CoverDesign.For($"sim:{5000 + i}")).ToList();
        Assert.Equal(6, designs.Select(d => d.Motif).Distinct().Count());
        Assert.True(designs.Select(d => d.Palette).Distinct().Count() > 230);
        // No motif dominates.
        Assert.All(designs.GroupBy(d => d.Motif), g => Assert.InRange(g.Count(), 20, 70));
    }

    [Theory]
    [InlineData(CoverMotif.Rings)]
    [InlineData(CoverMotif.Bands)]
    [InlineData(CoverMotif.Dunes)]
    [InlineData(CoverMotif.Orbs)]
    [InlineData(CoverMotif.Horizon)]
    [InlineData(CoverMotif.Shards)]
    public void Every_motif_paints_an_opaque_image_with_real_contrast_that_stays_dark_enough_for_text(CoverMotif motif)
    {
        var design = CoverDesign.For("sim:5001") with { Motif = motif };
        var (w, h) = (120, 180);
        var pixels = CoverPainter.Paint(design, w, h);
        Assert.Equal(w * h * 4, pixels.Length);
        var lumas = new List<float>();
        for (var i = 0; i < pixels.Length; i += 4)
        {
            Assert.Equal(255, pixels[i + 3]);
            lumas.Add((0.2126f * pixels[i] + 0.7152f * pixels[i + 1] + 0.0722f * pixels[i + 2]) / 255);
        }
        Assert.True(lumas.Max() - lumas.Min() > 0.2f, $"flat image: {lumas.Min()} to {lumas.Max()}");
        // The title sits on the lower part of a cover, in white.
        var bottom = lumas.Skip(w * (h - h / 6)).Average();
        Assert.True(bottom < 0.35f, $"bottom strip luma {bottom}");
    }

    [Fact]
    public void The_same_design_paints_a_landscape_image_too()
    {
        var pixels = CoverPainter.Paint(CoverDesign.For("sim:5002"), 320, 180);
        Assert.Equal(320 * 180 * 4, pixels.Length);
    }

    [Fact]
    public void Colors_convert_from_hue()
    {
        Assert.Equal(new Rgb(1, 0, 0), Rgb.FromHsl(0, 1, 0.5f));
        Assert.Equal(new Rgb(0, 1, 0), Rgb.FromHsl(120, 1, 0.5f));
        Assert.Equal(Rgb.FromHsl(-120, 1, 0.5f), Rgb.FromHsl(240, 1, 0.5f));
        Assert.Equal(new Rgb(0.5f, 0.5f, 0.5f), Rgb.FromHsl(77, 0, 0.5f));
    }
}

public class SoundSynthTests
{
    public static TheoryData<UiSound> Sounds => [.. Enum.GetValues<UiSound>()];

    [Theory]
    [MemberData(nameof(Sounds))]
    public void Every_sound_is_audible_never_clips_and_ends_in_silence(UiSound sound)
    {
        var samples = SoundSynth.Render(sound);
        Assert.InRange(samples.Length, SoundSynth.SampleRate / 25, SoundSynth.SampleRate);
        var peak = samples.Max(s => Math.Abs((int)s));
        Assert.InRange(peak, 1500, 30000);
        Assert.InRange(Math.Abs((int)samples[^1]), 0, 200);
        Assert.InRange(Math.Abs((int)samples[0]), 0, 2500);
    }

    [Fact]
    public void The_move_sound_is_the_quietest_and_shortest()
    {
        double Energy(UiSound s) => SoundSynth.Render(s).Sum(x => (double)x * x);
        Assert.All(Enum.GetValues<UiSound>().Where(s => s != UiSound.Move), s => Assert.True(Energy(UiSound.Move) < Energy(s), s.ToString()));
    }
}

public class UiSettingsTests
{
    [Fact]
    public void Missing_or_broken_settings_give_the_defaults()
    {
        Assert.Equal(new UiSettings(), UiSettings.Parse("not json"));
        Assert.Equal(new UiSettings(), UiSettings.Parse("[1,2]"));
        Assert.Equal(new UiSettings(), UiSettings.Load(Path.Combine(Path.GetTempPath(), "no-such-folder", "ui.json")));
        Assert.Equal(new UiSettings(), UiSettings.Parse("""{ "textScale": "big", "haptics": 3 }"""));
    }

    [Fact]
    public void Values_are_read_and_pulled_into_their_range()
    {
        var settings = UiSettings.Parse("""{ "reducedMotion": true, "textScale": 9, "uiVolume": -2, "haptics": false, "scale": "1.25", /* note */ }""");
        Assert.Equal(new UiSettings { ReducedMotion = true, TextScale = 1.6f, UiVolume = 0, Haptics = false, Scale = "1.25" }, settings);
    }

    [Theory]
    [InlineData(1080, 96, "auto", 1f)]    // a monitor that reports the default density
    [InlineData(2160, 163, "auto", 1f)]   // 27-inch 4K
    [InlineData(1440, 110, "auto", 1f)]   // ultrawide
    [InlineData(800, 215, "auto", 1.3f)]  // 7-inch handheld
    [InlineData(1080, 315, "auto", 1.3f)] // 7-inch handheld, 1080p
    [InlineData(1080, 0, "auto", 1f)]
    [InlineData(800, 215, "1", 1f)]
    [InlineData(1080, 96, "5", 2f)]
    public void Handheld_screens_get_a_larger_layout(int height, int dpi, string scale, float expected) =>
        Assert.Equal(expected, LayoutScale.For(height, dpi, new() { Scale = scale }));
}

public class StageMachineTests
{
    [Fact]
    public void It_follows_a_whole_session()
    {
        var stage = new StageMachine();
        Assert.Equal(Stage.Starting, stage.Apply("desktop", null).To);
        Assert.Equal(Stage.Starting, stage.Apply("entering", null).To);
        Assert.Equal(Stage.Home, stage.Apply("home", null).To);
        var launch = stage.Apply("launching", "steam:1");
        Assert.Equal((Stage.Home, Stage.Launching, "steam:1"), (launch.From, launch.To, launch.GameId));
        Assert.Equal(Stage.InGame, stage.Apply("inGame", "steam:1").To);
        Assert.Equal(Stage.QuickMenu, stage.Apply("overlay", "steam:1").To);
        Assert.Equal(Stage.InGame, stage.Apply("inGame", "steam:1").To);
        // The game is gone and the Host no longer names it. The way back still knows which cover to return to.
        var back = stage.Apply("home", null);
        Assert.True(back.ReturnedHome);
        Assert.Equal("steam:1", back.GameId);
        Assert.Equal(Stage.Leaving, stage.Apply("exiting", null).To);
        Assert.Equal(Stage.Leaving, stage.Apply("desktop", null).To);
    }

    [Fact]
    public void A_repeated_or_unknown_state_changes_nothing()
    {
        var stage = new StageMachine();
        stage.Apply("home", null);
        Assert.False(stage.Apply("home", null).Changed);
        Assert.False(stage.Apply("something-new", null).Changed);
        Assert.False(stage.Apply("home", null).ReturnedHome);
    }

    [Fact]
    public void A_launch_that_fails_returns_home_like_a_game_that_ended()
    {
        var stage = new StageMachine();
        stage.Apply("home", null);
        stage.Apply("launching", "steam:2");
        Assert.True(stage.Apply("home", null).ReturnedHome);
    }
}
