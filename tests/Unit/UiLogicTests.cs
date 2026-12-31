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

    [Fact]
    public void Settings_come_back_from_their_file_as_they_were_saved()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"ui-{Guid.NewGuid():N}");
        var path = Path.Combine(folder, "ui.json");
        try
        {
            var settings = new UiSettings { ReducedMotion = true, TextScale = 1.3f, UiVolume = 0.25f, Haptics = false, Scale = "1.15", Buttons = "accept:1,cancel:0", SetupDone = true, DemoSetupDone = true };
            Assert.True(settings.Save(path));
            Assert.Equal(settings, UiSettings.Load(path));
            Assert.False(File.Exists(path + ".new"));
            Assert.True(new UiSettings().Save(path));
            Assert.Equal(new UiSettings(), UiSettings.Load(path));
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public void Buttons_in_the_file_that_make_no_sense_are_dropped()
    {
        Assert.Equal("", UiSettings.Parse("""{ "buttons": { "accept": 12, "fly": 3, "cancel": "one" } }""").Buttons);
        Assert.Equal("menu:4", UiSettings.Parse("""{ "buttons": { "menu": 4 } }""").Buttons);
        Assert.Equal("", UiSettings.Parse("""{ "buttons": [1, 2] }""").Buttons);
        Assert.True(UiSettings.Parse("""{ "setupDone": true }""").SetupDone);
        // The demo keeps its own note, which says nothing about the real first start.
        Assert.True(UiSettings.Parse("""{ "demoSetupDone": true }""") is { DemoSetupDone: true, SetupDone: false });
    }

    [Fact]
    public void A_file_that_cannot_be_written_is_reported_and_nothing_breaks()
    {
        var file = Path.GetTempFileName();
        try { Assert.False(new UiSettings().Save(Path.Combine(file, "below-a-file", "ui.json"))); }
        finally { File.Delete(file); }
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

public class ShelfAnchorTests
{
    private static readonly ShelfMetrics Metrics = new();
    private const float View = 1920, Margin = 84;

    private static (float Left, float Right) Ends(ShelfModel shelf)
    {
        var anchor = shelf.AnchorX(View, Margin);
        float Half(int index) => Metrics.CardWidth * shelf.ScaleOf(index) / 2;
        return (anchor + shelf.OffsetOf(0) - Half(0), anchor + shelf.OffsetOf(shelf.Count - 1) + Half(shelf.Count - 1));
    }

    [Fact]
    public void At_the_start_the_row_begins_at_the_left_margin()
    {
        var shelf = new ShelfModel(20, Metrics);
        Assert.Equal(Margin, Ends(shelf).Left, 0.01f);
        shelf.Move(1);
        Assert.Equal(Margin, Ends(shelf).Left, 0.01f);
    }

    [Fact]
    public void In_the_middle_the_focused_card_is_in_the_middle_of_the_screen()
    {
        var shelf = new ShelfModel(20, Metrics);
        shelf.FocusOn(10);
        Assert.Equal(View / 2, shelf.AnchorX(View, Margin), 0.01f);
    }

    [Fact]
    public void At_the_end_the_row_stops_at_the_right_margin()
    {
        var shelf = new ShelfModel(20, Metrics);
        shelf.FocusOn(19);
        Assert.Equal(View - Margin, Ends(shelf).Right, 0.01f);
        shelf.FocusOn(18);
        Assert.Equal(View - Margin, Ends(shelf).Right, 0.01f);
    }

    [Fact]
    public void The_row_never_leaves_a_gap_at_either_end_wherever_the_focus_is()
    {
        var shelf = new ShelfModel(20, Metrics);
        for (var i = 0; i < 20; i++)
        {
            shelf.FocusOn(i);
            var (left, right) = Ends(shelf);
            Assert.True(left <= Margin + 0.01f, $"gap on the left with focus {i}");
            Assert.True(right >= View - Margin - 0.01f, $"gap on the right with focus {i}");
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void A_row_that_fits_on_the_screen_starts_at_the_left(int count)
    {
        var shelf = new ShelfModel(count, Metrics);
        for (var i = 0; i < count; i++)
        {
            shelf.FocusOn(i);
            Assert.Equal(Margin, Ends(shelf).Left, 0.01f);
        }
    }

    [Fact]
    public void An_empty_row_has_its_anchor_in_the_middle() =>
        Assert.Equal(View / 2, new ShelfModel(0, Metrics).AnchorX(View, Margin));
}

public class HomeRowTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    private static HomeGame Game(string id, string title, bool installed = true, int minutes = 0, double? daysAgo = null) =>
        new(id, title, installed, minutes, daysAgo is { } days ? Now.AddDays(-days) : null);

    [Fact]
    public void Recently_played_games_come_first_then_the_rest_by_name()
    {
        var row = HomeRow.Pick(
        [
            Game("a", "Zebra"), Game("b", "apple"), Game("c", "Old", daysAgo: 30), Game("d", "New", daysAgo: 1),
            Game("e", "Not here", installed: false, daysAgo: 0.1),
        ], 10);
        Assert.Equal(["d", "c", "b", "a"], row.Select(g => g.Id));
    }

    [Fact]
    public void The_row_is_cut_at_the_asked_length_and_keeps_its_order_between_starts()
    {
        var library = Enumerable.Range(0, 50).Select(i => Game($"g{i:00}", "Same title")).ToList();
        var first = HomeRow.Pick(library, 20);
        library.Reverse();
        Assert.Equal(20, first.Count);
        Assert.Equal(first.Select(g => g.Id), HomeRow.Pick(library, 20).Select(g => g.Id));
    }

    [Theory]
    [InlineData(0, null, "Not played yet")]
    [InlineData(45, null, "45 min played")]
    [InlineData(90, null, "1.5 h played")]
    [InlineData(6000, null, "100 h played")]
    [InlineData(0, 0.01, "Last played just now")]
    [InlineData(0, 0.5, "Last played today")]
    [InlineData(0, 1.5, "Last played yesterday")]
    [InlineData(0, 5.0, "Last played 5 days ago")]
    [InlineData(0, 21.0, "Last played 3 weeks ago")]
    [InlineData(0, 90.0, "Last played 3 months ago")]
    [InlineData(0, 800.0, "Last played 2 years ago")]
    [InlineData(120, 3.0, "2 h played  ·  Last played 3 days ago")]
    public void The_line_under_the_title_says_how_long_and_when(int minutes, double? daysAgo, string expected) =>
        Assert.Equal(expected, HomeRow.Describe(Game("x", "X", minutes: minutes, daysAgo: daysAgo), Now));

    [Fact]
    public void A_clock_that_went_backwards_does_not_produce_nonsense() =>
        Assert.Equal("Last played today", HomeRow.Describe(Game("x", "X", daysAgo: -2), Now));
}

public class FrameStatsTests
{
    [Fact]
    public void Frames_on_time_are_not_missed_even_with_timer_jitter()
    {
        var stats = new FrameStats(60);
        for (var i = 0; i < 600; i++) stats.Add(1 / 60.0 + (i % 2 == 0 ? 0.004 : -0.004), 0.2);
        Assert.Equal(600, stats.Frames);
        Assert.Equal(0, stats.Missed);
    }

    [Fact]
    public void A_long_frame_counts_every_refresh_that_went_by_without_a_picture()
    {
        var stats = new FrameStats(60);
        stats.Add(1 / 60.0, 0.2);
        stats.Add(2 / 60.0, 12);
        stats.Add(5 / 60.0, 70);
        Assert.Equal(1 + 4, stats.Missed);
        Assert.Equal(70, stats.WorstWorkMs);
        Assert.Equal(5000 / 60.0, stats.WorstFrameMs, 3);
    }

    [Fact]
    public void A_faster_screen_is_held_to_its_own_interval()
    {
        var stats = new FrameStats(144);
        stats.Add(1 / 60.0, 0.2);
        Assert.Equal(1, stats.Missed);
    }

    [Fact]
    public void The_summary_reads_the_same_in_every_language_setting()
    {
        var stats = new FrameStats(60);
        stats.Add(1 / 60.0, 1.5);
        stats.Reset();
        stats.Add(1 / 60.0, 0.25);
        Assert.Equal("1 frames, 0 missed, worst frame 16.7 ms, own work worst 0.25 ms, average 0.250 ms", stats.ToString());
    }
}

public class UiEnvironmentTests
{
    [Fact]
    public void The_product_name_comes_from_the_programs_own_name()
    {
        // Core carries the product name the same way the UI's assembly does. An assembly without it gives its own name.
        Assert.Equal(App.Core.AppInfo.Name, UiEnvironment.ProductOf(typeof(App.Core.AppInfo).Assembly));
        Assert.Equal("App.Tests.Unit", UiEnvironment.ProductOf(typeof(UiEnvironmentTests).Assembly));
        Assert.Equal(App.Core.AppInfo.PipeName(), UiEnvironment.DefaultPipe(App.Core.AppInfo.Name));
    }

    [Fact]
    public void The_few_places_godot_makes_us_repeat_the_product_name_agree_with_the_one_place_it_is_set()
    {
        var folder = AppContext.BaseDirectory;
        while (folder is not null && !File.Exists(Path.Combine(folder, "Directory.Build.props"))) folder = Path.GetDirectoryName(folder);
        Assert.NotNull(folder);
        var project = File.ReadAllText(Path.Combine(folder, "src", "Ui", "project.godot"));
        Assert.Contains($"config/name=\"{App.Core.AppInfo.Name}\"", project);
        Assert.Contains($"config/custom_user_dir_name=\"{App.Core.AppInfo.Name}/ui\"", project);
    }

    [Fact]
    public void An_option_needs_a_value_and_another_option_is_not_one()
    {
        string[] args = ["--pipe", "P", "--windowed", "--shots", "/tmp/x", "--data"];
        Assert.Equal("P", UiEnvironment.Option(args, "--pipe"));
        Assert.Equal("/tmp/x", UiEnvironment.Option(args, "--shots"));
        Assert.Null(UiEnvironment.Option(args, "--windowed"));
        Assert.Null(UiEnvironment.Option(args, "--data"));
        Assert.Null(UiEnvironment.Option(args, "--missing"));
    }
}

public class UiRestartPolicyTests
{
    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }

    private readonly Clock _time = new();

    [Fact]
    public void Each_restart_waits_longer_up_to_a_limit_and_then_it_gives_up()
    {
        var policy = new App.Core.Session.UiRestartPolicy(_time, limit: 7);
        var waits = Enumerable.Range(0, 7).Select(_ => policy.AfterEnd()?.TotalMilliseconds).ToList();
        Assert.Equal([250, 500, 1000, 2000, 4000, 4000, null], waits);
    }

    [Fact]
    public void By_default_the_fifth_end_within_a_minute_is_the_last()
    {
        var policy = new App.Core.Session.UiRestartPolicy(_time);
        for (var i = 0; i < 4; i++)
        {
            Assert.NotNull(policy.AfterEnd());
            _time.Advance(TimeSpan.FromSeconds(5));
        }
        Assert.Null(policy.AfterEnd());
    }

    [Fact]
    public void A_ui_that_fails_now_and_then_is_restarted_every_time()
    {
        var policy = new App.Core.Session.UiRestartPolicy(_time);
        for (var i = 0; i < 50; i++)
        {
            Assert.Equal(TimeSpan.FromMilliseconds(250), policy.AfterEnd());
            _time.Advance(TimeSpan.FromMinutes(2));
            Assert.Equal(0, policy.Recent);
        }
    }
}

public class PadRelayTests
{
    private static readonly RelayedPad Combo = new(0x30, 0, 0, 0, 0);

    [Fact]
    public void Nothing_is_sent_while_every_controller_is_at_rest()
    {
        var policy = new PadRelayPolicy();
        for (var t = 0; t < 5000; t += 16) Assert.Null(policy.Next(new(0, 0.05f, -0.08f, 0, 0), t));
    }

    [Fact]
    public void A_held_button_is_sent_at_once_then_every_tenth_of_a_second_and_once_more_when_let_go()
    {
        var policy = new PadRelayPolicy();
        var sent = new List<(int At, int Buttons)>();
        for (var t = 0; t <= 1000; t += 10)
            if (policy.Next(t < 500 ? Combo : default, t) is { } pad) sent.Add((t, pad.Buttons));
        Assert.Equal([(0, 0x30), (100, 0x30), (200, 0x30), (300, 0x30), (400, 0x30), (500, 0)], sent);
    }

    [Fact]
    public void Every_change_is_sent_without_waiting()
    {
        var policy = new PadRelayPolicy();
        Assert.NotNull(policy.Next(Combo, 0));
        Assert.Null(policy.Next(Combo, 10));
        Assert.Equal(0x1030, policy.Next(Combo with { Buttons = 0x1030 }, 20)!.Value.Buttons);
        Assert.Equal(0.5f, policy.Next(new(0x1030, 0.5f, 0, 0, 0), 30)!.Value.LeftX);
        // A stick that trembles in place is not a change.
        Assert.Null(policy.Next(new(0x1030, 0.51f, 0, 0, 0), 40));
    }

    [Fact]
    public void Several_controllers_act_as_one()
    {
        var both = new RelayedPad(0x10, 0.8f, 0, 0, 0).With(new(0x20, 0.8f, -0.3f, 0, 0));
        Assert.Equal((0x30, 1f, -0.3f), (both.Buttons, both.LeftX, both.LeftY));
        Assert.True(new RelayedPad(0, 0.1f, 0.1f, 0, 0).AtRest);
        Assert.False(new RelayedPad(0, 0.2f, 0, 0, 0).AtRest);
    }
}

public class HomeRowStateTests
{
    private static HomeGame Game(string state, double? progress = null) => new("steam:730", "CS2", true, 90, null, state, progress, "steam");

    [Theory]
    [InlineData("ready", null, true, null)]
    [InlineData("updateWaiting", null, true, "An update is waiting. It installs before the game starts.")]
    [InlineData("needsRepair", null, true, "Some files are missing. The store repairs them before the game starts.")]
    [InlineData("working", 0.426, false, "Downloading  ·  about 43 %")]
    [InlineData("working", null, false, "Downloading")]
    [InlineData("paused", 1.7, false, "Download paused  ·  about 100 %")]
    [InlineData("uninstalling", null, false, "Being removed")]
    public void A_game_says_what_its_store_is_doing_and_whether_it_can_start(string state, double? progress, bool canStart, string? status)
    {
        var game = Game(state, progress);
        Assert.Equal((canStart, status), (HomeRow.CanStart(game), HomeRow.Status(game)));
        if (status is not null) Assert.Equal(status, HomeRow.Describe(game, DateTimeOffset.UnixEpoch));
        else Assert.Equal("1.5 h played", HomeRow.Describe(game, DateTimeOffset.UnixEpoch));
    }

    [Fact]
    public void A_download_that_moves_on_is_the_same_row()
    {
        HomeGame[] before = [Game("working", 0.40), new("steam:620", "Portal 2", true, 0, null)];
        HomeGame[] after = [Game("working", 0.45), new("steam:620", "Portal 2", true, 0, null)];
        Assert.True(HomeRow.SameGames(before, after));
        Assert.False(before.SequenceEqual(after));
        Assert.False(HomeRow.SameGames(before, [after[1], after[0]]));
        Assert.False(HomeRow.SameGames(before, [after[0]]));
    }
}

public class EmptyHomeTests
{
    [Theory]
    [InlineData(true, false, "No game is installed on this PC yet. Install one with Steam or another store and it shows up here by itself. Any other program can be added under Settings, Stores and accounts.")]
    [InlineData(false, false, "No games were found on this PC. Games installed with Steam, GOG, Epic, the Xbox app, EA, Ubisoft Connect or Battle.net show up here by themselves. Any other program can be added under Settings, Stores and accounts.")]
    [InlineData(null, false, "No games were found.")]
    public void An_empty_home_says_why(bool? steam, bool demo, string expected) => Assert.Equal(expected, HomeRow.WhyEmpty(steam, demo));

    [Fact]
    public void And_offers_the_demo_where_there_is_one() => Assert.EndsWith("Nothing real is started in it.", HomeRow.WhyEmpty(false, true));
}

/// <summary>From a real PC, version 1.0.0: Steam ran in the background and turned controller buttons into keys. Select arrived as Tab and opened the menu.</summary>
public class PadEchoTests
{
    [Fact]
    public void A_key_that_arrives_with_a_controller_button_is_its_echo_and_a_key_alone_is_a_key()
    {
        var echo = new PadEcho();
        Assert.False(echo.Covers(0));
        echo.Button(device: 0, button: 4, pressed: true, now: 10);
        // While the button is down, however long, and a moment after it went up.
        Assert.True(echo.Covers(10));
        Assert.True(echo.Covers(25));
        echo.Button(0, 4, pressed: false, now: 25);
        Assert.True(echo.Covers(25 + PadEcho.Quiet - 0.01));
        Assert.False(echo.Covers(25 + PadEcho.Quiet + 0.01));
    }

    [Fact]
    public void Two_buttons_and_two_controllers_are_kept_apart()
    {
        var echo = new PadEcho();
        echo.Button(0, 0, true, 1);
        echo.Button(1, 0, true, 1);
        echo.Button(0, 0, false, 2);
        Assert.True(echo.Covers(10));
        echo.Button(1, 0, false, 3);
        Assert.False(echo.Covers(10));
    }

    [Fact]
    public void A_controller_that_was_unplugged_with_a_button_down_does_not_silence_the_keyboard_for_good()
    {
        var echo = new PadEcho();
        echo.Button(2, 6, true, 1);
        echo.Gone(2);
        Assert.False(echo.Covers(5));
    }
}

public class AtmosphereTests
{
    [Fact]
    public void Settings_from_before_get_the_defaults_and_nonsense_in_the_file_is_not_believed()
    {
        var old = UiSettings.Parse("""{ "textScale": 1.15 }""");
        Assert.Equal(("glow", "game", "normal", "drift", 0.4f, "soft"), (old.Backdrop, old.Colors, old.BackdropLevel, old.Ambience, old.AmbienceVolume, old.SoundSet));
        var odd = UiSettings.Parse("""{ "backdrop": "lava", "colors": 7, "backdropLevel": "loud", "ambience": "whales", "ambienceVolume": 9, "soundSet": "" }""");
        Assert.Equal(("glow", "game", "normal", "drift", 1f, "soft"), (odd.Backdrop, odd.Colors, odd.BackdropLevel, odd.Ambience, odd.AmbienceVolume, odd.SoundSet));
        var chosen = new UiSettings { Backdrop = "grid", Colors = "ember", BackdropLevel = "vivid", Ambience = "off", AmbienceVolume = 0.8f, SoundSet = "retro" };
        Assert.Equal(chosen, UiSettings.Parse(chosen.ToJson()));
    }

    [Fact]
    public void Every_choice_has_a_label_and_a_step_through_a_row_comes_round()
    {
        foreach (var choices in new[] { Atmosphere.Backdrops, Atmosphere.Colors, Atmosphere.Levels, Atmosphere.Ambiences, Atmosphere.SoundSets })
        {
            var at = choices[0].Id;
            var seen = new HashSet<string>();
            for (var i = 0; i < choices.Count; i++) { Assert.True(seen.Add(at)); Assert.NotEmpty(Atmosphere.Label(choices, at)); at = Atmosphere.Next(choices, at); }
            Assert.Equal(choices[0].Id, at);
        }
        // What this PC cannot offer is stepped over, and a choice that is not offered any more is left by the next press.
        Assert.Equal("glow", Atmosphere.Next(Atmosphere.Backdrops, "grid", id => id != Atmosphere.Pictures));
        Assert.Equal("glow", Atmosphere.Next(Atmosphere.Backdrops, Atmosphere.Pictures, id => id != Atmosphere.Pictures));
        Assert.Equal(6, Atmosphere.StyleOf(Atmosphere.Pictures));
        Assert.Equal(0, Atmosphere.StyleOf("lava"));
    }

    [Fact]
    public void A_theme_is_as_dark_behind_the_text_as_a_game_s_own_colors()
    {
        Assert.Null(Atmosphere.Theme(Atmosphere.GameColors));
        foreach (var (id, _) in Atmosphere.Colors.Skip(1))
        {
            var theme = Atmosphere.Theme(id);
            Assert.NotNull(theme);
            Assert.True(Palette.ToHsl(theme.Value.Deep).L < 0.10f, id);
            Assert.True(Palette.ToHsl(theme.Value.Primary).L < 0.45f, id);
            Assert.True(Palette.ToHsl(theme.Value.Accent).L > 0.6f, id);
        }
        Assert.True(Atmosphere.Strength("calm") < Atmosphere.Strength("normal") && Atmosphere.Strength("normal") < Atmosphere.Strength("vivid"));
    }

    [Theory]
    [InlineData(Stage.Starting, false, true)]
    [InlineData(Stage.Home, false, true)]
    [InlineData(Stage.Home, true, false)]
    [InlineData(Stage.Launching, false, false)]
    [InlineData(Stage.InGame, false, false)]
    [InlineData(Stage.QuickMenu, false, false)]
    [InlineData(Stage.Leaving, false, false)]
    public void The_ambient_sound_is_only_wanted_while_no_game_starts_or_runs(Stage stage, bool launching, bool wanted) =>
        Assert.Equal(wanted, Atmosphere.AmbienceWanted(stage, launching));

    [Theory]
    [InlineData("drift")]
    [InlineData("deep")]
    [InlineData("tide")]
    [InlineData("rain")]
    public void An_ambient_loop_is_stereo_fills_its_level_and_meets_its_own_start_without_a_step(string kind)
    {
        var samples = AmbienceSynth.Render(kind);
        Assert.Equal((int)(AmbienceSynth.Seconds * AmbienceSynth.SampleRate) * 2, samples.Length);
        var peak = samples.Max(s => Math.Abs((int)s));
        Assert.InRange(peak, short.MaxValue * 0.55, short.MaxValue * 0.65);
        // The step from the last sample to the first is no larger than the largest step anywhere inside the loop.
        for (var channel = 0; channel < 2; channel++)
        {
            var inside = 0;
            for (var i = channel + 2; i < samples.Length; i += 2) inside = Math.Max(inside, Math.Abs(samples[i] - samples[i - 2]));
            var seam = Math.Abs(samples[channel] - samples[samples.Length - 2 + channel]);
            Assert.True(seam <= inside, $"{kind}, channel {channel}: seam {seam}, inside {inside}");
            // And nothing stands still: neither channel is silent or a constant.
            Assert.True(inside > 20);
        }
        // The two channels are not the same signal, or it would sit in the middle of the room.
        Assert.Contains(Enumerable.Range(0, samples.Length / 2), i => Math.Abs(samples[i * 2] - samples[i * 2 + 1]) > 200);
        Assert.Empty(AmbienceSynth.Render("whales"));
        Assert.False(AmbienceSynth.Has(Atmosphere.Music));
    }

    [Theory]
    [InlineData("soft")]
    [InlineData("glass")]
    [InlineData("retro")]
    public void Every_sound_of_every_style_is_short_starts_and_ends_in_silence_and_never_clips(string set)
    {
        foreach (var sound in Enum.GetValues<UiSound>())
        {
            var samples = SoundSynth.Render(sound, set);
            Assert.InRange(samples.Length, SoundSynth.SampleRate / 50, SoundSynth.SampleRate * 3 / 2);
            Assert.True(Math.Abs((int)samples[0]) < 600 && Math.Abs((int)samples[^1]) < 600, $"{set} {sound}");
            var peak = samples.Max(s => Math.Abs((int)s));
            Assert.InRange(peak, 1500, short.MaxValue * 0.9);
        }
        Assert.Equal(SoundSynth.Render(UiSound.Move), SoundSynth.Render(UiSound.Move, "nothing known"));
        Assert.NotEqual(SoundSynth.Render(UiSound.Move, "soft"), SoundSynth.Render(UiSound.Move, set == "soft" ? "glass" : set));
    }

    [Fact]
    public void Pictures_take_turns_and_one_alone_stays()
    {
        var show = new PictureShow(secondsEach: 10);
        Assert.False(show.Step(100, 0));
        Assert.False(show.Step(100, 1));
        Assert.Equal(0, show.Index);
        Assert.False(show.Step(9, 3));
        Assert.True(show.Step(2, 3));
        Assert.Equal(1, show.Index);
        for (var i = 0; i < 2; i++) Assert.True(show.Step(11, 3));
        Assert.Equal(0, show.Index);
        // Files were taken away while a later one showed.
        show.Step(11, 3); show.Step(11, 3);
        Assert.Equal(2, show.Index);
        Assert.True(show.Step(0.1, 2));
        Assert.Equal(0, show.Index);
    }

    [Fact]
    public void Music_plays_every_piece_once_before_any_again_and_never_the_same_twice_in_a_row()
    {
        var shuffle = new Shuffle(42);
        Assert.Equal(-1, shuffle.Next(0));
        var last = -1;
        for (var round = 0; round < 20; round++)
        {
            var heard = Enumerable.Range(0, 5).Select(_ => shuffle.Next(5)).ToList();
            Assert.Equal([0, 1, 2, 3, 4], heard.Order());
            Assert.NotEqual(last, heard[0]);
            last = heard[^1];
        }
        Assert.Equal(0, new Shuffle(1).Next(1));
    }

    [Fact]
    public void The_user_s_files_are_found_by_kind_in_folders_that_are_made_for_them()
    {
        var data = Path.Combine(Path.GetTempPath(), "media-" + Guid.NewGuid().ToString("N"));
        try
        {
            var none = MediaFiles.Scan(data);
            Assert.Empty(none.Pictures);
            Assert.True(Directory.Exists(Path.Combine(data, MediaFiles.PictureFolder)) && Directory.Exists(Path.Combine(data, MediaFiles.MusicFolder)));
            foreach (var name in new[] { "b.JPG", "a.png", "notes.txt", "c.webp" }) File.WriteAllText(Path.Combine(data, MediaFiles.PictureFolder, name), "");
            foreach (var name in new[] { "one.ogg", "two.mp3", "three.wav", "cover.png", "four.flac" }) File.WriteAllText(Path.Combine(data, MediaFiles.MusicFolder, name), "");
            var found = MediaFiles.Scan(data);
            Assert.Equal(["a.png", "b.JPG", "c.webp"], found.Pictures.Select(Path.GetFileName));
            Assert.Equal(["one.ogg", "three.wav", "two.mp3"], found.Music.Select(Path.GetFileName));
        }
        finally { Directory.Delete(data, recursive: true); }
    }

    [Fact]
    public void The_look_has_its_own_group_of_settings_that_act_through_the_same_rows()
    {
        SettingsState State(UiSettings ui, int pictures = 0, int music = 0) =>
            new(ui, null, [], null, "1.0.0", null, false, true, "GameBase", Pictures: pictures, Music: music, DataFolder: Path.Combine("data", "GameBase"));
        SettingItem Item(SettingsState state, string id) => SettingsModel.Build(state).SelectMany(g => g.Items).First(i => i.Id == id);
        var ui = new UiSettings();
        var groups = SettingsModel.Build(State(ui));
        Assert.Equal(["display", "look"], groups.Take(2).Select(g => g.Id));
        Assert.Equal(["ui.backdrop", "ui.colors", "ui.backdropLevel", "media.pictures", "ui.ambience", "ui.ambienceVolume", "media.music", "ui.soundSet"], groups[1].Items.Select(i => i.Id));

        // Without files of one's own neither round offers them, and the rows say where files go.
        ui = ui with { Backdrop = "grid", Ambience = "rain" };
        Assert.Equal("glow", SettingsModel.Apply(ui, Item(State(ui), "ui.backdrop"))!.Backdrop);
        Assert.Equal("off", SettingsModel.Apply(ui, Item(State(ui), "ui.ambience"))!.Ambience);
        Assert.Equal("pictures", SettingsModel.Apply(ui, Item(State(ui, pictures: 2), "ui.backdrop"))!.Backdrop);
        Assert.Equal("music", SettingsModel.Apply(ui, Item(State(ui, music: 1), "ui.ambience"))!.Ambience);
        Assert.Contains(Path.Combine("data", "GameBase", "backgrounds"), Item(State(ui), "media.pictures").About);
        Assert.Contains(Path.Combine("data", "GameBase", "music"), Item(State(ui), "media.music").About);
        Assert.Equal(("None found", "2 pictures", "1 piece"), (Item(State(ui), "media.pictures").Value, Item(State(ui, pictures: 2), "media.pictures").Value, Item(State(ui, music: 1), "media.music").Value));
        Assert.Equal("Your pictures (none found)", Item(State(ui with { Backdrop = "pictures" }), "ui.backdrop").Value);

        Assert.Equal("midnight", SettingsModel.Apply(ui, Item(State(ui), "ui.colors"))!.Colors);
        Assert.Equal("vivid", SettingsModel.Apply(ui, Item(State(ui), "ui.backdropLevel"))!.BackdropLevel);
        Assert.Equal("glass", SettingsModel.Apply(ui, Item(State(ui), "ui.soundSet"))!.SoundSet);
        Assert.Equal(0.6f, SettingsModel.Apply(ui, Item(State(ui), "ui.ambienceVolume"))!.AmbienceVolume);
        // The volume row turns a switched-off sound on, since that is what pressing it asks for.
        var off = ui with { Ambience = "off" };
        Assert.Equal("Off", Item(State(off), "ui.ambienceVolume").Value);
        Assert.Equal("drift", SettingsModel.Apply(off, Item(State(off), "ui.ambienceVolume"))!.Ambience);
    }
}

public class OrganicTests
{
    [Fact]
    public void The_focused_card_breathes_only_once_the_focus_has_rested_and_never_beyond_its_range()
    {
        for (var t = 0f; t < 20; t += 0.05f)
        {
            Assert.Equal(0, Organic.Breath(t, rested: 0.5f));
            Assert.InRange(Organic.Breath(t, rested: 10), -1f, 1f);
            Assert.True(Math.Abs(Organic.Breath(t, rested: 1.5f)) <= Math.Abs(Organic.Breath(t, rested: 10)) + 1e-5f);
        }
        // A whole breath comes back to where it began, and in between it goes both ways.
        Assert.Equal(Organic.Breath(1.3f, 10), Organic.Breath(1.3f + Organic.BreathSeconds, 10), 3);
        var breaths = Enumerable.Range(0, 100).Select(i => Organic.Breath(i * Organic.BreathSeconds / 100, 10)).ToList();
        Assert.True(breaths.Max() > 0.95f && breaths.Min() < -0.95f);
    }

    [Fact]
    public void A_card_leans_into_its_movement_a_little_and_stands_straight_at_rest()
    {
        Assert.Equal(0, Organic.Lean(0));
        Assert.True(Organic.Lean(800) > 0 && Organic.Lean(-800) < 0);
        Assert.Equal(Organic.Lean(800), -Organic.Lean(-800), 5);
        Assert.True(Organic.Lean(800) < Organic.Lean(3000));
        // However fast: under two degrees.
        Assert.InRange(Organic.Lean(1e6f), 0.02f, 0.035f);
    }

    [Fact]
    public void Cards_further_from_the_focus_follow_later_but_all_arrive_without_swinging_on()
    {
        var focus = SpringTuning.Snappy;
        Assert.Equal(focus, Organic.Follow(focus, 0));
        Assert.Equal(Organic.Follow(focus, 3), Organic.Follow(focus, -3));
        for (var distance = 1; distance <= 6; distance++) Assert.True(Organic.Follow(focus, distance).Frequency < Organic.Follow(focus, distance - 1).Frequency);
        Assert.Equal(Organic.Follow(focus, 6), Organic.Follow(focus, 40));
        // The slowest of them is settled within a second, with less than a twentieth of the way as overshoot.
        var spring = new Spring(0);
        var peak = 0f;
        for (var t = 0f; t < 1; t += 1 / 120f) peak = MathF.Max(peak, spring.Step(100, 1 / 120f, Organic.Follow(focus, 6)));
        Assert.InRange(peak, 99f, 105f);
        Assert.True(spring.IsSettled(100, 0.5f));
    }

    [Fact]
    public void Resting_cards_float_by_a_hair_each_in_its_own_time()
    {
        Assert.Equal(0, Organic.Float(3, 2, rested: 1));
        for (var t = 0f; t < 30; t += 0.1f) Assert.InRange(Organic.Float(t, 4, rested: 60), -2.3f, 2.3f);
        Assert.NotEqual(Organic.Float(3, 2, 60), Organic.Float(3, 3, 60));
    }

    [Fact]
    public void The_light_passes_over_a_card_once_and_is_gone()
    {
        Assert.Equal(-1, Organic.Sheen(0));
        Assert.Equal(-1, Organic.Sheen(5));
        var last = -0.001f;
        for (var t = 0.13f; t < 0.86f; t += 0.01f)
        {
            var at = Organic.Sheen(t);
            Assert.InRange(at, 0f, 1f);
            Assert.True(at > last);
            last = at;
        }
    }

    [Fact]
    public void A_list_s_text_is_pulled_only_by_a_highlight_that_is_on_it_or_passing()
    {
        Assert.Equal(1, Organic.Pull(0));
        Assert.Equal(0, Organic.Pull(1));
        Assert.Equal(0, Organic.Pull(-3.2f));
        Assert.Equal(Organic.Pull(0.3f), Organic.Pull(-0.3f));
        Assert.True(Organic.Pull(0.2f) > Organic.Pull(0.6f));
    }
}
