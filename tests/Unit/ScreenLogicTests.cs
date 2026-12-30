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
