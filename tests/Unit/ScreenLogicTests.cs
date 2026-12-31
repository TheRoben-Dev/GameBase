using App.Ui.Logic;

namespace App.Tests.Unit;

public class SectionBarTests
{
    [Fact]
    public void Sections_are_walked_in_order_and_end_at_both_ends()
    {
        var bar = new SectionBar();
        bar.Offer(friends: true, downloads: true);
        Assert.Equal([Section.Home, Section.Library, Section.Friends, Section.Downloads, Section.Settings], bar.Sections);
        Assert.False(bar.Move(-1));
        Assert.True(bar.Move(1));
        Assert.Equal(Section.Library, bar.Current);
        for (var i = 0; i < 3; i++) Assert.True(bar.Move(1));
        Assert.Equal(Section.Settings, bar.Current);
        Assert.False(bar.Move(1));
    }

    [Fact]
    public void A_section_with_nothing_to_show_is_not_offered_and_never_stays_open()
    {
        var bar = new SectionBar();
        bar.Offer(friends: true, downloads: true);
        Assert.True(bar.Open(Section.Friends));
        bar.Offer(friends: false, downloads: false);
        Assert.Equal([Section.Home, Section.Library, Section.Settings], bar.Sections);
        Assert.Equal(Section.Home, bar.Current);
        Assert.False(bar.Open(Section.Friends));
    }
}

public class GridModelTests
{
    [Fact]
    public void Moving_stays_inside_the_grid_and_a_short_last_row_catches_the_focus()
    {
        var grid = new GridModel();
        grid.Resize(count: 10, columns: 4);
        Assert.Equal(3, grid.Rows);
        Assert.False(grid.Move(-1, 0));
        Assert.False(grid.Move(0, -1));
        Assert.True(grid.Move(1, 0));
        Assert.True(grid.Move(1, 0));
        Assert.True(grid.Move(1, 0));
        Assert.False(grid.Move(1, 0));
        Assert.True(grid.Move(0, 1));
        Assert.Equal(7, grid.Focus);
        // The last row has only two games: down from the fourth column lands on its last one.
        Assert.True(grid.Move(0, 1));
        Assert.Equal(9, grid.Focus);
        Assert.False(grid.Move(1, 0));
        Assert.False(grid.Move(0, 1));
    }

    [Fact]
    public void The_view_moves_only_when_the_focus_would_leave_it()
    {
        var grid = new GridModel();
        grid.Resize(count: 40, columns: 4);
        Assert.Equal(0, grid.Follow(2));
        grid.Move(0, 1);
        Assert.Equal(0, grid.Follow(2));
        grid.Move(0, 1);
        Assert.Equal(1, grid.Follow(2));
        grid.Move(0, -1);
        Assert.Equal(1, grid.Follow(2));
        grid.Move(0, -1);
        Assert.Equal(0, grid.Follow(2));
        grid.FocusOn(39);
        Assert.Equal(8, grid.Follow(2));
    }

    [Fact]
    public void Fewer_games_or_columns_keep_the_focus_inside()
    {
        var grid = new GridModel();
        grid.Resize(30, 6);
        grid.FocusOn(29);
        grid.Resize(5, 6);
        Assert.Equal(4, grid.Focus);
        grid.Resize(0, 6);
        Assert.Equal(0, grid.Focus);
        Assert.False(grid.Move(1, 0));
    }

    [Fact]
    public void A_list_keeps_a_row_in_sight_beyond_the_focus()
    {
        var list = new ListModel();
        list.Resize(20);
        Assert.Equal(0, list.Follow(6));
        for (var i = 0; i < 4; i++) list.Move(1);
        Assert.Equal(0, list.Follow(6));
        list.Move(1);
        Assert.Equal(1, list.Follow(6));
        list.FocusOn(19);
        Assert.Equal(14, list.Follow(6));
        Assert.False(list.Move(1));
    }
}

public class LibraryViewTests
{
    private static HomeGame G(string title, bool installed = true, int minutes = 0, int? daysAgo = null) =>
        new("sim:" + title, title, installed, minutes, daysAgo is { } d ? DateTimeOffset.UnixEpoch.AddDays(1000 - d) : null, installed ? "ready" : "notInstalled");

    private static readonly HomeGame[] Games =
        [G("Zebra", minutes: 5, daysAgo: 1), G("alpha", installed: false), G("Élan", minutes: 500, daysAgo: 9), G("7 Days", installed: false, minutes: 60), G("Apple Pie", minutes: 20)];

    [Fact]
    public void Filters_count_their_games_and_leave_out_what_would_be_empty()
    {
        Assert.Equal([("all", 5), ("installed", 3), ("notInstalled", 2)], LibraryView.Filters(Games).Select(f => (f.Id, f.Count)));
        Assert.Equal(["all", "installed"], LibraryView.Filters([Games[0]]).Select(f => f.Id));
    }

    [Fact]
    public void Games_are_filtered_and_sorted()
    {
        Assert.Equal(["7 Days", "alpha", "Apple Pie", "Élan", "Zebra"], LibraryView.Pick(Games, LibraryView.All, LibrarySort.Name).Select(g => g.Title));
        Assert.Equal(["Apple Pie", "Élan", "Zebra"], LibraryView.Pick(Games, LibraryView.Installed, LibrarySort.Name).Select(g => g.Title));
        Assert.Equal(["7 Days", "alpha"], LibraryView.Pick(Games, LibraryView.NotInstalled, LibrarySort.Name).Select(g => g.Title));
        Assert.Equal(["Zebra", "Élan", "7 Days", "alpha", "Apple Pie"], LibraryView.Pick(Games, LibraryView.All, LibrarySort.Recent).Select(g => g.Title));
        Assert.Equal(["Élan", "7 Days", "Apple Pie", "Zebra", "alpha"], LibraryView.Pick(Games, LibraryView.All, LibrarySort.Playtime).Select(g => g.Title));
    }

    [Theory]
    [InlineData("elan", "Élan")]
    [InlineData("PIE app", "Apple Pie")]
    [InlineData("  days ", "7 Days")]
    [InlineData("a", "alpha,Apple Pie,Élan,7 Days,Zebra")]
    [InlineData("xyz", "")]
    public void A_search_needs_every_word_and_ignores_case_and_accents(string search, string expected) =>
        Assert.Equal(expected.Split(',', StringSplitOptions.RemoveEmptyEntries).Order(), LibraryView.Pick(Games, LibraryView.All, LibrarySort.Name, search).Select(g => g.Title).Order());

    [Theory]
    [InlineData("Über Straße", "uber strasse")]
    [InlineData("ŒUVRE Ægis", "oeuvre aegis")]
    [InlineData("Pokémon Łódź", "pokemon lodz")]
    [InlineData("Plain 123", "plain 123")]
    [InlineData("日本語", "日本語")]
    public void Titles_are_compared_without_case_and_accents(string title, string folded) => Assert.Equal(folded, LibraryView.Fold(title));

    [Fact]
    public void The_triggers_go_from_letter_to_letter()
    {
        var shown = LibraryView.Pick(Games, LibraryView.All, LibrarySort.Name);
        Assert.Equal(['#', 'A', 'A', 'E', 'Z'], shown.Select(g => LibraryView.Letter(g.Title)));
        Assert.Equal(1, LibraryView.Jump(shown, 0, 1));
        Assert.Equal(3, LibraryView.Jump(shown, 1, 1));
        Assert.Equal(3, LibraryView.Jump(shown, 2, 1));
        Assert.Equal(4, LibraryView.Jump(shown, 4, 1));
        // Back goes to the start of this letter first, then to the start of the one before.
        Assert.Equal(1, LibraryView.Jump(shown, 2, -1));
        Assert.Equal(0, LibraryView.Jump(shown, 1, -1));
        Assert.Equal(1, LibraryView.Jump(shown, 3, -1));
        Assert.Equal(0, LibraryView.Jump(shown, 0, -1));
        Assert.Equal(0, LibraryView.Jump([], 0, 1));
    }

