using App.Core.Config;
using App.Core.Stores;
using App.Library;
using App.Stores.Steam;
using App.Ui.Logic;

namespace App.Tests.Unit;

public class HiddenGamesTests : IDisposable
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"hidden-{Guid.NewGuid():N}");
    private readonly Clock _clock = new();
    private string PinFile => Path.Combine(_folder, "hidden-pin.json");
    public void Dispose() { if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true); }

    [Theory]
    [InlineData("1234", true)]
    [InlineData("000000", true)]
    [InlineData("12345", false)]
    [InlineData("123", false)]
    [InlineData("1234567", false)]
    [InlineData("12 4", false)]
    [InlineData("abcd", false)]
    [InlineData("１２３４", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void A_pin_is_four_or_six_digits(string? text, bool pin)
    {
        Assert.Equal(pin, PinLock.IsPin(text));
        Assert.Equal(pin, PinEntry.IsPin(text));
    }

    [Fact]
    public void The_pin_is_kept_as_a_hash_between_starts_and_deleting_the_file_resets_it()
    {
        var first = new PinLock(PinFile, _clock);
        Assert.False(first.HasPin);
        Assert.Equal(PinAnswer.NoPin, first.Check("1234"));
        Assert.False(first.Set("12345"));
        Assert.False(File.Exists(PinFile));
        Assert.True(first.Set("482100"));
        Assert.DoesNotContain("482100", File.ReadAllText(PinFile));

        var again = new PinLock(PinFile, _clock);
        Assert.True(again.HasPin);
        Assert.Equal(PinAnswer.Wrong, again.Check("482101"));
        Assert.Equal(PinAnswer.Wrong, again.Check("4821"));
        Assert.Equal(PinAnswer.Right, again.Check("482100"));

        File.Delete(PinFile);
        Assert.False(again.HasPin);
        Assert.Equal(PinAnswer.NoPin, again.Check("482100"));
        Assert.True(again.Set("1111"));
        Assert.Equal(PinAnswer.Right, again.Check("1111"));

        // A file that is not ours is no PIN, and the next one chosen replaces it.
        File.WriteAllText(PinFile, "{ \"salt\": 5, nonsense");
        var broken = new PinLock(PinFile, _clock);
        Assert.False(broken.HasPin);
        Assert.True(broken.Set("2222"));
        Assert.Equal(PinAnswer.Right, new PinLock(PinFile, _clock).Check("2222"));
    }

    [Fact]
    public void Wrong_pins_cost_a_wait_that_grows_and_the_right_one_clears_the_count()
    {
        var pin = new PinLock(null, _clock);
        Assert.True(pin.Set("1234"));
        for (var i = 0; i < PinLock.FreeTries - 1; i++) Assert.Equal(PinAnswer.Wrong, pin.Check("0000"));
        Assert.Equal(0, pin.WaitSeconds);
        Assert.Equal(PinAnswer.Right, pin.Check("1234"));
        for (var i = 0; i < PinLock.FreeTries; i++) Assert.Equal(PinAnswer.Wrong, pin.Check("0000"));
        Assert.Equal(30, pin.WaitSeconds);
        Assert.Equal(PinAnswer.Wait, pin.Check("1234"));
        _clock.Now += TimeSpan.FromSeconds(30);
        Assert.Equal(PinAnswer.Wrong, pin.Check("0000"));
        Assert.Equal(60, pin.WaitSeconds);
        _clock.Now += TimeSpan.FromSeconds(60);
        for (var i = 0; i < 20; i++)
        {
            Assert.Equal(PinAnswer.Wrong, pin.Check("0000"));
            Assert.InRange(pin.WaitSeconds, 1, 900);
            _clock.Now += TimeSpan.FromSeconds(900);
        }
        Assert.Equal(PinAnswer.Right, pin.Check("1234"));
        Assert.Equal(PinAnswer.Wrong, pin.Check("0000"));
        Assert.Equal(0, pin.WaitSeconds);
    }

    [Fact]
    public void What_the_host_refuses_is_said_in_words()
    {
        Assert.Equal("That is not the PIN.", PinEntry.Refusal("wrong-pin: Not the PIN"));
        Assert.Equal("Too many wrong PINs. Try again in 30 seconds.", PinEntry.Refusal("wait: 30"));
        Assert.Equal("Too many wrong PINs. Try again in 15 minutes.", PinEntry.Refusal("wait: 900"));
        Assert.Equal("Too many wrong PINs. Try again in 2 minutes.", PinEntry.Refusal("wait: 91"));
        Assert.Contains("30 seconds", PinEntry.Refusal("wait: soon"));
        Assert.Equal("A PIN is 4 or 6 digits.", PinEntry.Refusal("invalid: A PIN is four or six digits"));
        Assert.Contains("not available", PinEntry.Refusal("Connection to the host was lost"));
    }

    [Fact]
    public void A_games_hidden_mark_has_three_states_and_is_kept()
    {
        var file = Path.Combine(_folder, "games.json");
        var choices = new GameChoices(file);
        Assert.Null(choices.For("steam:620").Hidden);
        Assert.True(choices.SetHidden("steam:620", true));
        Assert.True(choices.SetHidden("steam:440", false));
        Assert.True(choices.SetCollection("steam:620", "Co-op", true));
        var again = new GameChoices(file);
        Assert.True(again.For("steam:620").Hidden);
        Assert.False(again.For("steam:440").Hidden);
        Assert.Equal(["Co-op"], again.For("steam:620").Collections);
        Assert.True(again.SetHidden("steam:440", null));
        Assert.True(again.SetHidden("steam:620", null));
        var text = File.ReadAllText(file);
        Assert.DoesNotContain("steam:440", text);
        Assert.DoesNotContain("hidden", text);
    }

    private const string Storage = """
        [["user-collections.favorite",{"key":"user-collections.favorite","timestamp":1,"value":"{\"id\":\"favorite\",\"name\":\"Favorites\",\"added\":[440],\"removed\":[]}","version":"3"}],
         ["user-collections.hidden",{"key":"user-collections.hidden","timestamp":1780000000,"value":"{\"id\":\"hidden\",\"name\":\"Hidden\",\"added\":[620,730,1091500,0,-4,\"12\",4294967296],\"removed\":[730]}","version":"9","conflictResolutionMethod":"custom","strMethodId":"union-collections"}],
         ["user-collections.uc-AbC",{"key":"user-collections.uc-AbC","timestamp":2,"is_deleted":true,"version":"10"}],
         ["showcases-version",{"key":"showcases-version","timestamp":2,"value":"2","version":"1"}], "odd", ["one"], [1, 2]]
        """;

    [Fact]
    public void Steams_hidden_collection_is_read_from_its_mirror_of_the_synced_store()
    {
        Assert.Equal([620u, 1091500u], SteamFiles.HiddenFromCloudStorage(Storage)!.Order());
        // The file is there and names no hidden collection: nothing is hidden, which is an answer.
        Assert.Empty(SteamFiles.HiddenFromCloudStorage("[]")!);
        Assert.Empty(SteamFiles.HiddenFromCloudStorage("""[["user-collections.hidden",{"key":"user-collections.hidden","is_deleted":true}]]""")!);
        Assert.Empty(SteamFiles.HiddenFromCloudStorage("""[["user-collections.hidden",{"value":"{\"id\":\"hidden\"}"}]]""")!);
        // Anything that is not that file is no answer.
        foreach (var text in new[] { "", "{}", "not json", "[[\"user-collections.hidden\",{\"value\":\"{broken\"}]]", "[[[[[[[[[[[[[[[[[[[[1]]]]]]]]]]]]]]]]]]]]" })
            Assert.Null(SteamFiles.HiddenFromCloudStorage(text));
    }

    [Fact]
    public void The_older_file_is_only_asked_when_the_newer_one_is_missing()
    {
        var user = new SteamUser(SteamFiles.FirstPersonId + 77, "a", "A", true, null);
        var files = new SteamFiles(_folder);
        Assert.Null(files.HiddenApps(user));

        var old = Path.Combine(_folder, "userdata", "77", "7", "remote");
        Directory.CreateDirectory(old);
        File.WriteAllText(Path.Combine(old, "sharedconfig.vdf"), """
            "UserRoamingConfigStore" { "Software" { "Valve" { "Steam" { "apps" {
                "400" { "hidden" "1" "tags" { "0" "favorite" } }
                "410" { "hidden" "0" }
                "420" { "tags" { "0" "Puzzle" } }
            } } } } }
            """);
        Assert.Equal([400u], files.HiddenApps(user)!);

        var current = Path.Combine(_folder, "userdata", "77", "config", "cloudstorage");
        Directory.CreateDirectory(current);
        File.WriteAllText(Path.Combine(current, "cloud-storage-namespace-1.json"), Storage);
        Assert.Equal([620u, 1091500u], files.HiddenApps(user)!.Order());
        // Another account's folder says nothing about this one.
        Assert.Null(files.HiddenApps(user with { SteamId = SteamFiles.FirstPersonId + 78 }));
        // A newer file that can't be understood falls back to the older one, not to "nothing is hidden".
        File.WriteAllText(Path.Combine(current, "cloud-storage-namespace-1.json"), "{ half");
        Assert.Equal([400u], files.HiddenApps(user)!);
    }

    private static LibraryGame Copy(string store, string id, string title = "Harbor") =>
        new(new Game { Store = store, StoreGameId = id, Title = title, Installed = true }, GameArt.None, true);

    [Fact]
    public void The_users_word_about_any_copy_decides_and_otherwise_the_store_does()
    {
        LibraryGame[] games = [Copy("steam", "1"), Copy("gog", "2"), Copy("steam", "3", "Other")];
        var choices = new Dictionary<string, GameChoice>();
        GameChoice Choice(string id) => choices.GetValueOrDefault(id, GameChoice.None);
        string? Harbor(Func<LibraryGame, bool>? store) => MergedLibrary.Build(games, Choice, store).Single(g => g.Copies.Count == 2).HiddenBy;

        Assert.Null(Harbor(null));
        Assert.Null(Harbor(_ => false));
        // Hidden in Steam: the whole entry is, GOG copy included, and the other game is not.
        Assert.Equal("steam", Harbor(g => g.Id == "steam:1"));
        Assert.False(MergedLibrary.Build(games, Choice, g => g.Id == "steam:1").Single(g => g.Copies.Count == 1).Hidden);
        // The user's "show it" beats the store, and the user's "hide it" beats everything.
        choices["gog:2"] = GameChoice.None with { Hidden = false };
        Assert.Null(Harbor(g => g.Id == "steam:1"));
        choices["steam:1"] = GameChoice.None with { Hidden = true };
        Assert.Equal(MergedLibrary.HiddenByUser, Harbor(_ => false));
        // Without a Host that keeps a PIN, nothing is ever marked by a store.
        choices.Clear();
        Assert.Null(Harbor(null));
    }

    private static HomeGame Game(string id, string hiddenBy = "", string collections = "", bool installed = true) =>
        new(id, id, installed, 0, null, Collections: collections, HiddenBy: hiddenBy);

    [Fact]
    public void Hidden_games_show_under_their_own_filter_and_nowhere_else()
    {
        HomeGame[] games = [Game("a", collections: "Co-op"), Game("b", "user", "Co-op\nSecret"), Game("c", "steam", installed: false), Game("d", installed: false)];
        var filters = LibraryView.Filters(games);
        Assert.Equal(["all:2", "installed:1", "notInstalled:1", "c:Co-op:1", "hidden:2"], filters.Select(f => $"{f.Id}:{f.Count}"));
        Assert.Equal("Hidden", filters[^1].Label);
        Assert.Equal(["a", "d"], LibraryView.Pick(games, LibraryView.All, LibrarySort.Name).Select(g => g.Id));
        Assert.Equal(["a"], LibraryView.Pick(games, "c:Co-op", LibrarySort.Name).Select(g => g.Id));
        Assert.Equal(["d"], LibraryView.Pick(games, LibraryView.NotInstalled, LibrarySort.Name).Select(g => g.Id));
        Assert.Equal(["b", "c"], LibraryView.Pick(games, LibraryView.Hidden, LibrarySort.Name).Select(g => g.Id));
        // The search finds a hidden game only from inside the hidden filter.
        Assert.Empty(LibraryView.Pick(games, LibraryView.All, LibrarySort.Name, "b"));
        Assert.Equal(["b"], LibraryView.Pick(games, LibraryView.Hidden, LibrarySort.Name, "b").Select(g => g.Id));
        // A collection that only hidden games are in is not offered.
        Assert.Equal(["Co-op"], LibraryView.Collections(games));
        // Locked, the UI is sent no hidden game, and no such filter exists.
        Assert.DoesNotContain(LibraryView.Filters([.. games.Where(g => !g.Hidden)]), f => f.Id == LibraryView.Hidden);
    }

    [Fact]
    public void A_games_page_offers_to_hide_it_or_to_show_it_again_and_says_who_hid_it()
    {
        Assert.DoesNotContain(GameOptions.For(Game("a"), []), r => r.Id == GameOptions.Hide);
        var hide = GameOptions.For(Game("a"), [], hiding: true).Single(r => r.Id == GameOptions.Hide);
        Assert.Equal(("Hide this game", ""), (hide.Label, hide.Value));
        Assert.Contains("PIN", hide.About);
        var mine = GameOptions.For(Game("a", "user"), [], hiding: true).Single(r => r.Id == GameOptions.Hide);
        Assert.Equal(("Show this game again", "Hidden"), (mine.Label, mine.Value));
        var steams = GameOptions.For(Game("a", "steam"), [], hiding: true).Single(r => r.Id == GameOptions.Hide);
        Assert.Equal("Hidden in Steam", steams.Value);
        Assert.Contains("In Steam itself it stays hidden", steams.About);
        // A game that is not installed can be hidden too.
        Assert.Contains(GameOptions.For(Game("a", installed: false), [], hiding: true), r => r.Id == GameOptions.Hide);
    }

    [Fact]
    public void The_menu_offers_hidden_games_from_the_home_screen_only_and_hands_the_press_on()
    {
        var menu = new QuickMenuModel();
        menu.Update(new(false, null, false, true, [], []));
        Assert.DoesNotContain(menu.Items, i => i.Id == "hidden");
        menu.Update(new(true, null, false, true, [], [], HiddenGames: true));
        Assert.DoesNotContain(menu.Items, i => i.Id == "hidden");
        menu.Update(new(false, null, false, true, [], [], HiddenGames: true));
        Assert.Equal(["network", "hidden", "leave"], menu.Items.Select(i => i.Id));
        Assert.True(menu.Move(1));
        Assert.Equal("hidden", menu.Press(out var handled));
        Assert.True(handled);
        Assert.Equal("main", menu.Page);
    }

    [Fact]
    public void Settings_offer_the_pin_where_the_host_keeps_one()
    {
        SettingsState state = new(new UiSettings(), null, [], null, "1.0", null, false, false, "GameBase");
        Assert.DoesNotContain(SettingsModel.Build(state).SelectMany(g => g.Items), i => i.Id == "hidden.pin");
        var row = SettingsModel.Build(state with { HiddenGames = true }).SelectMany(g => g.Items).Single(i => i.Id == "hidden.pin");
        Assert.Equal(SettingKind.Action, row.Kind);
        Assert.Contains("hidden-pin.json", row.About);
    }
}
