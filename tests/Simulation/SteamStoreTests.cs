using System.Net;
using System.Text;
using App.Core.Config;
using App.Core.Diagnostics;
using App.Core.Platform;
using App.Core.Session;
using App.Core.Stores;
using App.Platform.Sim;
using App.Stores.Steam;

namespace App.Tests.Simulation;

/// <summary>The real Steam store code against Steam files on disk, a stand-in client and a stand-in Web API.</summary>
public sealed class SteamStoreTests : IDisposable
{
    private const string Key = "0123456789ABCDEF0123456789ABCDEF";
    private readonly SimRig _rig = new();
    private readonly SimSteam _steam;
    private readonly FakeWeb _web = new();
    private readonly ListLog _log = new();
    private readonly SignIn _signIn = new() { Current = new(Key, SimSteam.UserId) };
    private (string Day, int Count)? _calls;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public SteamStoreTests()
    {
        _steam = new(_rig.World, _rig.Home);
        _steam.AddApp(620, "Portal 2", lastPlayed: 1_780_000_000);
        _steam.AddApp(1091500, "Cyber: Game \"2077\"", secondLibrary: true);
        _steam.AddApp(730, "Counter Strike", stateFlags: 1026, toDownload: 4000, downloaded: 1000);
        _steam.AddApp(228980, "Steamworks Common Redistributables");
        _steam.AddApp(1493710, "Proton Experimental");
        _steam.SetLocalPlay(new Dictionary<uint, (int, long)> { [620] = (754, 1_790_000_000), [1091500] = (60, 0), [999] = (5, 5) });
    }

    public void Dispose() => _rig.Dispose();

    private SteamStore Store(Dictionary<string, string>? flags = null, int callsPerDay = 100)
    {
        var http = new HttpClient(_web);
        var budget = new SteamCallBudget(callsPerDay, _rig.Time, () => _calls, (day, count) => _calls = (day, count));
        var art = new SteamArt(() => _rig.Os.Steam.InstallFolder, Path.Combine(_rig.Home, "cache", "art"), http, _log, _rig.Time);
        return new(_rig.Os.Steam, new(http, _signIn, budget, _log), art, new(flags), _log);
    }

    private static async Task<List<Game>> All(IAsyncEnumerable<Game> games)
    {
        var list = new List<Game>();
        await foreach (var game in games) list.Add(game);
        return list;
    }