    [Fact]
    public void A_game_offers_only_what_fits_its_state_and_its_store()
    {
        static string[] Ids(HomeGame game, params string[] features) => [.. GameActions.For(game, features).Select(a => a.Id)];
        var ready = new HomeGame("steam:1", "A", true, 0, null, "ready", Store: "steam");
        Assert.Equal(["start", "achievements", "storePage", "hub", "remove"], Ids(ready, "install", "achievements"));
        Assert.Equal(["start", "storePage", "hub"], Ids(ready));
        Assert.Equal("Update and start", GameActions.For(ready with { State = "updateWaiting" }, []).First().Label);
        Assert.Equal(["downloads", "storePage", "hub", "remove"], Ids(ready with { State = "working" }, "install"));
        Assert.Equal(["install", "storePage", "hub"], Ids(ready with { Installed = false, State = "notInstalled" }, "install"));
        Assert.Equal(["storePage", "hub"], Ids(ready with { Installed = false, State = "notInstalled" }));
        Assert.Equal(["storePage", "hub"], Ids(ready with { State = "uninstalling" }, "install"));
        // A store without a client of its own has nothing to hand over to.
        Assert.Equal(["start", "remove"], Ids(ready with { Store = "sim" }, "install"));
    }
}

public class TextsTests
{
    [Theory]
    [InlineData(0L, "")]
    [InlineData(500_000L, "under 1 MB")]
    [InlineData(5L << 20, "5 MB")]
    [InlineData(1L << 30, "1 GB")]
    [InlineData((63L << 30) + (1L << 29), "63.5 GB")]
    public void Sizes_are_rounded_for_reading(long bytes, string expected) => Assert.Equal(expected, Texts.Size(bytes));

    [Fact]
    public void A_missing_key_says_where_to_enter_it_and_no_problem_says_nothing()
    {
        Assert.Null(Texts.Problem(null, "steam", "friends"));
        Assert.Equal("To see friends, add your Steam Web API key under Settings, Stores and accounts.", Texts.Problem("notSignedIn", "steam", "friends"));
        Assert.Contains("privacy", Texts.Problem("private", "steam", "achievements"));
        Assert.Equal("Steam could not answer.", Texts.Problem("somethingNew", "steam", "friends"));
    }

    [Theory]
    [InlineData("online", "Hades", "Playing Hades", 0)]
    [InlineData("away", "Hades", "Playing Hades", 0)]
    [InlineData("online", null, "Online", 1)]
    [InlineData("lookingToPlay", null, "Looking to play", 1)]
    [InlineData("snooze", "", "Away for a while", 2)]
    [InlineData("offline", "Hades", "Offline  ·  last seen 3 days ago", 3)]
    public void A_friend_is_described_and_ranked_by_what_they_are_doing(string status, string? game, string text, int rank)
    {
        var now = new DateTimeOffset(2026, 6, 10, 12, 0, 0, TimeSpan.Zero);
        Assert.Equal(text, Texts.Friend(status, game, now.AddDays(-3.2), now));
        Assert.Equal(rank, Texts.FriendRank(status, game));
    }

    [Fact]
    public void A_friend_never_seen_is_just_offline() => Assert.Equal("Offline", Texts.Friend("offline", null, null, DateTimeOffset.UnixEpoch.AddYears(50)));
}

public class KeyboardModelTests
{
    [Fact]
    public void Keys_write_and_shift_holds_for_one_letter()
    {
        var keys = new KeyboardModel();
        keys.Begin("", 8);
        Assert.Equal("q", keys.Focused);
        Assert.Equal(KeyPress.Typed, keys.Press());
        // Down three rows to shift, which is under the q.
        for (var i = 0; i < 3; i++) Assert.True(keys.Move(0, 1));
        Assert.Equal(KeyboardModel.Shift, keys.Focused);
        keys.Press();
        Assert.True(keys.Shifted);
        for (var i = 0; i < 3; i++) keys.Move(0, -1);
        Assert.Equal("Q", keys.Face(keys.Focused));
        keys.Press();
        Assert.False(keys.Shifted);
        keys.Press();
        Assert.Equal("qQq", keys.Text);
    }

    [Fact]
    public void Up_and_down_keep_their_place_across_rows_of_different_length()
    {
        var keys = new KeyboardModel();
        keys.Begin("", 8);
        for (var i = 0; i < 9; i++) Assert.True(keys.Move(1, 0));
        Assert.Equal("p", keys.Focused);
        Assert.False(keys.Move(1, 0));
        for (var i = 0; i < 3; i++) keys.Move(0, 1);
        Assert.Equal(KeyboardModel.Done, keys.Focused);
        Assert.False(keys.Move(0, 1));
        Assert.Equal(KeyPress.Done, keys.Press());
        keys.Move(0, -1);
        Assert.Equal("@", keys.Focused);
        for (var i = 0; i < 4; i++) keys.Move(0, -1);
        Assert.Equal("0", keys.Focused);
        Assert.False(keys.Move(0, -1));
    }

    [Fact]
    public void Text_has_a_limit_and_takes_no_line_breaks()
    {
        var keys = new KeyboardModel();
        keys.Begin("abc\ndef", 8);
        Assert.Equal("abcdef", keys.Text);
        Assert.True(keys.Type("ghij"));
        Assert.Equal("abcdefgh", keys.Text);
        Assert.False(keys.Type("x"));
        Assert.True(keys.Remove());
        Assert.Equal("abcdefg", keys.Text);
        keys.Begin("", 4);
        Assert.False(keys.Remove());
        Assert.False(keys.Type("\t\r\n"));
        // A character made of two units is written and erased whole, and never cut in half by the limit.
        Assert.True(keys.Type("ab😀"));
        Assert.Equal("ab😀", keys.Text);
        Assert.True(keys.Remove());
        Assert.Equal("ab", keys.Text);
        keys.Type("c😀");
        Assert.Equal("abc", keys.Text);
    }

    [Fact]
    public void The_other_board_has_the_signs_and_a_secret_shows_only_its_end()
    {
        var keys = new KeyboardModel();
        keys.Begin("0123456789ABCDEF", 32);
        Assert.Equal("••••••••••••CDEF", keys.Shown(secret: true));
        Assert.Equal("0123456789ABCDEF", keys.Shown(secret: false));
        for (var i = 0; i < 3; i++) keys.Move(0, 1);
        keys.Move(1, 0);
        Assert.Equal(KeyboardModel.Symbols, keys.Focused);
        keys.Press();
        Assert.True(keys.SymbolsOn);
        Assert.Equal(KeyboardModel.Letters, keys.Focused);
        keys.Move(0, -1);
        Assert.Equal("{", keys.Focused);
        keys.Begin("abc", 32);
        Assert.Equal("abc", keys.Shown(secret: true));
    }
}

public class ButtonMapTests
{
    [Fact]
    public void Nothing_written_means_the_usual_buttons()
    {
        var map = ButtonMap.Parse("");
        Assert.Equal(ButtonMap.Defaults, map);
        Assert.Equal("", ButtonMap.Format(map));
    }

    [Fact]
    public void Giving_an_action_a_used_button_swaps_the_two()
    {
        var map = ButtonMap.Assign(ButtonMap.Defaults, ButtonMap.Accept, 1);
        Assert.Equal(1, map[ButtonMap.Accept]);
        Assert.Equal(0, map[ButtonMap.Cancel]);
        Assert.Equal("accept:1,cancel:0", ButtonMap.Format(map));
        Assert.Equal(map, ButtonMap.Parse(ButtonMap.Format(map)));
        // Every action still has a button of its own.
        Assert.Equal(map.Count, map.Values.Distinct().Count());
    }

