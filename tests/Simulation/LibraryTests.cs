using System.Runtime.CompilerServices;
using App.Core.Diagnostics;
using App.Core.Stores;
using App.Library;

namespace App.Tests.Simulation;

public sealed class LibraryTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gm-lib-").FullName;
    private readonly ManualTime _time = new();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private string DbPath => Path.Combine(_folder, "library.db");

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static Game G(string store, string id, string title, bool installed = true, int minutes = 0, long played = 0) => new()
    {
        Store = store, StoreGameId = id, Title = title, Installed = installed, State = installed ? InstallState.Ready : InstallState.NotInstalled,
        InstallDir = installed ? $"/games/{id}" : null, PlaytimeMinutes = minutes, LastPlayed = played == 0 ? null : DateTimeOffset.FromUnixTimeSeconds(played),
    };

    private sealed class FakeStore(string id) : IStoreProvider, IStoreArt, IStoreAchievements, IStoreFriends
    {
        public List<Game> Installed { get; set; } = [];
        public List<Game> OwnedGames { get; set; } = [];
        public Exception? OwnedFails { get; set; }
        public Exception? InstalledFails { get; set; }
        public bool Hangs { get; set; }
        public ManualResetEventSlim Released { get; } = new();
        public Dictionary<string, GameArt> Art { get; } = [];
        public Dictionary<string, GameArt> Downloadable { get; } = [];
        public StoreAnswer<IReadOnlyList<Achievement>> Achievements { get; set; } = StoreProblem.NotSignedIn;
        public StoreAnswer<IReadOnlyList<Friend>> Friends { get; set; } = StoreProblem.NotSignedIn;
        public int AchievementCalls, FriendCalls;

        public string Id => id;
        public StoreFeatures Features => StoreFeatures.OwnedGames | StoreFeatures.Friends | StoreFeatures.Achievements;

        public async IAsyncEnumerable<Game> GetInstalledAsync([EnumeratorCancellation] CancellationToken ct)
        {
            if (Hangs) Released.Wait(CancellationToken.None);
            await Task.Yield();
            if (InstalledFails is not null) throw InstalledFails;
            foreach (var game in Installed) yield return game;
        }

        public async IAsyncEnumerable<Game> GetOwnedAsync([EnumeratorCancellation] CancellationToken ct)
        {
            await Task.Yield();
            if (OwnedFails is not null) throw OwnedFails;
            foreach (var game in OwnedGames) yield return game;
        }

        public Task<LaunchSession> LaunchAsync(Game game, CancellationToken ct) => Task.FromResult(new LaunchSession { Game = game });
        public Task<GameArt> GetArtAsync(Game game, bool mayDownload, CancellationToken ct) =>
            Task.FromResult(Art.GetValueOrDefault(game.Id) ?? (mayDownload ? Downloadable.GetValueOrDefault(game.Id) : null) ?? GameArt.None);
        public Task<StoreAnswer<IReadOnlyList<Achievement>>> GetAchievementsAsync(Game game, CancellationToken ct) { AchievementCalls++; return Task.FromResult(Achievements); }
        public Task<StoreAnswer<IReadOnlyList<Friend>>> GetFriendsAsync(CancellationToken ct) { FriendCalls++; return Task.FromResult(Friends); }
        public bool OpenChat(Friend friend) => true;
    }

    [Fact]
    public async Task A_friends_picture_is_fetched_once_from_the_stores_own_servers_and_a_new_one_replaces_it()
    {
        using var db = new LibraryDb(null);
        var web = new FakeWeb();
        web.AnswerBytes("avatars.steamstatic.com", [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3]);
        var folder = Directory.CreateTempSubdirectory("gm-avatars-").FullName;
        var service = new LibraryService(db, [], NullLog.Instance, _time) { Avatars = new(folder, new HttpClient(web), NullLog.Instance, _time) };
        var mara = new Friend("steam", "76561197960265729", "Mara", FriendStatus.Online, null, null, "https://avatars.steamstatic.com/abc_full.jpg", null);
        var elsewhere = mara with { Id = "76561197960265730", AvatarUrl = "https://example.com/steamstatic.com/x.jpg" };
        var none = mara with { Id = "76561197960265731", AvatarUrl = null };
        Assert.Null(service.AvatarFile(mara));

        await service.FetchAvatarsAsync([mara, elsewhere, none], Ct);
        var file = service.AvatarFile(mara);
        Assert.True(File.Exists(file));
        Assert.StartsWith(folder, file);
        // Only Steam's picture servers are asked, whatever address a friend's entry names.
        Assert.Equal(["https://avatars.steamstatic.com/abc_full.jpg"], web.Asked);
        Assert.Null(service.AvatarFile(elsewhere));

        await service.FetchAvatarsAsync([mara, none], Ct);
        Assert.Single(web.Asked);
        var changed = mara with { AvatarUrl = "https://avatars.steamstatic.com/def_full.jpg" };
        Assert.Null(service.AvatarFile(changed));
        await service.FetchAvatarsAsync([changed], Ct);
        Assert.NotEqual(file, service.AvatarFile(changed));

        // With downloads turned off, what is here is shown and nothing is asked.
        var quiet = new LibraryService(db, [], NullLog.Instance, _time) { Avatars = new(folder, new HttpClient(web), NullLog.Instance, _time), AvatarDownload = false };
        await quiet.FetchAvatarsAsync([mara with { AvatarUrl = "https://avatars.steamstatic.com/ghi_full.jpg" }], Ct);
        Assert.Equal(2, web.Asked.Count);
        Assert.Equal(file, quiet.AvatarFile(mara));
        Directory.Delete(folder, true);
    }

    // Long enough for a busy test machine to schedule a healthy store; only the test with a hanging store waits this long.
    private LibraryService Service(LibraryDb db, params IStoreProvider[] stores) => new(db, stores, NullLog.Instance, _time) { StoreTimeout = TimeSpan.FromSeconds(3) };

    [Fact]
    public async Task Time_this_program_measured_stays_and_is_not_counted_twice_when_the_store_reports_it_too()
    {
        var gog = new FakeStore("gog") { Installed = [G("gog", "1", "Lanterns")], OwnedGames = [G("gog", "1", "Lanterns", minutes: 100)] };
        var when = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        using (var db = new LibraryDb(DbPath))
        {
            var library = Service(db, gog);
            await library.RefreshInstalledAsync(Ct);
            await library.RefreshOwnedAsync(Ct);
            var changes = 0;
            library.Changed += () => changes++;
            library.AddPlay("gog:1", 25, when);
            library.AddPlay("gog:404", 25, when);
            Assert.Equal(1, changes);
            Assert.Equal((125, when), (library.Find("gog:1")!.Game.PlaytimeMinutes, library.Find("gog:1")!.Game.LastPlayed));
            // The store's files know nothing of it yet. Looking again loses nothing.
            await library.RefreshInstalledAsync(Ct);
            await library.RefreshOwnedAsync(Ct);
            Assert.Equal(125, library.Find("gog:1")!.Game.PlaytimeMinutes);
            // Then the store has counted the same session itself: the number stays, it does not double.
            gog.OwnedGames = [G("gog", "1", "Lanterns", minutes: 126)];
            await library.RefreshOwnedAsync(Ct);
            Assert.Equal(126, library.Find("gog:1")!.Game.PlaytimeMinutes);
        }
        // And it is still there after a restart.
        using var again = new LibraryDb(DbPath);
        var reloaded = Service(again, gog);
        reloaded.Load();
        Assert.Equal((126, when), (reloaded.Find("gog:1")!.Game.PlaytimeMinutes, reloaded.Find("gog:1")!.Game.LastPlayed));
    }

    [Fact]
    public async Task Installed_and_owned_games_merge_and_neither_refresh_loses_what_the_other_found()
    {
        using var db = new LibraryDb(DbPath);
        var steam = new FakeStore("steam")
        {
            Installed = [G("steam", "1", "Installed Name", minutes: 10, played: 500), G("steam", "2", "Family Game")],
            OwnedGames = [G("steam", "1", "Web Name", installed: false, minutes: 90, played: 400), G("steam", "3", "Only Owned", installed: false, minutes: 5)],
        };
        var library = Service(db, steam);
        var changes = 0;
        library.Changed += () => changes++;
        await library.RefreshInstalledAsync(Ct);
        await library.RefreshOwnedAsync(Ct);
        Assert.Equal(2, changes);

        var one = library.Find("steam:1")!;
        Assert.Equal(("Installed Name", true, true, 90, 500L), (one.Game.Title, one.Game.Installed, one.Owned, one.Game.PlaytimeMinutes, one.Game.LastPlayed!.Value.ToUnixTimeSeconds()));
        Assert.Equal((true, false), (library.Find("steam:2")!.Game.Installed, library.Find("steam:2")!.Owned));
        Assert.Equal((false, true, InstallState.NotInstalled), (library.Find("steam:3")!.Game.Installed, library.Find("steam:3")!.Owned, library.Find("steam:3")!.Game.State));

        // Nothing new: nothing changes and nobody is told.
        await library.RefreshInstalledAsync(Ct);
        await library.RefreshOwnedAsync(Ct);
        Assert.Equal(2, changes);

        // Game 1 is uninstalled and game 2 too: the owned one stays, the other one goes.
        steam.Installed = [];
        await library.RefreshInstalledAsync(Ct);
        Assert.Equal(["steam:1", "steam:3"], library.Games.Select(g => g.Id).Order());
        Assert.Equal((false, null, "Installed Name"), (library.Find("steam:1")!.Game.Installed, library.Find("steam:1")!.Game.InstallDir, library.Find("steam:1")!.Game.Title));
        // The account gives a game away (a refund): it leaves the library.
        steam.OwnedGames = [steam.OwnedGames[0]];
        await library.RefreshOwnedAsync(Ct);
        Assert.Equal(["steam:1"], library.Games.Select(g => g.Id));
    }

    [Fact]
    public async Task The_library_is_there_at_once_after_a_restart_from_what_it_remembers()
    {
        var steam = new FakeStore("steam") { Installed = [G("steam", "1", "One", minutes: 7, played: 99) with { Progress = 0.5, State = InstallState.Working, SizeBytes = 123, KeepExplorer = true }] };
        steam.Art["steam:1"] = new("/art/cover.jpg", "/art/hero.jpg", null, null);
        using (var db = new LibraryDb(DbPath))
        {
            var first = Service(db, steam);
            await first.RefreshInstalledAsync(Ct);
            await first.RefreshArtAsync(mayDownload: false, Ct);
        }
        using var again = new LibraryDb(DbPath);
        // The store is not asked at all this time.
        var library = Service(again, new FakeStore("steam") { InstalledFails = new InvalidOperationException() });
        library.Load();
        var game = Assert.Single(library.Games);
        Assert.Equal(steam.Installed[0], game.Game);
        Assert.Equal(new GameArt("/art/cover.jpg", "/art/hero.jpg", null, null), game.Art);

        // A store that is gone from the program takes its games with it.
        var other = Service(again, new FakeStore("gog"));
        other.Load();
        Assert.Empty(other.Games);
    }

    [Fact]
    public async Task A_store_that_throws_or_hangs_costs_only_its_own_answer()
    {
        using var db = new LibraryDb(null);
        var good = new FakeStore("good") { Installed = [G("good", "1", "Fine")], OwnedGames = [G("good", "1", "Fine", installed: false)] };
        var broken = new FakeStore("broken") { InstalledFails = new NullReferenceException("a bug in a store"), OwnedFails = new StoreUnavailableException(StoreProblem.KeyRefused) };
        var stuck = new FakeStore("stuck") { Hangs = true, OwnedFails = new HttpRequestException("boom") };
        var library = Service(db, broken, stuck, good);

        var refresh = library.RefreshInstalledAsync(Ct);
        // The hanging store is given up on after its time; the others are not held up by it.
        await refresh.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        Assert.NotNull(library.Find("good:1"));
        Assert.Empty(library.Problems);
        stuck.Released.Set();

        await library.RefreshOwnedAsync(Ct);
        Assert.Equal(StoreProblem.KeyRefused, library.Problems["broken"]);
        Assert.Equal(StoreProblem.Failed, library.Problems["stuck"]);
        Assert.False(library.Problems.ContainsKey("good"));
        Assert.True(library.Find("good:1")!.Owned);

        // When the store answers again, its problem is gone.
        broken.OwnedFails = null;
        await library.RefreshOwnedAsync(Ct);
        Assert.False(library.Problems.ContainsKey("broken"));
    }

    [Fact]
    public async Task Pictures_are_taken_from_this_pc_first_and_downloaded_only_when_allowed()
    {
        using var db = new LibraryDb(null);
        var store = new FakeStore("steam") { Installed = [G("steam", "1", "Has local"), G("steam", "2", "Needs download")] };
        store.Art["steam:1"] = new("c1", "h1", null, null);
        store.Downloadable["steam:2"] = new("c2", null, null, null);
        var library = Service(db, store);
        await library.RefreshInstalledAsync(Ct);

        await library.RefreshArtAsync(mayDownload: false, Ct);
        Assert.Equal("c1", library.Find("steam:1")!.Art.Cover);
        Assert.True(library.Find("steam:2")!.Art.IsEmpty);
        await library.RefreshArtAsync(mayDownload: true, Ct);
        Assert.Equal("c2", library.Find("steam:2")!.Art.Cover);
        // A refresh of the game list keeps the pictures.
        store.Installed[1] = store.Installed[1] with { PlaytimeMinutes = 5 };
        await library.RefreshInstalledAsync(Ct);
        Assert.Equal((5, "c2"), (library.Find("steam:2")!.Game.PlaytimeMinutes, library.Find("steam:2")!.Art.Cover));
    }

    [Fact]
    public async Task Achievements_and_friends_are_remembered_and_only_asked_for_again_when_old()
    {
        using var db = new LibraryDb(null);
        var store = new FakeStore("steam") { Installed = [G("steam", "1", "One")] };
        var library = Service(db, store);
        await library.RefreshInstalledAsync(Ct);
        var age = TimeSpan.FromMinutes(10);

        Assert.Equal(([], StoreProblem.NotSignedIn, false), await Flat(library.AchievementsAsync("steam:1", age, Ct)));
        IReadOnlyList<Achievement> list = [new("A", "First", "Do it", true, DateTimeOffset.FromUnixTimeSeconds(1000), "https://x/a.jpg", false), new("B", "Second", null, false, null, null, true)];
        store.Achievements = new(list, StoreProblem.None);
        var fresh = await library.AchievementsAsync("steam:1", age, Ct);
        Assert.Equal(list, fresh.List);
        Assert.Equal((StoreProblem.None, true), (fresh.Problem, fresh.Fresh));
        await library.AchievementsAsync("steam:1", age, Ct);
        Assert.Equal(2, store.AchievementCalls);

        // Later the store is unreachable: the remembered list comes back, marked as not fresh, with the reason.
        _time.Advance(TimeSpan.FromMinutes(11).TotalMilliseconds);
        store.Achievements = StoreProblem.Offline;
        var old = await library.AchievementsAsync("steam:1", age, Ct);
        Assert.Equal(list, old.List);
        Assert.Equal((StoreProblem.Offline, false), (old.Problem, old.Fresh));
        Assert.Empty((await library.AchievementsAsync("steam:unknown", age, Ct)).List);

        IReadOnlyList<Friend> friends = [new("steam", "7", "Ana", FriendStatus.Online, "One", "1", "https://x/7.jpg", DateTimeOffset.FromUnixTimeSeconds(5)), new("steam", "8", "Bo", FriendStatus.Offline, null, null, null, null)];
        store.Friends = new(friends, StoreProblem.None);
        Assert.Equal(friends, (await library.FriendsAsync(TimeSpan.FromMinutes(1), Ct)).List);
        Assert.Equal(friends, (await library.FriendsAsync(TimeSpan.FromMinutes(1), Ct)).List);
        Assert.Equal(1, store.FriendCalls);
    }

    private static async Task<(IReadOnlyList<Achievement>, StoreProblem, bool)> Flat(Task<(IReadOnlyList<Achievement> List, StoreProblem Problem, bool Fresh)> task)
    {
        var (list, problem, fresh) = await task;
        return (list.Count == 0 ? [] : list, problem, fresh);
    }

    [Fact]
    public void A_file_that_is_not_a_library_is_set_aside_and_a_new_one_begun()
    {
        File.WriteAllText(DbPath, "this is not a database, and long enough to be read as a page: " + new string('x', 5000));
        using var db = new LibraryDb(DbPath);
        Assert.True(db.StartedAfresh);
        Assert.Empty(db.LoadGames());
        Assert.True(File.Exists(DbPath + ".unreadable"));
        db.SetNote("a", "1");
        db.SetNote("a", "2");
        Assert.Equal("2", db.GetNote("a"));
        Assert.Null(db.GetNote("b"));
    }
}