    [Fact]
    public async Task Installed_games_come_from_the_files_of_every_library_without_key_or_network()
    {
        _signIn.Current = null;
        var games = await All(Store().GetInstalledAsync(Ct));
        Assert.Equal(["620", "730", "1091500"], games.Select(g => g.StoreGameId));
        Assert.Empty(_web.Asked);

        var portal = games[0];
        Assert.Equal(("steam:620", "Portal 2", true, InstallState.Ready), (portal.Id, portal.Title, portal.Installed, portal.State));
        Assert.Equal(Path.Combine(_steam.Root, "steamapps", "common", "Portal 2"), portal.InstallDir);
        Assert.Equal(754, portal.PlaytimeMinutes);
        // Steam's own record of the last start wins over the older one in the manifest.
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1_790_000_000), portal.LastPlayed);
        Assert.Equal(620_000_000, portal.SizeBytes);

        var cyber = games[2];
        Assert.Equal("Cyber: Game \"2077\"", cyber.Title);
        Assert.StartsWith(_steam.SecondLibrary, cyber.InstallDir);
        Assert.Null(cyber.LastPlayed);

        var updating = games[1];
        Assert.Equal((InstallState.Working, 0.1875), (updating.State, updating.Progress));
    }

    [Fact]
    public async Task A_pc_without_steam_has_no_steam_games_and_nothing_fails()
    {
        _rig.World.SteamFolder = null;
        var store = Store();
        Assert.False(store.ClientInstalled);
        Assert.Empty(await All(store.GetInstalledAsync(Ct)));
        Assert.Null(store.LocalUser);
        Assert.False(store.EnsureClient());
    }

    [Fact]
    public async Task Damaged_files_cost_only_the_game_they_describe()
    {
        File.WriteAllText(Path.Combine(_steam.Root, "steamapps", "appmanifest_620.acf"), "\"AppState\" { \"appid\" \"620\" \"name\" \"Port");
        File.WriteAllText(Path.Combine(_steam.Root, "steamapps", "appmanifest_5.acf"), "\"AppState\" { \"appid\" \"5\" \"name\" \"x\" \"installdir\" \"..\\\\..\\\\Windows\" }");
        File.WriteAllBytes(Path.Combine(_steam.Root, "steamapps", "appmanifest_6.acf"), [0, 159, 146, 150, 255]);
        Assert.Equal(["730", "1091500"], (await All(Store().GetInstalledAsync(Ct))).Select(g => g.StoreGameId));
    }

    [Fact]
    public void The_account_that_signed_in_last_is_the_local_user() =>
        Assert.Equal((SimSteam.UserId, "simplayer", "Sim \"Player\""), (Store().LocalUser!.SteamId, Store().LocalUser!.AccountName, Store().LocalUser!.PersonaName));

    [Fact]
    public async Task Starting_a_game_asks_steam_and_the_session_follows_the_real_game()
    {
        var store = Store();
        var game = (await All(store.GetInstalledAsync(Ct))).Single(g => g.StoreGameId == "620");
        var session = await store.LaunchAsync(game, Ct);
        Assert.Equal(["steam://rungameid/620"], _rig.World.SteamReceived);
        Assert.Equal((620u, game.InstallDir), (session.SteamAppId, session.InstallDirs.Single()));

        _rig.Start(game, session);
        _rig.Run(3000);
        Assert.Equal((SessionState.InGame, "620"), (_rig.View.State, _rig.FrontProcess));
        _rig.Engine.CloseGame(force: false);
        _rig.Run(4000);
        Assert.Equal((SessionState.Home, "ui"), (_rig.View.State, _rig.FrontProcess));
    }

    [Fact]
    public async Task When_steam_s_own_program_refuses_the_address_goes_through_windows_and_the_log_says_which()
    {
        _rig.World.SteamExeWorks = false;
        var store = Store();
        var game = (await All(store.GetInstalledAsync(Ct))).First();
        await store.LaunchAsync(game, Ct);
        Assert.Contains(_log.Lines, l => l.StartsWith("steam.link") && l.Contains("method=shell") && l.Contains("accepted=True"));

        // With the flag set to the program only, there is no second way, and the launch fails loudly.
        await Assert.ThrowsAsync<InvalidOperationException>(() => Store(new() { ["steam.linkMethod"] = "exe" }).LaunchAsync(game, Ct));
    }

    [Fact]
    public async Task Installing_removing_and_chat_are_handed_to_steam()
    {
        var store = Store();
        var game = new Game { Store = "steam", StoreGameId = "440", Title = "TF2" };
        Assert.True(store.Install(game));
        Assert.True(store.Uninstall(game));
        Assert.True(store.OpenChat(new("steam", "76561197960269970", "A", FriendStatus.Online, null, null, null, null)));
        Assert.False(store.OpenChat(new("steam", "12", "not a person", FriendStatus.Online, null, null, null, null)));
        Assert.True(store.Open(SteamAction.Workshop, 440));
        Assert.Equal(["steam://install/440", "steam://uninstall/440", "steam://friends/message/76561197960269970", "steam://url/SteamWorkshopPage/440"], _rig.World.SteamReceived);
        Assert.Throws<ArgumentException>(() => store.Install(game with { Store = "gog" }));
        await Task.CompletedTask;
    }

    [Fact]
    public void The_client_is_started_without_its_window_only_when_needed_and_wanted()
    {
        Assert.False(Store(new() { ["steam.startSilently"] = "off" }).EnsureClient());
        Assert.True(Store().EnsureClient());
        Assert.False(Store().EnsureClient());
        Assert.Equal(["-silent"], _rig.World.SteamReceived);
    }

    [Fact]
    public async Task Owned_games_come_from_the_web_api_with_the_user_s_key_which_is_never_logged()
    {
        _web.Answer("GetOwnedGames", """{"response":{"game_count":3,"games":[{"appid":620,"name":"Portal 2","playtime_forever":800,"rtime_last_played":1790000100},{"appid":440,"name":"Team Fortress 2","playtime_forever":0,"rtime_last_played":0},{"appid":7,"playtime_forever":1}]}}""");
        var owned = await All(Store().GetOwnedAsync(Ct));
        Assert.Equal([("620", "Portal 2", 800), ("440", "Team Fortress 2", 0)], owned.Select(g => (g.StoreGameId, g.Title, g.PlaytimeMinutes)));
        Assert.False(owned[0].Installed);
        var asked = Assert.Single(_web.Asked);
        Assert.StartsWith($"https://api.steampowered.com/IPlayerService/GetOwnedGames/v1/?key={Key}&format=json&steamid={SimSteam.UserId}&include_appinfo=1&include_played_free_games=1", asked);
        Assert.DoesNotContain(_log.Lines, l => l.Contains(Key));
        Assert.Contains(_log.Lines, l => l.StartsWith("steam.api") && l.Contains("status=200"));
    }

    [Theory]
    [InlineData(403, "", StoreProblem.KeyRefused)]
    [InlineData(401, "", StoreProblem.Private)]
    [InlineData(429, "", StoreProblem.Busy)]
    [InlineData(500, "", StoreProblem.Failed)]
    [InlineData(200, """{"response":{}}""", StoreProblem.Private)]
    [InlineData(200, "<html>not json", StoreProblem.Failed)]
    [InlineData(0, "", StoreProblem.Offline)]
    public async Task A_web_api_that_cannot_answer_gives_a_reason_and_never_the_key(int status, string body, StoreProblem expected)
    {
        if (status == 0) _web.Offline = true; else _web.Answer("GetOwnedGames", body, (HttpStatusCode)status);
        var problem = await Assert.ThrowsAsync<StoreUnavailableException>(() => All(Store().GetOwnedAsync(Ct)));
        Assert.Equal(expected, problem.Problem);
        Assert.DoesNotContain(_log.Lines, l => l.Contains(Key));
    }

    [Fact]
    public async Task Without_sign_in_or_beyond_the_day_s_allowance_no_call_is_made()
    {
        _signIn.Current = null;
        Assert.Equal(StoreProblem.NotSignedIn, (await Assert.ThrowsAsync<StoreUnavailableException>(() => All(Store().GetOwnedAsync(Ct)))).Problem);
        _signIn.Current = new(Key, SimSteam.UserId);
        Assert.Equal(StoreProblem.DailyLimit, (await Assert.ThrowsAsync<StoreUnavailableException>(() => All(Store(callsPerDay: 0).GetOwnedAsync(Ct)))).Problem);
        Assert.Empty(_web.Asked);
    }

    [Fact]
    public async Task Achievements_join_the_player_s_state_with_the_game_s_names_and_icons()
    {
        _web.Answer("GetPlayerAchievements", """{"playerstats":{"steamID":"1","gameName":"Portal 2","achievements":[{"apiname":"ACH.A","achieved":1,"unlocktime":1700000000},{"apiname":"ACH.B","achieved":0,"unlocktime":0},{"apiname":"ACH.OLD","achieved":1,"unlocktime":0,"name":"Removed one"}],"success":true}}""");
        _web.Answer("GetSchemaForGame", """{"game":{"gameName":"Portal 2","availableGameStats":{"achievements":[{"name":"ACH.A","displayName":"Wake Up Call","hidden":0,"description":"Survive the manual override","icon":"https://img.example/a.jpg","icongray":"https://img.example/a_gray.jpg"},{"name":"ACH.B","displayName":"Secret","hidden":1,"icon":"http://plain.example/b.jpg","icongray":"https://img.example/b_gray.jpg"}]}}}""");
        var store = Store();
        var answer = await store.GetAchievementsAsync(new() { Store = "steam", StoreGameId = "620", Title = "Portal 2" }, Ct);
        Assert.True(answer.Ok);
        Assert.Equal(
        [
            new Achievement("ACH.A", "Wake Up Call", "Survive the manual override", true, DateTimeOffset.FromUnixTimeSeconds(1700000000), "https://img.example/a.jpg", false),
            new Achievement("ACH.B", "Secret", null, false, null, "https://img.example/b_gray.jpg", true),
            new Achievement("ACH.OLD", "Removed one", null, true, null, null, false),
        ], answer.Value!);

        // A game without achievements answers with an error and status 400. That is an empty list, not a failure.
        _web.Answer("GetPlayerAchievements", """{"playerstats":{"error":"Requested app has no stats","success":false}}""", HttpStatusCode.BadRequest);
        var none = await store.GetAchievementsAsync(new() { Store = "steam", StoreGameId = "10", Title = "x" }, Ct);
        Assert.True(none.Ok);
        Assert.Empty(none.Value!);
    }

    [Fact]
    public async Task Friends_are_asked_for_in_batches_of_a_hundred_with_what_they_play()
    {
        var ids = Enumerable.Range(1, 150).Select(i => SteamFiles.FirstPersonId + (ulong)i).ToList();
        var list = string.Join(',', ids.Select(id => "{\"steamid\":\"" + id + "\",\"relationship\":\"friend\",\"friend_since\":1}"));
        _web.Answer("GetFriendList", "{\"friendslist\":{\"friends\":[" + list + ",{\"steamid\":\"abc\"}]}}");
        _web.AnswerWith("GetPlayerSummaries", address =>
        {
            var asked = address.Split("steamids=")[1].Split(',');
            return "{\"response\":{\"players\":[" + string.Join(',', asked.Select((id, i) => i == 0
                ? "{\"steamid\":\"" + id + "\",\"personaname\":\"First\",\"personastate\":1,\"gameextrainfo\":\"Portal 2\",\"gameid\":\"620\",\"avatarmedium\":\"https://img.example/1.jpg\",\"lastlogoff\":1700000000}"
                : "{\"steamid\":\"" + id + "\",\"personaname\":\"F" + i + "\",\"personastate\":0}")) + "]}}";
        });
        var answer = await Store().GetFriendsAsync(Ct);
        Assert.True(answer.Ok);
        Assert.Equal(150, answer.Value!.Count);
        Assert.Equal([1, 100, 50], _web.Asked.Select(a => a.Contains("GetFriendList") ? 1 : a.Split("steamids=")[1].Split(',').Length));
        Assert.Equal(new Friend("steam", ids[0].ToString(), "First", FriendStatus.Online, "Portal 2", "620", "https://img.example/1.jpg", DateTimeOffset.FromUnixTimeSeconds(1700000000)), answer.Value[0]);
        Assert.Equal(FriendStatus.Offline, answer.Value[1].Status);
    }

    [Fact]
    public async Task The_command_line_signs_in_with_a_key_from_standard_input_and_never_shows_it()
    {
        var keys = new SteamKeySignIn(_rig.Os.Secrets);
        var http = new HttpClient(_web);
        var store = new SteamStore(_rig.Os.Steam, new(http, keys, new(100, _rig.Time, () => _calls, (day, count) => _calls = (day, count)), _log),
            new(() => null, Path.Combine(_rig.Home, "cache", "art"), http, _log, _rig.Time), new(), _log, keys);
        async Task<(int Code, string Said)> Run(string input, params string[] args)
        {
            var said = new StringWriter();
            return (await App.Host.StoreCommand.RunAsync(args, store, new StringReader(input), said, Ct), said.ToString());
        }

        Assert.Equal((0, false), ((await Run("", "--steam-status")).Code, store.SignedIn));
        // Not a key at all: nothing is sent anywhere.
        var refused = await Run("hello\n", "--steam-sign-in");
        Assert.Equal(1, refused.Code);
        Assert.Contains("did not accept", refused.Said);
        Assert.Empty(_web.Asked);

        _web.Answer("GetPlayerSummaries", """{"response":{"players":[{"steamid":"1","personaname":"Couch Player"}]}}""");
        var done = await Run(Key.ToLowerInvariant() + "\r\nsecond line that is ignored", "--steam-sign-in");
        Assert.Equal(0, done.Code);
        Assert.StartsWith("Signed in as Couch Player.", done.Said);
        Assert.True(store.SignedIn);
        Assert.DoesNotContain(Key, done.Said + string.Join("\n", _log.Lines), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("is kept", (await Run("", "--steam-status")).Said);

        Assert.Contains("17 digits", (await Run(Key, "--steam-sign-in", "12345")).Said);
        Assert.Equal(0, (await Run("", "--steam-sign-out")).Code);
        Assert.False(store.SignedIn);
        Assert.Equal(2, await App.Host.StoreCommand.RunAsync(["--steam-status"], null, TextReader.Null, new StringWriter(), Ct));
    }

    /// <summary>A secret store that takes names and gives back what it was given, and cannot write.</summary>
    private sealed class FullDisk : ISecretStore
    {
        public void Set(string name, string secret) => throw new IOException(@"There is not enough space on the disk: C:\Users\someone\secrets");
        public string? Get(string name) => null;
        public void Delete(string name) { }
        public IReadOnlyList<string> Names => [];
    }

    [Fact]
    public async Task A_key_steam_accepted_that_the_pc_cannot_keep_is_reported_as_exactly_that()
    {
        // Versions up to 1.0.1 said "The key could not be checked" for this, on every Windows PC, for every key:
        // the store for secrets on Windows refused the names the key was kept under.
        var keys = new SteamKeySignIn(new FullDisk());
        var http = new HttpClient(_web);
        var store = new SteamStore(_rig.Os.Steam, new(http, keys, new(100, _rig.Time, () => _calls, (day, count) => _calls = (day, count)), _log),
            new(() => null, Path.Combine(_rig.Home, "cache", "art"), http, _log, _rig.Time), new(), _log, keys);
        _web.Answer("GetPlayerSummaries", """{"response":{"players":[{"steamid":"1","personaname":"Couch Player"}]}}""");
        var answer = await store.SignInAsync(Key, null, Ct);
        Assert.Equal(StoreProblem.NotKept, answer.Problem);
        Assert.False(store.SignedIn);
        var said = new StringWriter();
        Assert.Equal(1, await App.Host.StoreCommand.RunAsync(["--steam-sign-in"], store, new StringReader(Key), said, Ct));
        Assert.Contains("could not store it", said.ToString());
        var log = string.Join("\n", _log.Lines);
        Assert.Contains("steam.sign-in.not-kept", log);
        // Neither the key nor the path with a name in it is written down.
        Assert.DoesNotContain(Key, log, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("someone", log);
    }

    [Fact]
    public void The_key_is_kept_under_names_that_every_store_for_secrets_takes()
    {
        Assert.True(SecretNames.IsValid(SteamKeySignIn.KeyName), SteamKeySignIn.KeyName);
        Assert.True(SecretNames.IsValid(SteamKeySignIn.IdName), SteamKeySignIn.IdName);
        var keys = new SteamKeySignIn(_rig.Os.Secrets);
        keys.Keep(new(Key, SimSteam.UserId));
        Assert.Equal(new SteamCredentials(Key, SimSteam.UserId), new SteamKeySignIn(_rig.Os.Secrets).Current);
        // The simulator refuses what Windows refuses, so that a wrong name fails here and not on someone's PC.
        Assert.Throws<ArgumentException>(() => _rig.Os.Secrets.Set("../escape", "x"));
        Assert.Throws<ArgumentException>(() => _rig.Os.Secrets.Get("a/b"));
    }

    [Fact]
    public async Task A_key_is_checked_by_asking_for_its_own_account()
    {
        _web.Answer("GetPlayerSummaries", """{"response":{"players":[{"steamid":"1","personaname":"Couch Player"}]}}""");
        var api = new SteamWebApi(new HttpClient(_web), _signIn, new(10, _rig.Time, () => null, (_, _) => { }), _log);
        Assert.Equal("Couch Player", (await api.CheckAsync(new(Key, SimSteam.UserId), Ct)).Value);
        _web.Answer("GetPlayerSummaries", "", HttpStatusCode.Forbidden);
        Assert.Equal(StoreProblem.KeyRefused, (await api.CheckAsync(new("wrong", SimSteam.UserId), Ct)).Problem);
    }

    [Fact]
    public async Task Pictures_come_from_steam_s_own_files_in_either_layout_before_anything_is_downloaded()
    {
        byte[] jpg = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3];
        var cover = _steam.AddArt(620, "library_600x900.jpg", jpg);
        var hero = _steam.AddArt(620, "library_hero.jpg", jpg, olderLayout: true);
        var store = Store();
        var portal = new Game { Store = "steam", StoreGameId = "620", Title = "Portal 2" };
        Assert.Equal(new GameArt(cover, hero, null, null), await store.GetArtAsync(portal, mayDownload: true, Ct));
        Assert.Empty(_web.Asked);
    }

    [Fact]
    public async Task Missing_pictures_are_downloaded_once_kept_and_never_asked_for_again_while_missing()
    {
        byte[] jpg = [0xFF, 0xD8, 0xFF, 0xE0, 9, 9];
        _web.AnswerBytes("/steam/apps/440/library_600x900.jpg", jpg);
        var store = Store();
        var game = new Game { Store = "steam", StoreGameId = "440", Title = "TF2" };
        Assert.True((await store.GetArtAsync(game, mayDownload: false, Ct)).IsEmpty);
        Assert.Empty(_web.Asked);

        var art = await store.GetArtAsync(game, mayDownload: true, Ct);
        Assert.Equal(jpg, File.ReadAllBytes(art.Cover!));
        Assert.StartsWith(Path.Combine(_rig.Home, "cache", "art", "steam", "440"), art.Cover);
        Assert.Null(art.Hero);
        // Asked: the large cover (missing), the normal cover (there), the background (missing), nothing else.
        Assert.Equal(["library_600x900_2x.jpg", "library_600x900.jpg", "library_hero.jpg"], _web.Asked.Select(a => a.Split('/')[^1]));
        Assert.All(_web.Asked, a => Assert.StartsWith("https://cdn.cloudflare.steamstatic.com/steam/apps/440/", a));

        _web.Asked.Clear();
        Assert.Equal(art, await store.GetArtAsync(game, mayDownload: true, Ct));
        Assert.Empty(_web.Asked);
        // A week later the missing background is worth one more try.
        _rig.Time.Advance(TimeSpan.FromDays(8).TotalMilliseconds);
        await store.GetArtAsync(game, mayDownload: true, Ct);
        Assert.Equal(["library_hero.jpg"], _web.Asked.Select(a => a.Split('/')[^1]));
    }

    [Fact]
    public async Task What_is_not_a_picture_is_not_kept_and_the_flag_stops_all_downloads()
    {
        _web.AnswerBytes("/steam/apps/440/library_600x900_2x.jpg", Encoding.UTF8.GetBytes("<html>blocked by a portal</html>"));
        var game = new Game { Store = "steam", StoreGameId = "440", Title = "TF2" };
        Assert.Null((await Store().GetArtAsync(game, mayDownload: true, Ct)).Cover);
        Assert.False(Directory.Exists(Path.Combine(_rig.Home, "cache", "art", "steam", "440")) && Directory.EnumerateFiles(Path.Combine(_rig.Home, "cache", "art", "steam", "440"), "cover.*").Any());

        _web.Asked.Clear();
        await Store(new() { ["steam.artDownload"] = "off" }).GetArtAsync(game, mayDownload: true, Ct);
        Assert.Empty(_web.Asked);
    }

    private sealed class SignIn : ISteamSignIn
    {
        public SteamCredentials? Current { get; set; }
    }
}