    [Theory]
    [InlineData(5), InlineData(11), InlineData(12), InlineData(13), InlineData(14), InlineData(-1), InlineData(21), InlineData(400)]
    public void Directions_and_the_middle_button_cannot_be_given_a_job(int button)
    {
        Assert.False(ButtonMap.CanUse(button));
        Assert.Equal(ButtonMap.Defaults, ButtonMap.Assign(ButtonMap.Defaults, ButtonMap.Accept, button));
    }

    [Theory]
    [InlineData("accept:11"), InlineData("nonsense"), InlineData("jump:3"), InlineData("accept:x"), InlineData("accept:1:2"), InlineData(",,,")]
    public void What_makes_no_sense_in_the_file_is_left_out(string text) => Assert.Equal(ButtonMap.Defaults, ButtonMap.Parse(text));

    [Fact]
    public void A_file_that_gives_two_actions_one_button_still_ends_with_one_each()
    {
        var map = ButtonMap.Parse("accept:4,cancel:4,x:4");
        Assert.Equal(map.Count, map.Values.Distinct().Count());
    }

    [Fact]
    public void A_free_button_can_be_used_and_is_named()
    {
        var map = ButtonMap.Assign(ButtonMap.Defaults, ButtonMap.Menu, 4);
        Assert.Equal("menu:4", ButtonMap.Format(map));
        Assert.Equal("Back", ButtonMap.NameOf(map[ButtonMap.Menu]));
        Assert.Equal("P1", ButtonMap.NameOf(16));
    }
}

public class SettingsModelTests
{
    private static readonly IReadOnlyList<string> OnOff = ["on", "off"];

    private static SettingsState State(UiSettings? ui = null, bool host = true, bool steam = false, bool signedIn = false, string? updates = null) => new(ui ?? new UiSettings(),
        host ? new Dictionary<string, (string, IReadOnlyList<string>)>
        {
            ["focus.guard"] = ("on", OnOff), ["input.exitHoldMs"] = ("3000", ["0", "2000", "3000", "5000"]), ["session.safeMode"] = ("on", OnOff),
            ["explorer.closeMethod"] = ("auto", ["auto", "hide"]), ["input.menuHoldMs"] = ("700", ["0", "400", "600", "1000"]),
        } : null,
        steam ? [new StoreState("steam", true, signedIn, null)] : [], updates, "0.3.0", null, false, true, "GameBase");

    private static SettingItem Item(IReadOnlyList<SettingsGroup> groups, string id) => groups.SelectMany(g => g.Items).Single(i => i.Id == id);

    [Fact]
    public void Every_row_has_an_id_of_its_own_and_says_what_it_does()
    {
        var groups = SettingsModel.Build(State(steam: true, signedIn: true, updates: "on"));
        var items = groups.SelectMany(g => g.Items).ToList();
        Assert.Equal(items.Count, items.Select(i => i.Id).Distinct().Count());
        Assert.All(items.Where(i => i.Kind != SettingKind.Info), i => Assert.NotEmpty(i.About));
        Assert.All(items.Where(i => i.Kind == SettingKind.Choice), i => Assert.NotNull(i.Next));
        Assert.All(groups, g => Assert.NotEmpty(g.Items));
    }

    [Fact]
    public void The_text_size_steps_through_its_sizes_and_starts_over()
    {
        var ui = new UiSettings();
        var seen = new List<float>();
        for (var i = 0; i < 4; i++)
        {
            ui = SettingsModel.Apply(ui, Item(SettingsModel.Build(State(ui)), "ui.textScale"))!;
            seen.Add(ui.TextScale);
        }
        Assert.Equal([1.15f, 1.3f, 1.5f, 1f], seen);
    }

    [Fact]
    public void A_text_size_from_the_file_that_is_no_step_moves_on_from_the_nearest()
    {
        var ui = SettingsModel.Apply(new UiSettings { TextScale = 1.2f }, Item(SettingsModel.Build(State(new UiSettings { TextScale = 1.2f })), "ui.textScale"))!;
        Assert.Equal(1.3f, ui.TextScale);
    }

    [Fact]
    public void Switches_of_the_interface_flip()
    {
        var ui = new UiSettings();
        var groups = SettingsModel.Build(State(ui));
        Assert.True(SettingsModel.Apply(ui, Item(groups, "ui.reducedMotion"))!.ReducedMotion);
        Assert.False(SettingsModel.Apply(ui, Item(groups, "ui.haptics"))!.Haptics);
        Assert.Equal(1f, SettingsModel.Apply(ui, Item(groups, "ui.volume"))!.UiVolume);
        Assert.Equal("1", SettingsModel.Apply(ui, Item(groups, "ui.scale"))!.Scale);
        Assert.Equal("Off", Item(SettingsModel.Build(State(ui with { UiVolume = 0 })), "ui.volume").Value);
    }

    [Fact]
    public void The_hosts_settings_step_through_what_the_host_allows()
    {
        var groups = SettingsModel.Build(State());
        Assert.Equal(("focus.guard", "off"), SettingsModel.HostChange(Item(groups, "host.focus.guard")));
        Assert.Equal(("input.exitHoldMs", "5000"), SettingsModel.HostChange(Item(groups, "host.input.exitHoldMs")));
        Assert.Equal("3 s", Item(groups, "host.input.exitHoldMs").Value);
        Assert.Equal(("explorer.closeMethod", "hide"), SettingsModel.HostChange(Item(groups, "host.explorer.closeMethod")));
        // A value written into the file by hand is shown as it is, and the first press brings an offered one.
        Assert.Equal("0.7 s", Item(groups, "host.input.menuHoldMs").Value);
        Assert.Equal(("input.menuHoldMs", "0"), SettingsModel.HostChange(Item(groups, "host.input.menuHoldMs")));
        Assert.Null(SettingsModel.HostChange(Item(groups, "ui.textScale")));
        Assert.Null(SettingsModel.Apply(new UiSettings(), Item(groups, "host.focus.guard")));
        Assert.Contains("next start", Item(groups, "host.focus.guard").About);
    }

    [Fact]
    public void Without_host_settings_only_the_interfaces_own_are_listed()
    {
        var groups = SettingsModel.Build(State(host: false));
        Assert.DoesNotContain(groups.SelectMany(g => g.Items), i => i.Id.StartsWith("host.", StringComparison.Ordinal));
        Assert.DoesNotContain(groups, g => g.Id is "focus" or "stores");
        Assert.Contains(groups, g => g.Id == "safety");
    }

    [Fact]
    public void Steam_rows_follow_whether_a_key_is_there()
    {
        Assert.DoesNotContain(SettingsModel.Build(State()).SelectMany(g => g.Items), i => i.Id.StartsWith("steam.", StringComparison.Ordinal));
        var without = SettingsModel.Build(State(steam: true));
        Assert.Equal("Not connected", Item(without, "steam.status").Value);
        Assert.DoesNotContain(without.SelectMany(g => g.Items), i => i.Id == "steam.signOut");
        var with = SettingsModel.Build(State(steam: true, signedIn: true));
        Assert.Equal("Connected", Item(with, "steam.status").Value);
        Assert.Equal(SettingKind.Action, Item(with, "steam.signOut").Kind);
    }

    [Fact]
    public void Updates_are_only_offered_where_this_copy_can_update_itself()
    {
        Assert.DoesNotContain(SettingsModel.Build(State()).SelectMany(g => g.Items), i => i.Id == "updates.auto");
        Assert.Equal("off", Item(SettingsModel.Build(State(updates: "on")), "updates.auto").Next);
        Assert.Equal("on", Item(SettingsModel.Build(State(updates: "ask")), "updates.auto").Next);
    }

    [Fact]
    public void Changed_buttons_show_in_the_list_and_can_be_put_back()
    {
        var ui = new UiSettings { Buttons = "accept:1,cancel:0" };
        var groups = SettingsModel.Build(State(ui));
        Assert.Equal("B", Item(groups, "button.accept").Value);
        Assert.Equal("A", Item(groups, "button.cancel").Value);
        Assert.Equal("", SettingsModel.Apply(ui, Item(groups, "buttons.reset"))!.Buttons);
    }
}

