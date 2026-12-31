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

    [Fact]
    public void Over_a_game_the_way_back_comes_first()
    {
        var menu = Menu();
        Assert.Equal(["back", "close", "volume", "network", "leave", "power"], Ids(menu));
        Assert.Equal("back", menu.Focused?.Id);
        Assert.Equal("back", menu.Press(out var handled));
        Assert.True(handled);
        Assert.Equal("The game keeps running", menu.Items.Single(i => i.Id == "leave").Value);
    }

    [Fact]
    public void Only_what_this_pc_offers_is_shown()
    {
        Assert.Equal(["network", "leave"], Ids(Menu(inGame: false, volume: null, power: [])));
        Assert.Equal(["volume", "network", "leave", "power"], Ids(Menu(inGame: false)));
        Assert.Equal("No connection", Menu(online: false).Items.Single(i => i.Id == "network").Value);
        Assert.Equal("Muted", Menu(muted: true).Items.Single(i => i.Id == "volume").Value);
    }

    [Fact]
    public void Windows_that_wait_behind_the_game_can_be_shown()
    {
        var menu = Menu(attention: [new("w1", "Launcher", "launcher.exe"), new("w2", "", "updater.exe")]);
        Assert.Equal(["back", "close", "show:w1", "show:w2", "volume", "network", "leave", "power"], Ids(menu));
        Assert.Equal("Show: Launcher", menu.Items[2].Label);
        Assert.Equal("Show: updater.exe", menu.Items[3].Label);
        menu.Move(1);
        menu.Move(1);
        Assert.Equal("show:w1", menu.Press(out _));
        // The focus stays on the same row when the list changes under it, and moves to the top when its row is gone.
        menu.Move(1);
        menu.Update(new(true, 0.6, false, true, [new("w2", "", "updater.exe")], AllPower));
        Assert.Equal("show:w2", menu.Focused?.Id);
        menu.Update(new(true, 0.6, false, true, [], AllPower));
        Assert.Equal("back", menu.Focused?.Id);
    }

    [Theory]
    [InlineData(0.6, 1, 0.65), InlineData(0.6, -1, 0.55), InlineData(0.62, 1, 0.65), InlineData(0.62, -1, 0.6), InlineData(0.98, 1, 1.0), InlineData(0.03, -1, 0.0)]
    public void The_volume_moves_in_whole_steps(double from, int direction, double expected)
    {
        var menu = Menu(inGame: false, volume: from);
        Assert.Equal("volume", menu.Focused?.Id);
        Assert.Equal(expected, menu.Adjust(direction)!.Value, 6);
    }

    [Fact]
    public void The_volume_stops_at_its_ends_and_other_rows_have_nothing_to_adjust()
    {
        Assert.Null(Menu(inGame: false, volume: 1).Adjust(1));
        Assert.Null(Menu(inGame: false, volume: 0).Adjust(-1));
        Assert.Null(Menu().Adjust(1));
        Assert.Null(Menu(inGame: false).Adjust(0));
        // Muted at full volume: louder takes the mute off.
        Assert.Equal(1.0, Menu(inGame: false, volume: 1, muted: true).Adjust(1));
    }

    [Fact]
    public void Rows_that_only_inform_do_nothing_when_pressed()
    {
        var menu = Menu(inGame: false, volume: null);
        Assert.Equal("network", menu.Focused?.Id);
        Assert.Null(menu.Press(out var handled));
        Assert.False(handled);
    }

    [Fact]
    public void Shutting_down_takes_three_deliberate_steps_and_no_is_first()
    {
        var menu = Menu();
        while (menu.Move(1)) { }
        Assert.Equal("power", menu.Focused?.Id);
        Assert.Null(menu.Press(out _));
        Assert.Equal("power", menu.Page);
        Assert.Equal(["sleep", "restart", "shutDown", "no"], Ids(menu));
        menu.Move(1);
        menu.Move(1);
        Assert.Null(menu.Press(out _));
        Assert.Equal("shutDown", menu.Page);
        Assert.Equal("Shut down the PC now?", menu.Question);
        Assert.Equal(["no", "yes"], Ids(menu));
        Assert.Equal("Save your game first", menu.Items[1].Value);
        // Pressing again by habit lands on "no".
        Assert.Null(menu.Press(out _));
        Assert.Equal("power", menu.Page);
        Assert.Equal("shutDown", menu.Focused?.Id);
        menu.Press(out _);
        menu.Move(1);
        Assert.Equal("shutDown", menu.Press(out var handled));
        Assert.True(handled);
        Assert.Equal("main", menu.Page);
    }

    [Fact]
    public void Sleep_needs_no_question_and_back_leaves_page_by_page()
    {
        var menu = Menu(inGame: false);
        while (menu.Move(1)) { }
        menu.Press(out _);
        Assert.Equal("sleep", menu.Press(out _));
        Assert.True(menu.Back());
        Assert.Equal("main", menu.Page);
        Assert.Equal("power", menu.Focused?.Id);
        Assert.False(menu.Back());
    }

    [Fact]
    public void A_host_with_only_some_power_actions_shows_only_those()
    {
        var menu = Menu(inGame: false, power: ["sleep"]);
        while (menu.Move(1)) { }
        menu.Press(out _);
        Assert.Equal(["sleep", "no"], Ids(menu));
        // The Host's offer can change under an open page.
        menu.Update(new(false, 0.6, false, true, [], []));
        Assert.Equal("main", menu.Page);
        Assert.DoesNotContain("power", Ids(menu));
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

    [Fact]
    public void The_game_page_offers_collections_only_where_the_host_keeps_them()
    {
        Assert.DoesNotContain(GameActions.For(Game("a"), []), a => a.Id == GameActions.Options);
        Assert.Contains(GameActions.For(Game("a"), [], choices: true), a => a.Id == GameActions.Options);
        Assert.Contains("Favorite", GameActions.For(Game("a", "Favorites"), [], choices: true).Single(a => a.Id == GameActions.Options).Label);
    }
}