public class SetupModelTests
{
    [Fact]
    public void The_setup_asks_about_the_full_session_only_while_nobody_has_chosen()
    {
        Assert.DoesNotContain("session", Ids(new("GameBase", 3000, true, true, false, true)));
        // Asked after how to get back to the desktop, and before anything else.
        Assert.Equal(["welcome", "desktop", "session", "updates", "steam", "done"], Ids(new("GameBase", 3000, true, true, false, true, AskSession: true)));
        var step = SetupModel.Build(new("GameBase", 3000, false, false, false, true, AskSession: true)).Single(s => s.Id == "session");
        Assert.Equal(["sessionFull", "sessionSafe"], step.Options.Select(o => o.Id));
        // It says what the full session does, that it holds from the next start, and that it is new on real PCs.
        Assert.Contains(step.Lines, l => l.Contains("put back"));
        Assert.Contains(step.Lines, l => l.Contains("next start") && l.Contains("few real PCs"));
        // Whoever went through the setup before is asked this one thing, and nothing if it is answered.
        Assert.Equal(["session"], Ids(new("GameBase", 3000, true, true, false, true, AskSession: true, OnlyOpen: true)));
        Assert.Empty(Ids(new("GameBase", 3000, true, true, false, true, AskSession: false, OnlyOpen: true)));
    }

    private static string[] Ids(SetupState state) => [.. SetupModel.Build(state).Select(s => s.Id)];

    [Fact]
    public void The_shortest_setup_says_what_this_is_and_how_to_leave()
    {
        var steps = SetupModel.Build(new("GameBase", 3000, false, false, false, false));
        Assert.Equal(["welcome", "desktop", "done"], steps.Select(s => s.Id));
        Assert.Contains(steps[1].Lines, l => l.Contains("Ctrl + Alt + Backspace"));
        Assert.Contains(steps[1].Lines, l => l.Contains("for 3 seconds"));
        Assert.All(steps, s => Assert.InRange(s.Options.Count, 1, 2));
        Assert.All(steps, s => Assert.InRange(s.Lines.Count, 1, 4));
    }

    [Fact]
    public void Questions_are_only_asked_where_there_is_something_to_decide()
    {
        Assert.Equal(["welcome", "desktop", "updates", "steam", "done"], Ids(new("GameBase", 3000, true, true, false, true)));
        Assert.Equal(["welcome", "desktop", "done"], Ids(new("GameBase", 3000, false, true, true, true)));
        Assert.Equal(["welcome", "desktop", "steam", "done"], Ids(new("GameBase", 3000, false, true, false, true)));
    }

    [Fact]
    public void A_switched_off_hold_is_not_promised()
    {
        var desktop = SetupModel.Build(new("GameBase", 0, false, false, false, false))[1];
        Assert.DoesNotContain(desktop.Lines, l => l.Contains("hold Back and Start"));
        Assert.Contains(desktop.Lines, l => l.Contains("quick menu"));
        Assert.Contains(SetupModel.Build(new("GameBase", 2500, false, false, false, false))[1].Lines, l => l.Contains("2.5 seconds"));
    }

    [Fact]
    public void Safe_mode_is_named_while_it_is_the_way_a_preview_runs()
    {
        Assert.Contains(SetupModel.Build(new("GameBase", 3000, false, false, false, true))[0].Lines, l => l.Contains("safe mode"));
        Assert.DoesNotContain(SetupModel.Build(new("GameBase", 3000, false, false, false, false))[0].Lines, l => l.Contains("safe mode"));
    }
}

public class QuickMenuModelTests
{
    private static readonly string[] AllPower = ["sleep", "restart", "shutDown"];

    private static QuickMenuModel Menu(bool inGame = true, double? volume = 0.6, bool muted = false, bool online = true, QuickAttention[]? attention = null, string[]? power = null)
    {
        var menu = new QuickMenuModel();
        menu.Reset();
        menu.Update(new(inGame, volume, muted, online, attention ?? [], power ?? AllPower));
        return menu;
    }

    private static string[] Ids(QuickMenuModel menu) => [.. menu.Items.Select(i => i.Id)];
    private static string[] Tiles(QuickMenuModel menu) => [.. menu.Tiles.Select(t => t.Id)];
    private static QuickTile Tile(QuickMenuModel menu, string id) => menu.Tiles.Single(t => t.Id == id);

    /// <summary>Walks the bar to a tile and opens its panel.</summary>
    private static QuickMenuModel Open(QuickMenuModel menu, string tile)
    {
        To(menu, tile);
        Assert.Null(menu.Press(out var handled));
        Assert.True(handled);
        Assert.Equal(tile, menu.Page);
        return menu;
    }

    private static void To(QuickMenuModel menu, string tile)
    {
        while (menu.Back()) { }
        while (menu.MoveTile(-1)) { }
        while (menu.FocusedTile?.Id != tile) Assert.True(menu.MoveTile(1));
    }

    private static void Focus(QuickMenuModel menu, string id)
    {
        while (menu.Focused?.Id != id) Assert.True(menu.Move(1));
    }

    [Fact]
    public void Over_a_game_the_bar_starts_on_the_game_and_its_panel_on_the_way_back()
    {
        var menu = Menu();
        Assert.Equal(["game", "sound", "network", "leave", "power"], Tiles(menu));
        Assert.True(menu.OnBar);
        Assert.Empty(menu.Items);
        Assert.Equal("game", menu.FocusedTile?.Id);
        Assert.Null(menu.Press(out var handled));
        Assert.True(handled);
        Assert.Equal(("game", "Game"), (menu.Page, menu.Heading));
        Assert.Equal(["back", "close"], Ids(menu));
        Assert.Equal("back", menu.Press(out _));
        menu.Move(1);
        Assert.Equal("close", menu.Press(out _));
        Assert.Equal("The game keeps running", Tile(menu, "leave").Value);
    }

    [Fact]
    public void Only_what_this_pc_offers_is_on_the_bar()
    {
        Assert.Equal(["network", "leave"], Tiles(Menu(inGame: false, volume: null, power: [])));
        Assert.Equal(["sound", "network", "leave", "power"], Tiles(Menu(inGame: false)));
        Assert.Equal("No connection", Tile(Menu(online: false), "network").Value);
        Assert.Equal("Muted", Tile(Menu(muted: true), "sound").Value);
        Assert.Equal("60 %", Tile(Menu(), "sound").Value);
    }

    [Fact]
    public void Left_and_right_walk_the_bar_and_stop_at_its_ends()
    {
        var menu = Menu(inGame: false);
        Assert.False(menu.MoveTile(-1));
        Assert.True(menu.MoveTile(1));
        Assert.Equal("network", menu.FocusedTile?.Id);
        // The bar keeps its place when tiles come and go around the focused one.
        menu.Update(new(false, 0.6, false, true, [], AllPower, 0.5));
        Assert.Equal("network", menu.FocusedTile?.Id);
        while (menu.MoveTile(1)) { }
        Assert.Equal("power", menu.FocusedTile?.Id);
        // Down has nowhere to go on the bar.
        Assert.False(menu.Move(1));
        // In a panel left and right do not walk the bar.
        menu.Press(out _);
        Assert.False(menu.MoveTile(-1));
        Assert.Equal("power", menu.FocusedTile?.Id);
    }

    [Fact]
    public void Up_opens_the_panel_above_a_tile_and_back_closes_it_before_the_menu()
    {
        var menu = Menu(inGame: false);
        Assert.True(menu.Move(-1));
        Assert.Equal(("sound", "volume"), (menu.Page, menu.Focused?.Id));
        // The top of a panel is its end: up does not leave it.
        Assert.False(menu.Move(-1));
        Assert.True(menu.Back());
        Assert.True(menu.OnBar);
        Assert.Equal("sound", menu.FocusedTile?.Id);
        Assert.False(menu.Back());
        // A tile without a panel has nothing above it.
        To(menu, "leave");
        Assert.False(menu.Move(-1));
        Assert.True(menu.OnBar);
    }

    [Fact]
    public void The_way_to_the_desktop_is_one_press_from_the_bar()
    {
        var menu = Menu();
        To(menu, "leave");
        Assert.Equal("leave", menu.Press(out var handled));
        Assert.True(handled);
        Assert.True(menu.OnBar);
    }

    [Fact]
    public void Hidden_games_have_a_tile_only_from_home_and_only_when_asked_for()
    {
        var menu = new QuickMenuModel();
        menu.Reset();
        menu.Update(new(false, 0.6, false, true, [], AllPower, HiddenGames: true));
        Assert.Equal(["sound", "network", "hidden", "leave", "power"], Tiles(menu));
        To(menu, "hidden");
        Assert.Equal("hidden", menu.Press(out var handled));
        Assert.True(handled);
        menu.Update(new(true, 0.6, false, true, [], AllPower, HiddenGames: true));
        Assert.DoesNotContain("hidden", Tiles(menu));
        Assert.DoesNotContain("hidden", Tiles(Menu(inGame: false)));
    }

    private static readonly (string, string)[] TwoPlans = [("p1", "Balanced"), ("p2", "High performance")];

    private static QuickMenuModel Pc(double? brightness = 0.5, bool? wifi = true, bool? bluetooth = true, (string, string)[]? plans = null, string? plan = "p1")
    {
        var menu = new QuickMenuModel();
        menu.Reset();
        menu.Update(new(false, 0.6, false, true, [], AllPower, brightness, wifi, bluetooth, plans, plan));
        return menu;
    }

    [Fact]
    public void Brightness_radios_and_power_plans_show_only_where_the_pc_has_them()
    {
        Assert.Equal(["sound", "screen", "network", "performance", "leave", "power"], Tiles(Pc(plans: TwoPlans)));
        Assert.Equal(["sound", "network", "leave", "power"], Tiles(Pc(brightness: null, wifi: null, bluetooth: null)));
        // One plan is nothing to choose from.
        Assert.DoesNotContain("performance", Tiles(Pc(plans: [("p1", "Balanced")])));
        Assert.Equal("Balanced", Tile(Pc(plans: TwoPlans), "performance").Value);
        Assert.Equal("Balanced", Open(Pc(plans: TwoPlans), "performance").Items.Single(i => i.Id == "plans").Value);
        // Without a radio the network tile only says how things are; with one it opens.
        Assert.False(Tile(Pc(wifi: null, bluetooth: null), "network").Opens);
        Assert.True(Tile(Pc(wifi: null), "network").Opens);
        Assert.Equal(["bluetooth", "online"], Ids(Open(Pc(wifi: null), "network")));
    }

    [Theory]
    [InlineData(0.5, 1, 0.6), InlineData(0.5, -1, 0.4), InlineData(0.55, 1, 0.6), InlineData(0.55, -1, 0.5), InlineData(0.95, 1, 1.0), InlineData(0.04, -1, 0.0)]
    public void Brightness_moves_in_tenths(double from, int direction, double expected)
    {
        var menu = Pc(brightness: from);
        // Nothing is adjusted from the bar.
        Assert.Null(menu.Adjust(direction));
        Open(menu, "screen");
        Assert.Null(menu.Adjust(0));
        Assert.Equal(expected, menu.Adjust(direction)!.Value, 6);
        Assert.Equal(from, menu.Level(menu.Focused!)!.Value, 6);
        // At its end it stays.
        Assert.Null(Open(Pc(brightness: 1), "screen").Adjust(1));
    }

    [Fact]
    public void The_processor_limit_is_a_row_only_where_the_host_offers_it_and_moves_in_tens_down_to_half()
    {
        Assert.DoesNotContain("performance", Tiles(Pc()));
        var menu = new QuickMenuModel();
        menu.Reset();
        void Show(int limit) => menu.Update(new(false, 0.6, false, true, [], AllPower, ProcessorLimit: limit));
        Show(100);
        Assert.Equal("", Tile(menu, "performance").Value);
        Open(menu, "performance");
        Assert.Equal(("limit", "Off", QuickKind.Limit), (menu.Focused!.Id, menu.Focused.Value, menu.Focused.Kind));
        Assert.Null(menu.Adjust(1));
        Assert.Equal(0.9, menu.Adjust(-1)!.Value, 6);
        Show(60);
        Assert.Equal("60 %", menu.Focused!.Value);
        Assert.Equal("60 %", Tile(menu, "performance").Value);
        Assert.Equal(0.5, menu.Adjust(-1)!.Value, 6);
        Assert.Equal(0.7, menu.Adjust(1)!.Value, 6);
        Show(50);
        // Half speed is the end.
        Assert.Null(menu.Adjust(-1));
        // Pressing the row does nothing: it is adjusted, not chosen.
        Assert.Null(menu.Press(out _));
    }

    [Fact]
    public void The_frame_rate_is_told_over_a_game_and_is_not_where_the_focus_starts()
    {
        var menu = new QuickMenuModel();
        menu.Reset();
        menu.Update(new(true, 0.6, false, true, [], AllPower, Fps: 59.6, LowFps: 41.2, ProcessorLimit: 100));
        Assert.Equal("60 fps", Tile(menu, "performance").Value);
        Open(menu, "performance");
        Assert.Equal(["frames", "limit"], Ids(menu));
        Assert.Equal(("60 fps  ·  lows 41", QuickKind.Info), (menu.Items[0].Value, menu.Items[0].Kind));
        Assert.Equal("limit", menu.Focused?.Id);
        // From home nothing measures a game.
        menu.Update(new(false, 0.6, false, true, [], AllPower, Fps: 59.6));
        Assert.DoesNotContain("performance", Tiles(menu));
        Assert.True(menu.OnBar);
    }

    [Fact]
    public void Wifi_switches_at_once_and_bluetooth_asks_before_it_goes_off()
    {
        var menu = Open(Pc(), "network");
        Assert.Equal(["wifi", "bluetooth", "online"], Ids(menu));
        Assert.Equal("wifi:off", menu.Press(out _));
        menu.Update(new(false, 0.6, false, false, [], AllPower, 0.5, false, true));
        Assert.Equal(("Off", "wifi"), (menu.Items[0].Value, menu.Focused?.Id));
        Assert.Equal("No connection", menu.Items[2].Value);
        Assert.Equal("wifi:on", menu.Press(out _));

        menu.Move(1);
        Assert.Null(menu.Press(out _));
        Assert.Equal(("bluetoothOff", "no"), (menu.Page, menu.Focused?.Id));
        Assert.NotNull(menu.Question);
        Assert.Equal(menu.Question, menu.Heading);
        Assert.NotNull(menu.Note);
        // The question still stands over the network tile.
        Assert.Equal("network", menu.FocusedTile?.Id);
        // No goes back to the radios, on the Bluetooth row.
        Assert.Null(menu.Press(out _));
        Assert.Equal(("network", "bluetooth"), (menu.Page, menu.Focused?.Id));
        menu.Press(out _);
        menu.Move(1);
        Assert.Equal("bluetooth:off", menu.Press(out _));
        Assert.Equal(("network", "bluetooth"), (menu.Page, menu.Focused?.Id));
        // On again needs no question.
        menu.Update(new(false, 0.6, false, true, [], AllPower, 0.5, true, false));
        Assert.Equal("bluetooth:on", menu.Press(out _));
        // The row that only tells does nothing.
        menu.Move(1);
        Assert.Null(menu.Press(out var handled));
        Assert.False(handled);
        Assert.True(menu.Back());
        Assert.True(menu.OnBar);
        Assert.Equal("network", menu.FocusedTile?.Id);
    }

    [Fact]
    public void A_power_plan_is_picked_from_a_list_that_opens_on_the_one_in_use()
    {
        var menu = Open(Pc(plans: TwoPlans, plan: "P2"), "performance");
        Assert.Equal("plans", menu.Focused?.Id);
        Assert.Null(menu.Press(out _));
        Assert.Equal(("plans", "Power plan"), (menu.Page, menu.Heading));
        Assert.Equal(["plan:p1", "plan:p2"], Ids(menu));
        Assert.Equal(("plan:p2", "In use"), (menu.Focused?.Id, menu.Focused?.Value));
        Assert.NotNull(menu.Note);
        menu.Move(-1);
        Assert.Equal("plan:p1", menu.Press(out _));
        Assert.Equal("plans", menu.Page);
        Assert.True(menu.Back());
        Assert.Equal(("performance", "plans"), (menu.Page, menu.Focused?.Id));
        Assert.True(menu.Back());
        Assert.Equal("performance", menu.FocusedTile?.Id);
    }

    [Fact]
    public void A_panel_whose_rows_are_gone_closes_by_itself()
    {
        var menu = Open(Pc(plans: TwoPlans), "performance");
        menu.Press(out _);
        Assert.Equal("plans", menu.Page);
        menu.Update(new(false, 0.6, false, true, [], AllPower, 0.5, true, true));
        Assert.True(menu.OnBar);
        Open(menu, "network");
        menu.Move(1);
        menu.Press(out _);
        Assert.Equal("bluetoothOff", menu.Page);
        // Bluetooth went off from somewhere else: nothing is left to ask.
        menu.Update(new(false, 0.6, false, true, [], AllPower, 0.5, true, false));
        Assert.Equal("network", menu.Page);
        menu.Update(new(false, 0.6, false, true, [], AllPower));
        Assert.True(menu.OnBar);
        Assert.Empty(menu.Items);
    }

    [Fact]
    public void Windows_that_wait_behind_the_game_come_first_and_can_be_shown()
    {
        var menu = Menu(attention: [new("w1", "Launcher", "launcher.exe"), new("w2", "", "updater.exe")]);
        Assert.Equal(["windows", "game", "sound", "network", "leave", "power"], Tiles(menu));
        Assert.Equal(("windows", "2", true), (menu.FocusedTile!.Id, menu.FocusedTile.Value, menu.FocusedTile.Alert));
        menu.Press(out _);
        Assert.Equal(["show:w1", "show:w2"], Ids(menu));
        Assert.Equal(("Launcher", "launcher.exe"), (menu.Items[0].Label, menu.Items[0].Value));
        Assert.Equal(("updater.exe", ""), (menu.Items[1].Label, menu.Items[1].Value));
        Assert.NotNull(menu.Note);
        Assert.Equal("show:w1", menu.Press(out _));
        // The focus stays on the same row when the list changes under it.
        menu.Move(1);
        menu.Update(new(true, 0.6, false, true, [new("w2", "", "updater.exe")], AllPower));
        Assert.Equal("show:w2", menu.Focused?.Id);
        // With the last window gone its panel closes and the bar is back on its first tile.
        menu.Update(new(true, 0.6, false, true, [], AllPower));
        Assert.True(menu.OnBar);
        Assert.Equal("game", menu.FocusedTile?.Id);
    }

    [Fact]
    public void A_window_turning_up_does_not_take_the_focus_from_a_tile_the_user_went_to()
    {
        var menu = Menu();
        menu.MoveTile(1);
        menu.Update(new(true, 0.6, false, true, [new("w1", "Launcher", "launcher.exe")], AllPower));
        Assert.Equal("sound", menu.FocusedTile?.Id);
        // Untouched, the bar starts on the window that waits.
        var fresh = Menu();
        fresh.Update(new(true, 0.6, false, true, [new("w1", "Launcher", "launcher.exe")], AllPower));
        Assert.Equal("windows", fresh.FocusedTile?.Id);
    }

    [Theory]
    [InlineData(0.6, 1, 0.65), InlineData(0.6, -1, 0.55), InlineData(0.62, 1, 0.65), InlineData(0.62, -1, 0.6), InlineData(0.98, 1, 1.0), InlineData(0.03, -1, 0.0)]
    public void The_volume_moves_in_whole_steps(double from, int direction, double expected)
    {
        var menu = Open(Menu(inGame: false, volume: from), "sound");
        Assert.Equal("volume", menu.Focused?.Id);
        Assert.Equal(expected, menu.Adjust(direction)!.Value, 6);
    }

    [Fact]
    public void The_volume_stops_at_its_ends_and_other_rows_have_nothing_to_adjust()
    {
        Assert.Null(Open(Menu(inGame: false, volume: 1), "sound").Adjust(1));
        Assert.Null(Open(Menu(inGame: false, volume: 0), "sound").Adjust(-1));
        Assert.Null(Open(Menu(), "game").Adjust(1));
        Assert.Null(Open(Menu(inGame: false), "sound").Adjust(0));
        // Muted at full volume: louder takes the mute off.
        Assert.Equal(1.0, Open(Menu(inGame: false, volume: 1, muted: true), "sound").Adjust(1));
        Assert.Equal(0.0, Open(Menu(inGame: false, volume: 1, muted: true), "sound").Level(new("volume", "", "", QuickKind.Volume)));
    }

    [Fact]
    public void A_tile_that_only_informs_does_nothing_when_pressed()
    {
        var menu = Menu(inGame: false, volume: null);
        Assert.Equal("network", menu.FocusedTile?.Id);
        Assert.Null(menu.Press(out var handled));
        Assert.False(handled);
        Assert.True(menu.OnBar);
    }

    [Fact]
    public void Shutting_down_takes_three_deliberate_steps_and_no_is_first()
    {
        var menu = Open(Menu(), "power");
        Assert.Equal(["sleep", "restart", "shutDown"], Ids(menu));
        menu.Move(1);
        menu.Move(1);
        Assert.Null(menu.Press(out _));
        Assert.Equal("shutDown", menu.Page);
        Assert.Equal("Shut down the PC now?", menu.Question);
        Assert.Equal(["no", "yes"], Ids(menu));
        Assert.Equal("Save your game first.", menu.Note);
        Assert.Equal("power", menu.FocusedTile?.Id);
        // Pressing again by habit lands on "no".
        Assert.Null(menu.Press(out _));
        Assert.Equal("power", menu.Page);
        Assert.Equal("shutDown", menu.Focused?.Id);
        menu.Press(out _);
        menu.Move(1);
        Assert.Equal("shutDown", menu.Press(out var handled));
        Assert.True(handled);
        Assert.True(menu.OnBar);
        // From home there is no game to save.
        var home = Open(Menu(inGame: false), "power");
        home.Move(1);
        home.Press(out _);
        Assert.Equal("restart", home.Page);
        Assert.Null(home.Note);
    }

    [Fact]
    public void Sleep_needs_no_question_and_back_leaves_step_by_step()
    {
        var menu = Open(Menu(inGame: false), "power");
        Assert.Equal("sleep", menu.Press(out _));
        Assert.True(menu.Back());
        Assert.True(menu.OnBar);
        Assert.Equal("power", menu.FocusedTile?.Id);
        Assert.False(menu.Back());
    }

    [Fact]
    public void A_host_with_only_some_power_actions_shows_only_those()
    {
        var menu = Open(Menu(inGame: false, power: ["sleep"]), "power");
        Assert.Equal(["sleep"], Ids(menu));
        // The Host's offer can change under an open panel.
        menu.Update(new(false, 0.6, false, true, [], []));
        Assert.True(menu.OnBar);
        Assert.DoesNotContain("power", Tiles(menu));
    }
}

public class CollectionTests
{
    private static HomeGame Game(string id, string collections = "", bool installed = true, bool keepShell = false) =>
        new(id, id, installed, 0, null, Collections: collections, KeepShell: keepShell);

    [Fact]
    public void Collections_become_filters_after_the_usual_ones()
    {
        HomeGame[] games = [Game("a", "Favorites\nCo-op"), Game("b", "Co-op"), Game("c", installed: false), Game("d", "Árcade")];
        Assert.Equal(["Favorites", "Árcade", "Co-op"], LibraryView.Collections(games));
        var filters = LibraryView.Filters(games);
        Assert.Equal(["all", "installed", "notInstalled", "c:Favorites", "c:Árcade", "c:Co-op"], filters.Select(f => f.Id));
        Assert.Equal(2, filters.Single(f => f.Id == "c:Co-op").Count);
        Assert.Equal(["a", "b"], LibraryView.Pick(games, "c:Co-op", LibrarySort.Name).Select(g => g.Id));
        Assert.Equal(["a"], LibraryView.Pick(games, "c:favorites", LibrarySort.Name).Select(g => g.Id));
        Assert.Empty(LibraryView.Pick(games, "c:Nothing", LibrarySort.Name));
    }

    [Fact]
    public void Games_with_the_same_facts_are_equal_whatever_list_they_came_from()
    {
        Assert.Equal(Game("a", "Favorites\nCo-op"), Game("a", "Favorites\nCo-op"));
        Assert.NotEqual(Game("a", "Favorites"), Game("a"));
        Assert.Empty(Game("a").InCollections);
    }

    [Fact]
    public void A_games_options_offer_favorites_every_collection_a_new_one_and_its_setting()
    {
        var rows = GameOptions.For(Game("a", "Co-op", keepShell: true), ["Co-op", "Racing"]);
        Assert.Equal(["c:Favorites", "c:Co-op", "c:Racing", "new", "keepShell"], rows.Select(r => r.Id));
        Assert.Equal(["", "In it", "", "", "On"], rows.Select(r => r.Value));
        Assert.All(rows, r => Assert.NotEmpty(r.About));
        // Favorites is not listed twice once a game is in it, and a game that is not installed has no setting for running it.
        Assert.Equal(["c:Favorites", "new"], GameOptions.For(Game("b", "Favorites", installed: false), ["Favorites"]).Select(r => r.Id));
    }

    private static readonly DisplayFacts Screen = new(
        [(1280, 720, 60), (1920, 1080, 60), (1920, 1080, 120), (2560, 1440, 60), (2560, 1440, 144), (3840, 2160, 60), (1920, 1200, 60)], 1920, 1080, 60, false);

    [Fact]
    public void A_games_display_rows_show_what_it_asks_for_and_are_there_only_for_an_installed_game_on_a_host_that_sets_it()
    {
        Assert.DoesNotContain(GameOptions.For(Game("a", ""), []), r => r.Id is GameOptions.Resolution or GameOptions.Refresh or GameOptions.Hdr);
        Assert.DoesNotContain(GameOptions.For(Game("a", "", installed: false), [], display: Screen), r => r.Id == GameOptions.Resolution);
        var plain = GameOptions.For(Game("a", ""), [], display: Screen);
        Assert.Equal(["c:Favorites", "new", "keepShell", "resolution", "refresh", "hdr"], plain.Select(r => r.Id));
        Assert.All(plain.Where(r => r.Id is GameOptions.Resolution or GameOptions.Refresh or GameOptions.Hdr), r => Assert.Equal("As it is", r.Value));
        var asked = GameOptions.For(Game("a", "") with { Display = new(2560, 1440, 144, false) }, [], display: Screen);
        Assert.Equal(["2560 × 1440", "144 Hz", "Off"], asked.Where(r => r.Id is GameOptions.Resolution or GameOptions.Refresh or GameOptions.Hdr).Select(r => r.Value));
        // A display without HDR has no row for it.
        Assert.DoesNotContain(GameOptions.For(Game("a", ""), [], display: Screen with { Hdr = null }), r => r.Id == GameOptions.Hdr);
    }

    [Fact]
    public void Sizes_come_largest_first_and_rates_are_those_of_the_size_the_game_will_run_at()
    {
        Assert.Equal([null, (3840, 2160), (2560, 1440), (1920, 1200), (1920, 1080), (1280, 720)], GameOptions.Sizes(Screen));
        // No size asked for: the rates of the size that is set now.
        Assert.Equal([null, 120, 60], GameOptions.Rates(Screen, null));
        Assert.Equal([null, 144, 60], GameOptions.Rates(Screen, new(2560, 1440)));
        Assert.Equal([null], GameOptions.Rates(Screen, new(800, 600)));
    }

    [Fact]
    public void Another_size_keeps_the_rate_only_where_the_display_lists_it_there()
    {
        var wish = new GameWish(2560, 1440, 144, true);
        Assert.Equal(new GameWish(3840, 2160, null, true), GameOptions.WithSize(wish, (3840, 2160), Screen));
        Assert.Equal(new GameWish(2560, 1440, 60), GameOptions.WithSize(new(1920, 1080, 60), (2560, 1440), Screen));
        // Back to the size as it is: 144 is not listed at 1920 x 1080.
        Assert.Equal(new GameWish(Hdr: true), GameOptions.WithSize(wish, null, Screen));
        Assert.Equal(new GameWish(1280, 720), GameOptions.WithSize(null, (1280, 720), Screen));
    }

    [Fact]
    public void Hdr_goes_round_as_it_is_on_off()
    {
        var wish = GameOptions.WithNextHdr(null);
        Assert.True(wish.Hdr);
        Assert.False((wish = GameOptions.WithNextHdr(wish)).Hdr);
        Assert.True((wish = GameOptions.WithNextHdr(wish)).Empty);
        Assert.Equal(new GameWish(1920, 1080, 60, true), GameOptions.WithNextHdr(new(1920, 1080, 60)));
    }

    [Fact]
    public void The_game_page_offers_collections_only_where_the_host_keeps_them()
    {
        Assert.DoesNotContain(GameActions.For(Game("a"), []), a => a.Id == GameActions.Options);
        Assert.Contains(GameActions.For(Game("a"), [], choices: true), a => a.Id == GameActions.Options);
        Assert.Contains("Favorite", GameActions.For(Game("a", "Favorites"), [], choices: true).Single(a => a.Id == GameActions.Options).Label);
    }
}

public class SeveralStoresUiTests
{
    private static HomeGame Entry(string id, string title, bool installed = true, params GameCopy[] copies) =>
        new(id, title, installed, 0, null, installed ? "ready" : "notInstalled", Store: id.Split(':')[0], Copies: copies.Length == 0 ? "" : HomeGame.CopiesText(copies));

    private static readonly GameCopy Gog = new("gog:2", "gog", true, "ready"), Epic = new("epic:3", "epic", false, "notInstalled"), Steam = new("steam:1", "steam", false, "notInstalled");

    [Fact]
    public void A_game_knows_its_copies_and_answers_to_each_of_their_ids()
    {
        var game = Entry("gog:2", "Hollow Harbor", true, Steam, Gog, Epic);
        Assert.Equal([Steam, Gog, Epic], game.CopyList);
        Assert.True(game.Is("gog:2") && game.Is("steam:1") && game.Is("epic:3"));
        Assert.False(game.Is("steam:2"));
        Assert.Equal(["gog", "steam", "epic"], game.Stores);
        Assert.Equal("GOG  ·  also in Steam, Epic Games", Texts.Stores(game));
        // Two games with the same copies are the same to a screen, so nothing is drawn again for them.
        Assert.Equal(game, Entry("gog:2", "Hollow Harbor", true, Steam, Gog, Epic));
        Assert.NotEqual(game, Entry("gog:2", "Hollow Harbor", true, Steam, Gog));

        var alone = Entry("steam:9", "Iron Circuit");
        Assert.Empty(alone.CopyList);
        Assert.True(alone.Is("steam:9"));
        Assert.Equal(["steam"], alone.Stores);
        Assert.Equal("Steam", Texts.Stores(alone));
        Assert.Equal("Added by you", Texts.Stores(Entry("manual:ab", "Pixel Kart")));
    }

    [Fact]
    public void The_store_picker_is_offered_only_for_a_game_in_several_stores_and_says_which_copy_is_what()
    {
        var game = Entry("gog:2", "Hollow Harbor", true, Steam, Gog, Epic);
        Assert.Equal("Store  ·  GOG", GameActions.For(game, []).Single(a => a.Id == GameActions.Copies).Label);
        Assert.DoesNotContain(GameActions.For(Entry("steam:9", "Iron Circuit"), []), a => a.Id == GameActions.Copies);
        Assert.Equal([("Steam", "Not installed"), ("GOG", "Shown  ·  Installed"), ("Epic Games", "Not installed")], GameActions.CopyRows(game).Select(r => (r.Label, r.Value)));
    }

    [Fact]
    public void Actions_follow_what_each_store_can_do()
    {
        static string[] Labels(HomeGame game, params string[] features) => [.. GameActions.For(game, features).Select(a => a.Label)];
        // Steam installs when asked. The others show the game in their own program, and the labels say so.
        Assert.Equal(["Install", "Achievements", "Store page in Steam", "Community hub in Steam"], Labels(Entry("steam:1", "A", false), "install", "achievements"));
        Assert.Equal(["Install with GOG Galaxy"], Labels(Entry("gog:1", "A", false), "ownedGames", "install"));
        Assert.Equal(["Start", "Remove from this PC with the Epic Games Launcher"], Labels(Entry("epic:1", "A"), "install"));
        // Stores that only know what is installed offer starting, and nothing they cannot do.
        foreach (var store in new[] { "xbox", "ea", "ubisoft", "battlenet" }) Assert.Equal(["Start"], Labels(Entry(store + ":1", "A")));
        // What the user added themselves can be taken off the list again.
        Assert.Equal(["Start", "Take off my list"], Labels(Entry("manual:1", "A"), "userList"));
        Assert.Equal("GOG Galaxy shows the game. Install it there.", Texts.Asked("gog", install: true));
        Assert.Equal("The Epic Games Launcher shows your library. Remove the game there.", Texts.Asked("epic", install: false));
        Assert.Equal("Steam was asked to remove it.", Texts.Asked("steam", install: false));
    }

    [Fact]
    public void Corrections_are_offered_where_the_host_takes_them()
    {
        var merged = Entry("gog:2", "Hollow Harbor", true, Steam, Gog);
        var alone = Entry("steam:9", "Iron Circuit");
        Assert.Equal(["c:Favorites", "new", "keepShell"], GameOptions.For(merged, []).Select(r => r.Id));
        Assert.Equal(["c:Favorites", "new", "keepShell", "separate", "sameAs"], GameOptions.For(merged, [], matching: true).Select(r => r.Id));
        // A game that only one store has cannot be taken apart, but it can be joined.
        Assert.Equal(["c:Favorites", "new", "keepShell", "sameAs"], GameOptions.For(alone, [], matching: true).Select(r => r.Id));
        Assert.Contains("GOG copy", GameOptions.For(merged, [], matching: true).Single(r => r.Id == "separate").About);
    }

    [Fact]
    public void The_same_game_is_looked_for_among_other_stores_entries_with_a_name_alike()
    {
        var game = Entry("gog:2", "Harbor", true, Steam, Gog);
        HomeGame[] all =
        [
            game, Entry("epic:1", "Harbor Town Stories"), Entry("epic:2", "Harbor (2019)"), Entry("epic:3", "The Iron Circuit"), Entry("steam:5", "Harbor"),
            Entry("gog:8", "Harbor Remastered"), Entry("xbox:1", "HARBOR"), Entry("epic:9", "Hárbor: Definitive Edition", true, new GameCopy("epic:9", "epic", true, "ready"), new GameCopy("xbox:4", "xbox", true, "ready")),
        ];
        // No entry that shares a store with this one, none without a word in common, and the closest names first.
        Assert.Equal(["xbox:1", "epic:2", "epic:9", "epic:1"], GameOptions.SameAsCandidates(game, all).Select(g => g.Id));
        Assert.Empty(GameOptions.SameAsCandidates(Entry("gog:7", "The Edition of A"), all));
        Assert.Single(GameOptions.SameAsCandidates(game, all, most: 1));
    }
}

public class StoreSettingsTests
{
    private static readonly IReadOnlyList<string> OnOff = ["on", "off"];

    private static IReadOnlyList<SettingItem> Stores(bool programs, params StoreState[] stores) => SettingsModel.Build(new(new UiSettings(),
        new Dictionary<string, (string, IReadOnlyList<string>)> { ["gog.launch"] = ("direct", ["direct", "galaxy"]), ["stores.artDownload"] = ("on", OnOff) },
        stores, null, "0.4.0", null, false, true, "GameBase", programs)).Single(g => g.Id == "stores").Items;

    [Fact]
    public void Every_store_that_was_found_has_a_row_and_the_rest_are_named_in_one()
    {
        var rows = Stores(true,
            new StoreState("steam", true, false, "notSignedIn", 12, ["ownedGames", "install"]), new StoreState("gog", true, true, null, 5, ["ownedGames", "install", "playtime"]),
            new StoreState("epic", true, true, null, 2, []), new StoreState("xbox", true, true, null, 0, []), new StoreState("ea", false, true, null, 0, []),
            new StoreState("ubisoft", false, true, null, 1, []), new StoreState("battlenet", true, true, null, 0, []), new StoreState("manual", true, true, null, 3, ["userList"]));
        Assert.Equal(["steam.status", "steam.key", "store.gog", "store.epic", "store.ubisoft", "store.battlenet", "host.gog.launch", "host.stores.artDownload", "stores.missing", "programs.add"],
            rows.Select(r => r.Id));
        Assert.Equal(("5 games", "1 game", "No games"), (rows.Single(r => r.Id == "store.gog").Value, rows.Single(r => r.Id == "store.ubisoft").Value, rows.Single(r => r.Id == "store.battlenet").Value));
        // The Xbox app is part of Windows: without a game of its own it counts as not there.
        Assert.Equal("Xbox, EA", rows.Single(r => r.Id == "stores.missing").Value);
        Assert.Contains("read from GOG Galaxy", rows.Single(r => r.Id == "store.gog").About);
        Assert.Contains("Legendary installed and signed in", rows.Single(r => r.Id == "store.epic").About);
        Assert.Equal(("Directly", "galaxy"), (rows.Single(r => r.Id == "host.gog.launch").Value, rows.Single(r => r.Id == "host.gog.launch").Next));
        Assert.Equal("3 games added", rows.Single(r => r.Id == "programs.add").Value);
        Assert.All(rows, r => Assert.NotEmpty(r.About));
    }

    [Fact]
    public void A_stores_row_says_what_is_missing_for_the_whole_library()
    {
        var rows = Stores(false, new StoreState("gog", false, true, null, 1, []), new StoreState("epic", true, false, "notSignedIn", 1, ["ownedGames"]), new StoreState("manual", true, true, null, 0, ["userList"]));
        Assert.Contains("With GOG Galaxy installed and signed in", rows.Single(r => r.Id == "store.gog").About);
        Assert.Contains("legendary auth", rows.Single(r => r.Id == "store.epic").About);
        // Where the Host cannot list programs, adding one is not offered.
        Assert.DoesNotContain(rows, r => r.Id is "programs.add" or "stores.missing");

        rows = Stores(false, new StoreState("gog", true, true, "notSignedIn", 0, ["ownedGames"]), new StoreState("epic", true, true, null, 0, ["ownedGames"]));
        Assert.Contains("start GOG Galaxy on the desktop once and sign in", rows.Single(r => r.Id == "store.gog").About);
        Assert.Contains("listed by Legendary", rows.Single(r => r.Id == "store.epic").About);
        // Covers are only worth a setting once one of the two stores has a game.
        Assert.DoesNotContain(rows, r => r.Id == "host.stores.artDownload");
    }
}
