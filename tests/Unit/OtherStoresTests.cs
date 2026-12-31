using System.Net;
using System.Text;
using App.Core.Config;
using App.Core.Diagnostics;
using App.Core.Platform;
using App.Core.Stores;
using App.Stores.BattleNet;
using App.Stores.Ea;
using App.Stores.Epic;
using App.Stores.Gog;
using App.Stores.Manual;
using App.Stores.Ubisoft;
using App.Stores.Xbox;
using Microsoft.Data.Sqlite;
using static App.Tests.Unit.StoreTestSupport;

namespace App.Tests.Unit;

/// <summary>A folder that is gone after the test.</summary>
internal sealed class TempFolder : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("gamebase-test-").FullName;
    public string File(string relative, string content = "")
    {
        // The full path, so that on Windows it is spelled with the slashes Windows itself uses.
        var file = System.IO.Path.GetFullPath(System.IO.Path.Combine(Path, relative.Replace('\\', System.IO.Path.DirectorySeparatorChar)));
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
        System.IO.File.WriteAllText(file, content);
        return file;
    }
    public string Folder(string relative) => Directory.CreateDirectory(System.IO.Path.Combine(Path, relative)).FullName;
    public void Dispose() { try { Directory.Delete(Path, true); } catch (IOException) { } }
}

internal sealed class FakeProcesses : IProcessTracker
{
    public List<ProcessLaunch> Started { get; } = [];
    public List<ProcessLaunch> ThroughShell { get; } = [];
    public List<string> Opened { get; } = [];
    public List<ProcessInfo> Running { get; } = [];
    public int? RefuseWith { get; set; }

    public IReadOnlyList<ProcessInfo> Snapshot() => Running;
    public (ProcessKey Root, string JobId) StartTracked(ProcessLaunch launch)
    {
        if (RefuseWith is { } error) throw new System.ComponentModel.Win32Exception(error);
        Started.Add(launch);
        return (new(1000 + Started.Count, 1), $"job-{Started.Count}");
    }
    public void StartThroughShell(ProcessLaunch launch) => ThroughShell.Add(launch);
    public void OpenUri(string uri) => Opened.Add(uri);
    public void RequestClose(IReadOnlyCollection<ProcessKey> processes) { }
    public void Terminate(IReadOnlyCollection<ProcessKey> processes) { }
}

internal static class StoreTestSupport
{
    public static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static StorePlaces Places(TempFolder folder, IRegistryReader? registry = null, FakeProcesses? processes = null, Dictionary<string, string>? flags = null) =>
        new(registry ?? new MemoryRegistry(), processes ?? new FakeProcesses(), new FeatureFlags(flags), NullLog.Instance)
        {
            ProgramData = folder.Folder("ProgramData"), LocalAppData = folder.Folder("Local"), RoamingAppData = folder.Folder("Roaming"), Drives = () => [folder.Path],
        };

    public static MemoryRegistry Program(this MemoryRegistry registry, string key, string name, string? publisher = null, string? location = null, string? uninstall = null, bool wow32 = false, RegistryRoot root = RegistryRoot.LocalMachine)
    {
        var path = InstalledPrograms.Path + "\\" + key;
        registry.Set(root, path, "DisplayName", name, wow32);
        if (publisher is not null) registry.Set(root, path, "Publisher", publisher, wow32);
        if (location is not null) registry.Set(root, path, "InstallLocation", location, wow32);
        if (uninstall is not null) registry.Set(root, path, "UninstallString", uninstall, wow32);
        return registry;
    }

    public static async Task<List<Game>> ListAsync(this IAsyncEnumerable<Game> games)
    {
        var list = new List<Game>();
        await foreach (var game in games) list.Add(game);
        return list;
    }
}

public class TitleAndMatchTests
{
    [Theory]
    [InlineData("The Witcher® 3: Wild Hunt", "The Witcher 3 - Wild Hunt")]
    [InlineData("Pokémon™ Snap", "pokemon snap")]
    [InlineData("Ratchet & Clank", "Ratchet and Clank")]
    [InlineData("STRAẞE  2", "strasse 2")]
    public void Titles_that_differ_only_in_signs_and_accents_compare_equal(string a, string b) => Assert.Equal(Titles.Key(a), Titles.Key(b));

    [Fact]
    public void An_editions_name_stays_part_of_the_title()
    {
        Assert.NotEqual(Titles.Key("Control"), Titles.Key("Control Ultimate Edition"));
        Assert.Equal("Control", Titles.Clean("  Control™  "));
        Assert.Equal("A B", Titles.Clean("A \t\n B"));
    }

    private static readonly Func<string, MatchChoice> NoChoices = _ => default;

    [Fact]
    public void The_same_title_in_two_stores_is_one_game_named_after_the_preferred_store()
    {
        var groups = GameMatcher.Group([("epic:abc", "epic", "Hades"), ("steam:1145360", "steam", "Hades"), ("gog:1", "gog", "Hades II")], NoChoices);
        Assert.Equal("steam:1145360", groups["epic:abc"]);
        Assert.Equal("steam:1145360", groups["steam:1145360"]);
        Assert.Equal("gog:1", groups["gog:1"]);
    }

    [Fact]
    public void Two_games_of_one_store_with_the_same_title_stay_two_games()
    {
        var groups = GameMatcher.Group([("steam:1", "steam", "Prey"), ("steam:2", "steam", "Prey"), ("gog:9", "gog", "Prey")], NoChoices);
        Assert.Equal("steam:1", groups["gog:9"]);
        Assert.Equal("steam:1", groups["steam:1"]);
        Assert.Equal("steam:2", groups["steam:2"]);
    }

    [Fact]
    public void The_user_can_take_a_wrong_match_apart_and_put_a_missed_one_together()
    {
        (string, string, string)[] games = [("steam:1", "steam", "Doom"), ("gog:2", "gog", "DOOM"), ("epic:3", "epic", "Doom (2016)")];
        var apart = GameMatcher.Group(games, id => id == "gog:2" ? new(null, true) : default(MatchChoice));
        Assert.Equal("gog:2", apart["gog:2"]);
        Assert.Equal("steam:1", apart["steam:1"]);
        var together = GameMatcher.Group(games, id => id == "epic:3" ? new("gog:2", false) : default);
        Assert.Equal("steam:1", together["epic:3"]);
        // Joining to a game that is gone, or to another game of the same store, changes nothing.
        Assert.Equal("epic:3", GameMatcher.Group(games, id => id == "epic:3" ? new("gog:404", false) : default)["epic:3"]);
        (string, string, string)[] same = [("steam:1", "steam", "A"), ("steam:2", "steam", "B")];
        Assert.Equal("steam:2", GameMatcher.Group(same, id => id == "steam:2" ? new("steam:1", false) : default)["steam:2"]);
    }

    [Fact]
    public void The_shown_copy_is_the_chosen_one_then_an_installed_one_then_the_best_store()
    {
        (string Id, string Store, bool Installed, bool Preferred)[] copies = [("steam:1", "steam", false, false), ("epic:2", "epic", true, false), ("gog:3", "gog", false, false)];
        string Shown((string Id, string Store, bool Installed, bool Preferred)[] list) => GameMatcher.Shown(list, c => c.Store, c => c.Id, c => c.Installed, c => c.Preferred).Id;
        Assert.Equal("epic:2", Shown(copies));
        copies[2].Preferred = true;
        Assert.Equal("gog:3", Shown(copies));
        Assert.Equal("steam:1", Shown([("steam:1", "steam", false, false), ("gog:3", "gog", false, false)]));
    }

    [Fact]
    public void Arguments_split_as_windows_programs_split_them()
    {
        Assert.Equal(["-a", "two words", "--x=1"], Arguments.Split("-a \"two words\"   --x=1"));
        Assert.Equal(["", "b"], Arguments.Split("\"\" b"));
        Assert.Empty(Arguments.Split("  "));
        Assert.Empty(Arguments.Split(null));
    }

    [Fact]
    public void Match_corrections_are_kept_with_the_other_choices()
    {
        using var folder = new TempFolder();
        var file = Path.Combine(folder.Path, "games.json");
        var choices = new GameChoices(file);
        Assert.True(choices.SetSameAs("epic:3", "gog:2"));
        Assert.True(choices.SetSeparate("gog:9", true));
        Assert.True(choices.SetPreferred("epic:3", ["steam:1", "gog:2"]));
        Assert.True(choices.SetPreferred("gog:2", ["steam:1", "epic:3"]));
        Assert.False(choices.SetSameAs("epic:3", "epic:3"));
        var read = new GameChoices(file);
        Assert.Equal("gog:2", read.For("epic:3").SameAs);
        Assert.False(read.For("epic:3").Preferred);
        Assert.True(read.For("gog:2").Preferred);
        Assert.True(read.For("gog:9").Separate);
        // Saying "separate" takes back "same as", and forgetting a game takes back what pointed to it.
        Assert.True(read.SetSeparate("epic:3", true));
        Assert.Null(read.For("epic:3").SameAs);
        Assert.True(read.SetSameAs("steam:1", "gog:2"));
        Assert.True(read.Forget("gog:2"));
        Assert.Null(new GameChoices(file).For("steam:1").SameAs);
    }
}

public class InstalledProgramsTests
{
    [Fact]
    public void Reads_all_three_places_and_skips_entries_without_a_name()
    {
        var registry = new MemoryRegistry()
            .Program("A", "Alpha", "Maker", @"C:\Games\Alpha\")
            .Program("B", "Beta", wow32: true, uninstall: "\"C:\\x\\unins.exe\" /S")
            .Program("C", "Gamma", root: RegistryRoot.CurrentUser);
        registry.Set(RegistryRoot.LocalMachine, InstalledPrograms.Path + "\\NoName", "Publisher", "x");
        var programs = InstalledPrograms.Read(registry);
        Assert.Equal(["Alpha", "Beta", "Gamma"], programs.Select(p => p.Name));
        Assert.Equal("Maker", programs[0].Publisher);
        Assert.EndsWith("Alpha", programs[0].InstallLocation);
        Assert.Null(programs[2].InstallLocation);
    }

    [Fact]
    public void Folders_are_tidied()
    {
        var s = Path.DirectorySeparatorChar;
        Assert.Equal($"D:{s}Games{s}X", InstalledPrograms.Folder("\"D:/Games/X/\""));
        Assert.Null(InstalledPrograms.Folder("  "));
        Assert.Null(InstalledPrograms.Folder(null));
    }
}

public class ShortcutTests
{
    /// <summary>A shortcut file built by hand from the published format.</summary>
    internal static byte[] Lnk(string? localPath, string? arguments = null, string? workingDirectory = null, bool unicodeInfo = false, string? environmentPath = null, bool advertised = false)
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        uint flags = 0x80;
        if (localPath is not null) flags |= 0x2;
        if (workingDirectory is not null) flags |= 0x10;
        if (arguments is not null) flags |= 0x20;
        if (environmentPath is not null) flags |= 0x200;
        if (advertised) flags |= 0x1000;
        w.Write(0x4Cu);
        w.Write([0x01, 0x14, 0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0xC0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x46]);
        w.Write(flags);
        w.Write(new byte[76 - 24]);
        if (localPath is not null)
        {
            var narrow = Encoding.Latin1.GetBytes(localPath + "\0");
            var wide = unicodeInfo ? Encoding.Unicode.GetBytes(localPath + "\0") : [];
            var header = unicodeInfo ? 0x24 : 0x1C;
            var suffix = header + narrow.Length;
            var size = suffix + 1 + (unicodeInfo ? wide.Length + 2 : 0);
            w.Write(size); w.Write(header); w.Write(1); w.Write(0); w.Write(header); w.Write(0); w.Write(suffix);
            if (unicodeInfo) { w.Write(suffix + 1); w.Write(suffix + 1 + wide.Length); }
            // The narrow name is deliberately wrong when a wide one follows, to show which one is read.
            w.Write(unicodeInfo ? Encoding.Latin1.GetBytes(new string('?', localPath.Length) + "\0") : narrow);
            w.Write((byte)0);
            if (unicodeInfo) { w.Write(wide); w.Write((short)0); }
        }
        foreach (var text in new[] { workingDirectory, arguments })
        {
            if (text is null) continue;
            w.Write((ushort)text.Length);
            w.Write(Encoding.Unicode.GetBytes(text));
        }
        if (environmentPath is not null)
        {
            w.Write(8 + 260 + 520); w.Write(0xA0000001u);
            w.Write(new byte[260]);
            var wide = new byte[520];
            Encoding.Unicode.GetBytes(environmentPath).CopyTo(wide, 0);
            w.Write(wide);
        }
        w.Write(0);
        return stream.ToArray();
    }

    [Fact]
    public void Reads_the_program_its_arguments_and_its_folder()
    {
        var target = ShortcutFile.Parse(Lnk(@"C:\Games\Star\launcher.exe", "--fast \"a b\"", @"C:\Games\Star"), s => s)!;
        Assert.Equal(@"C:\Games\Star\launcher.exe", target.Path);
        Assert.Equal("--fast \"a b\"", target.Arguments);
        Assert.Equal(@"C:\Games\Star", target.WorkingDirectory);
        Assert.Equal(@"C:\Spiele\Müll\ä.exe", ShortcutFile.Parse(Lnk(@"C:\Spiele\Müll\ä.exe", unicodeInfo: true), s => s)!.Path);
    }

    [Fact]
    public void A_path_with_environment_variables_is_expanded_and_an_advertised_shortcut_is_skipped()
    {
        var target = ShortcutFile.Parse(Lnk(null, environmentPath: @"%ProgramFiles%\G\g.exe"), s => s.Replace("%ProgramFiles%", @"C:\Program Files"))!;
        Assert.Equal(@"C:\Program Files\G\g.exe", target.Path);
        Assert.Null(ShortcutFile.Parse(Lnk(@"C:\x.exe", advertised: true), s => s));
        Assert.Null(ShortcutFile.Parse(Lnk(null), s => s));
    }

    [Fact]
    public void Anything_that_is_not_a_whole_shortcut_is_refused_without_an_error()
    {
        var good = Lnk(@"C:\Games\Star\launcher.exe", "x", @"C:\Games");
        for (var length = 0; length < good.Length - 4; length += 7) ShortcutFile.Parse(good.AsSpan(0, length), s => s);
        Assert.Null(ShortcutFile.Parse(new byte[200], s => s));
        var lying = (byte[])good.Clone();
        BitConverter.GetBytes(0x7FFFFFF0).CopyTo(lying, 76);
        Assert.Null(ShortcutFile.Parse(lying, s => s));
    }

    [Fact]
    public void The_start_menu_lists_programs_once_without_uninstallers_and_windows_tools()
    {
        using var folder = new TempFolder();
        var game = folder.File("Games/Star/star.exe");
        var tool = folder.File("Windows/System32/tool.exe");
        var mine = folder.Folder("MyMenu");
        var everyones = folder.Folder("AllMenu");
        File.WriteAllBytes(Path.Combine(mine, "Star Rail.lnk"), Lnk(game));
        File.WriteAllBytes(Path.Combine(everyones, "Star Rail (all users).lnk"), Lnk(game));
        File.WriteAllBytes(Path.Combine(everyones, "Uninstall Star Rail.lnk"), Lnk(game, "/uninstall"));
        File.WriteAllBytes(Path.Combine(everyones, "Tool.lnk"), Lnk(tool));
        File.WriteAllBytes(Path.Combine(everyones, "Gone.lnk"), Lnk(Path.Combine(folder.Path, "gone.exe")));
        File.WriteAllBytes(Path.Combine(everyones, "Document.lnk"), Lnk(folder.File("read.txt")));
        File.WriteAllText(Path.Combine(everyones, "Broken.lnk"), "not a shortcut");
        var programs = new StartMenuList([mine, everyones, Path.Combine(folder.Path, "missing")], Path.Combine(folder.Path, "Windows")).StartMenu();
        var only = Assert.Single(programs);
        Assert.Equal("Star Rail", only.Name);
        Assert.Equal(game, only.Target);
    }
}

public class GogStoreTests
{
    private const string Info = """
        { "gameId": "1207658924", "rootGameId": "1207658924", "name": "The Witcher® 3: Wild Hunt",
          "playTasks": [
            { "isPrimary": false, "type": "FileTask", "path": "tools\\config.exe", "name": "Settings" },
            { "isPrimary": true, "type": "FileTask", "path": "bin\\x64\\witcher3.exe", "workingDir": "bin\\x64", "arguments": "-fast \"two words\"" } ] }
        """;

    private static (TempFolder Folder, MemoryRegistry Registry, string Game) Installed()
    {
        var folder = new TempFolder();
        var game = folder.Folder("Games/Witcher 3");
        folder.File("Games/Witcher 3/goggame-1207658924.info", Info);
        folder.File("Games/Witcher 3/bin/x64/witcher3.exe");
        var registry = new MemoryRegistry().Program("1207658924_is1", "The Witcher 3", "GOG.com", game, wow32: true);
        return (folder, registry, game);
    }

    [Fact]
    public async Task Installed_games_are_found_without_galaxy_and_add_ons_are_left_out()
    {
        var (folder, registry, game) = Installed();
        using (folder)
        {
            // An add-on names the game it belongs to; another program of GOG's is not a game; a folder that is gone is skipped.
            var addOn = folder.Folder("Games/Witcher 3/dlc");
            folder.File("Games/Witcher 3/dlc/goggame-1207658925.info", Info.Replace("\"gameId\": \"1207658924\"", "\"gameId\": \"1207658925\""));
            registry.Program("1207658925_is1", "Blood and Wine", "GOG.com", addOn, wow32: true)
                .Program("GOGPACKWITCHER_is1", "Pack", "GOG.com", game, wow32: true)
                .Program("5_is1", "Gone", "GOG.com", Path.Combine(folder.Path, "nowhere"), wow32: true)
                .Program("6_is1", "Not GOG", "Someone", game, wow32: true);
            var store = new GogStore(StoreTestSupport.Places(folder, registry), new ArtCache(folder.Folder("art"), new HttpClient(), NullLog.Instance, TimeProvider.System), folder.Folder("cache"));
            var found = Assert.Single(await store.GetInstalledAsync(Ct).ListAsync());
            Assert.Equal(("gog:1207658924", "The Witcher 3: Wild Hunt", game, true), (found.Id, found.Title, found.InstallDir, found.Installed));
            Assert.Equal(StoreFeatures.None, store.Features);
            Assert.False(store.ClientInstalled);
            var problem = await Assert.ThrowsAsync<StoreUnavailableException>(() => store.GetOwnedAsync(Ct).ListAsync());
            Assert.Equal(StoreProblem.NotSignedIn, problem.Problem);
        }
    }

    [Fact]
    public async Task A_game_starts_directly_as_its_own_file_says()
    {
        var (folder, registry, game) = Installed();
        using (folder)
        {
            var processes = new FakeProcesses();
            var store = new GogStore(StoreTestSupport.Places(folder, registry, processes), new ArtCache(folder.Folder("art"), new HttpClient(), NullLog.Instance, TimeProvider.System), folder.Folder("cache"));
            var found = (await store.GetInstalledAsync(Ct).ListAsync())[0];
            var session = await store.LaunchAsync(found, Ct);
            var started = Assert.Single(processes.Started);
            Assert.Equal(Path.Combine(game, "bin", "x64", "witcher3.exe"), started.FileName);
            Assert.Equal(["-fast", "two words"], started.Arguments);
            Assert.Equal(Path.Combine(game, "bin", "x64"), started.WorkingDirectory);
            Assert.Equal("job-1", session.JobId);
            Assert.Equal([game], session.InstallDirs);

            // A program that wants administrator rights is started as a double-click would, and followed by its folder.
            processes.RefuseWith = 740;
            var elevated = await store.LaunchAsync(found, Ct);
            Assert.Null(elevated.JobId);
            Assert.Single(processes.ThroughShell);
            Assert.Equal([game], elevated.InstallDirs);
        }
    }

    [Fact]
    public void A_start_file_can_not_point_out_of_the_games_folder()
    {
        using var folder = new TempFolder();
        var game = folder.Folder("Game");
        folder.File("outside.exe");
        folder.File("Game/goggame-7.info", """{ "gameId": "7", "name": "X", "playTasks": [ { "isPrimary": true, "type": "FileTask", "path": "..\\outside.exe" } ] }""");
        Assert.Null(GogFiles.ReadInfo("7", game, "X"));
        folder.File("Game/goggame-8.info", """{ "gameId": "8", "name": "X", "playTasks": [ { "isPrimary": true, "type": "URLTask", "link": "https://example.com" } ] }""");
        Assert.Null(GogFiles.ReadInfo("8", game, "X"));
        folder.File("Game/goggame-9.info", "{ not json");
        Assert.Null(GogFiles.ReadInfo("9", game, "X"));
    }

    internal static string Galaxy(TempFolder folder, bool withTimes = true)
    {
        var file = Path.Combine(folder.Folder("ProgramData/GOG.com/Galaxy/storage"), "galaxy-2.0.db");
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Pooling = false }.ToString());
        db.Open();
        void Run(string sql) { using var c = db.CreateCommand(); c.CommandText = sql; c.ExecuteNonQuery(); }
        Run("CREATE TABLE GamePieceTypes (id INTEGER PRIMARY KEY, type TEXT)");
        Run("CREATE TABLE GamePieces (releaseKey TEXT, gamePieceTypeId INTEGER, userId INTEGER, value TEXT)");
        Run("CREATE TABLE ProductPurchaseDates (userId INTEGER, gameReleaseKey TEXT, purchaseDate TEXT)");
        Run("CREATE TABLE UserReleaseProperties (userId INTEGER, releaseKey TEXT, isHidden INTEGER)");
        Run("INSERT INTO GamePieceTypes VALUES (1, 'originalTitle'), (2, 'title'), (3, 'dlcs'), (4, 'originalImages')");
        Run("""
            INSERT INTO ProductPurchaseDates VALUES (1, 'gog_1207658924', '2020-01-01'), (1, 'gog_1207658925', '2020-01-01'), (1, 'gog_42', '2021-01-01'),
              (1, 'gog_43', '2021-01-01'), (1, 'steam_620', '2021-01-01'), (1, 'gog_44', '2021-01-01')
            """);
        Run("""
            INSERT INTO GamePieces VALUES
              ('gog_1207658924', 2, 1, '{"title":"The Witcher 3: Wild Hunt"}'),
              ('gog_1207658924', 3, 1, '{"dlcs":["gog_1207658925"]}'),
              ('gog_1207658924', 4, 1, '{"background":"https://images.gog.com/bg.webp","squareIcon":"https://images.gog.com/i.webp","verticalCover":"https://images.gog.com/cover.webp"}'),
              ('gog_1207658925', 2, 1, '{"title":"Blood and Wine"}'),
              ('gog_42', 1, 1, '{"title":"Only an original title™"}'),
              ('gog_42', 2, 1, '{"title":null}'),
              ('gog_43', 2, 1, '{"title":"Hidden by the user"}'),
              ('gog_44', 2, 1, 'not json'),
              ('steam_620', 2, 1, '{"title":"Portal 2"}')
            """);
        Run("INSERT INTO UserReleaseProperties VALUES (1, 'gog_43', 1)");
        if (withTimes)
        {
            Run("CREATE TABLE GameTimes (userId INTEGER, releaseKey TEXT, minutesInGame INTEGER)");
            Run("CREATE TABLE LastPlayedDates (userId INTEGER, gameReleaseKey TEXT, lastPlayedDate TEXT)");
            Run("INSERT INTO GameTimes VALUES (1, 'gog_1207658924', 6120)");
            Run("INSERT INTO LastPlayedDates VALUES (1, 'gog_1207658924', '2026-11-02 20:15:00')");
        }
        return file;
    }

    [Fact]
    public void Galaxys_file_gives_owned_games_with_playtime_and_without_add_ons_or_other_stores()
    {
        using var folder = new TempFolder();
        var original = Galaxy(folder);
        var before = File.GetLastWriteTimeUtc(original);
        var games = GalaxyDb.Read(original, Path.Combine(folder.Path, "copy", "galaxy.db"))!.OrderBy(g => g.Id).ToList();
        Assert.Equal(["1207658924", "42"], games.Select(g => g.Id));
        Assert.Equal(("The Witcher 3: Wild Hunt", 6120, "https://images.gog.com/cover.webp", "https://images.gog.com/bg.webp"), (games[0].Title, games[0].PlaytimeMinutes, games[0].Cover, games[0].Background));
        Assert.Equal(new DateTimeOffset(2026, 11, 2, 20, 15, 0, TimeSpan.Zero), games[0].LastPlayed);
        Assert.Equal("Only an original title", games[1].Title);
        // Galaxy's own file was only copied.
        Assert.Equal(before, File.GetLastWriteTimeUtc(original));

        // An unchanged file is not copied again. A change that Galaxy has only written beside its database so far is noticed.
        var copy = Path.Combine(folder.Path, "copy", "galaxy.db");
        var copied = File.GetLastWriteTimeUtc(copy + ".stamp");
        Assert.Equal(2, GalaxyDb.Read(original, copy)!.Count);
        Assert.Equal(copied, File.GetLastWriteTimeUtc(copy + ".stamp"));
        File.WriteAllBytes(original + "-wal", []);
        Assert.Equal(2, GalaxyDb.Read(original, copy)!.Count);
        Assert.NotEqual("-", File.ReadAllText(copy + ".stamp").Split('|')[1]);
        // And a file that cannot be read says why.
        Exception? why = null;
        File.WriteAllText(original, "no longer a database, but long enough to be taken for one at first sight");
        Assert.Null(GalaxyDb.Read(original, copy, e => why = e));
        Assert.NotNull(why);
    }

    [Fact]
    public void A_file_that_is_not_galaxys_means_nothing_known()
    {
        using var folder = new TempFolder();
        Assert.Null(GalaxyDb.Read(Path.Combine(folder.Path, "missing.db"), Path.Combine(folder.Path, "copy.db")));
        Assert.Null(GalaxyDb.Read(folder.File("text.db", "this is not a database, but long enough to be looked at as one by a careless reader"), Path.Combine(folder.Path, "copy2.db")));
        var other = Path.Combine(folder.Path, "other.db");
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = other, Pooling = false }.ToString()))
        {
            db.Open();
            using var c = db.CreateCommand();
            c.CommandText = "CREATE TABLE Something (id INTEGER)";
            c.ExecuteNonQuery();
        }
        Assert.Null(GalaxyDb.Read(other, Path.Combine(folder.Path, "copy3.db")));
        // Without the optional tables the games are still found.
        using var second = new TempFolder();
        Assert.Equal(2, GalaxyDb.Read(Galaxy(second, withTimes: false), Path.Combine(second.Path, "copy.db"))!.Count);
    }

    [Fact]
    public async Task With_galaxy_the_store_owns_installs_and_fetches_pictures_only_from_gogs_hosts()
    {
        var (folder, registry, game) = Installed();
        using (folder)
        {
            Galaxy(folder);
            var client = folder.Folder("Galaxy");
            folder.File("Galaxy/GalaxyClient.exe");
            registry.Set(RegistryRoot.LocalMachine, @"SOFTWARE\GOG.com\GalaxyClient\paths", "client", client, wow32: true);
            var processes = new FakeProcesses();
            var asked = new List<string>();
            var web = new StubWeb(request =>
            {
                asked.Add(request.RequestUri!.ToString());
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([.. "RIFF\0\0\0\0WEBPVP8 "u8]) };
            });
            var store = new GogStore(StoreTestSupport.Places(folder, registry, processes), new ArtCache(folder.Folder("art"), new HttpClient(web), NullLog.Instance, TimeProvider.System), folder.Folder("cache"));
            Assert.True(store.ClientInstalled);
            Assert.True(store.Features.HasFlag(StoreFeatures.OwnedGames | StoreFeatures.Install));
            var owned = await store.GetOwnedAsync(Ct).ListAsync();
            Assert.Equal(2, owned.Count);
            // The installed game now carries Galaxy's playtime.
            Assert.Equal(6120, (await store.GetInstalledAsync(Ct).ListAsync())[0].PlaytimeMinutes);
            Assert.True(store.Install(owned.First(g => g.StoreGameId == "42")));
            Assert.Equal(["goggalaxy://openGameView/42"], processes.Opened);
            Assert.False(store.Install(new Game { Store = "gog", StoreGameId = "42/../x", Title = "x" }));

            var witcher = owned.First(g => g.StoreGameId == "1207658924");
            Assert.True((await store.GetArtAsync(witcher, mayDownload: false, Ct)).IsEmpty);
            var art = await store.GetArtAsync(witcher, mayDownload: true, Ct);
            Assert.EndsWith("cover.webp", art.Cover);
            Assert.EndsWith("hero.webp", art.Hero);
            Assert.Equal(["https://images.gog.com/cover.webp", "https://images.gog.com/bg.webp"], asked);
            // What is there is not fetched again.
            await store.GetArtAsync(witcher, mayDownload: true, Ct);
            Assert.Equal(2, asked.Count);

            // Asked for through Galaxy, the game is started by Galaxy's program and followed by its folder.
            var viaGalaxy = new GogStore(StoreTestSupport.Places(folder, registry, processes, new() { ["gog.launch"] = "galaxy" }), new ArtCache(folder.Folder("art"), new HttpClient(web), NullLog.Instance, TimeProvider.System), folder.Folder("cache"));
            var session = await viaGalaxy.LaunchAsync((await viaGalaxy.GetInstalledAsync(Ct).ListAsync())[0], Ct);
            Assert.Equal(Path.Combine(client, "GalaxyClient.exe"), processes.Started[^1].FileName);
            Assert.Equal(["/launchViaAutostart", "/gameId=1207658924", "/command=runGame", "/path=" + game], processes.Started[^1].Arguments);
            Assert.Null(session.JobId);
        }
    }
}

internal sealed class StubWeb(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromResult(answer(request));
}

public class ArtCacheTests
{
    [Fact]
    public async Task Only_pictures_from_the_stores_own_hosts_over_https_are_kept()
    {
        using var folder = new TempFolder();
        var asked = 0;
        byte[] body = [0xFF, 0xD8, 0xFF, 0xE0];
        var cache = new ArtCache(folder.Path, new HttpClient(new StubWeb(_ => { asked++; return new(HttpStatusCode.OK) { Content = new ByteArrayContent(body) }; })), NullLog.Instance, TimeProvider.System);
        string[] hosts = [".gog.com", "cdn.example.net"];
        Assert.Null(await cache.FetchAsync("gog", "1", "cover", "http://images.gog.com/a.jpg", hosts, Ct));
        Assert.Null(await cache.FetchAsync("gog", "1", "cover", "https://images.gog.com.evil.org/a.jpg", hosts, Ct));
        Assert.Null(await cache.FetchAsync("gog", "1", "cover", "https://user@images.gog.com/a.jpg", hosts, Ct));
        Assert.Null(await cache.FetchAsync("gog", "1", "cover", "https://sub.cdn.example.net/a.jpg", hosts, Ct));
        Assert.Null(await cache.FetchAsync("gog", "1", "cover", "file:///etc/passwd", hosts, Ct));
        Assert.Null(await cache.FetchAsync("gog", "1", "cover", null, hosts, Ct));
        Assert.Equal(0, asked);
        var file = await cache.FetchAsync("gog", "1", "cover", "https://cdn.example.net/a", hosts, Ct);
        Assert.EndsWith("cover.jpg", file);
        Assert.Equal(file, cache.Find("gog", "1", "cover"));

        // Something that is not a picture is not kept, and not asked for again right away.
        body = "<html>"u8.ToArray();
        Assert.Null(await cache.FetchAsync("gog", "2", "cover", "https://images.gog.com/b", hosts, Ct));
        Assert.Null(await cache.FetchAsync("gog", "2", "cover", "https://images.gog.com/b", hosts, Ct));
        Assert.Equal(2, asked);
        // An id that is not a plain name becomes a made-up folder name inside the cache.
        Assert.DoesNotContain("..", ArtCache.SafeName("../../x"));
        Assert.Equal("Fortnite", ArtCache.SafeName("Fortnite"));
    }
}

public class EpicStoreTests
{
    private static string Manifest(string appName, string title, string folder, string extra = "") => $$"""
        { "FormatVersion": 0, "bIsIncompleteInstall": false, "DisplayName": "{{title}}", "AppName": "{{appName}}", "InstallLocation": "{{folder.Replace("\\", "\\\\")}}",
          "CatalogNamespace": "fn", "CatalogItemId": "4fe75bbc5a674f4f9b356b5c90567da5", "InstallSize": 31000000000, "AppCategories": ["public", "games", "applications"]{{extra}} }
        """;

    [Fact]
    public async Task Installed_games_come_from_the_manifests_and_start_through_the_launchers_address()
    {
        using var folder = new TempFolder();
        var game = folder.Folder("Games/Fortnite");
        var manifests = folder.Folder("ProgramData/Epic/EpicGamesLauncher/Data/Manifests");
        File.WriteAllText(Path.Combine(manifests, "A.item"), Manifest("Fortnite", "Fortnite®", game));
        File.WriteAllText(Path.Combine(manifests, "B.item"), Manifest("AddOn", "Add-on", game).Replace("\"games\"", "\"addons\""));
        File.WriteAllText(Path.Combine(manifests, "C.item"), Manifest("UE_5.4", "Unreal Engine", game).Replace("\"games\"", "\"engines\""));
        File.WriteAllText(Path.Combine(manifests, "D.item"), Manifest("Gone", "Gone", Path.Combine(folder.Path, "nowhere")));
        File.WriteAllText(Path.Combine(manifests, "E.item"), "{ broken");
        File.WriteAllText(Path.Combine(manifests, "F.item"), Manifest("Half", "Half there", game).Replace("\"bIsIncompleteInstall\": false", "\"bIsIncompleteInstall\": true"));
        File.WriteAllText(Path.Combine(manifests, "G.item"), Manifest("bad id?&x=1", "Bad", game));
        var processes = new FakeProcesses();
        var store = new EpicStore(StoreTestSupport.Places(folder, processes: processes), new ArtCache(folder.Folder("art"), new HttpClient(), NullLog.Instance, TimeProvider.System));
        var games = (await store.GetInstalledAsync(Ct).ListAsync()).OrderBy(g => g.Title).ToList();
        Assert.Equal(["Fortnite", "Half there"], games.Select(g => g.Title));
        Assert.Equal(("epic:Fortnite", game, 31000000000, InstallState.Ready), (games[0].Id, games[0].InstallDir, games[0].SizeBytes, games[0].State));
        Assert.Equal(InstallState.Working, games[1].State);
        Assert.True(store.ClientInstalled);
        Assert.Equal(StoreFeatures.Install, store.Features);

        var session = await store.LaunchAsync(games[0], Ct);
        Assert.Equal(["com.epicgames.launcher://apps/fn%3A4fe75bbc5a674f4f9b356b5c90567da5%3AFortnite?action=launch&silent=true"], processes.Opened);
        Assert.Equal([game], session.InstallDirs);
        Assert.Null(session.JobId);
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.LaunchAsync(new Game { Store = "epic", StoreGameId = "NotThere", Title = "x" }, Ct));
        Assert.True(store.Install(games[0]));
        Assert.Equal("com.epicgames.launcher://store/library", processes.Opened[^1]);
    }

    [Fact]
    public void Legendarys_list_is_read()
    {
        var games = Legendary.ParseList("""
            [{"app_name": "Fortnite", "app_title": "Fortnite", "asset_infos": {}, "base_urls": [],
              "metadata": {"namespace": "fn", "keyImages": [{"type": "DieselGameBox", "url": "https://cdn1.epicgames.com/wide.jpg"}, {"type": "DieselGameBoxTall", "url": "https://cdn1.epicgames.com/tall.jpg"}]}, "dlcs": []},
             {"app_name": "x y", "app_title": "Bad id"}, {"app_name": "NoTitle"}, 7,
             {"app_name": "Kena", "app_title": "Kena: Bridge of Spirits™", "metadata": {}}]
            """)!;
        Assert.Equal(["Fortnite", "Kena"], games.Select(g => g.AppName));
        Assert.Equal(("https://cdn1.epicgames.com/tall.jpg", "https://cdn1.epicgames.com/wide.jpg"), (games[0].Cover, games[0].Wide));
        Assert.Equal("Kena: Bridge of Spirits", games[1].Title);
        Assert.Null(Legendary.ParseList("Login failed"));
        Assert.Null(Legendary.ParseList("[ {"));
        Assert.Empty(Legendary.ParseList("[]")!);
    }

    private static string Script(TempFolder folder, string body)
    {
        var file = folder.File("legendary", "#!/bin/sh\n" + body + "\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return file;
    }

    [Fact]
    public async Task Owned_games_are_asked_of_legendary_as_a_program_of_its_own()
    {
        // A stand-in for Legendary that is a shell script, so this runs where there is a shell.
        if (OperatingSystem.IsWindows()) return;
        using var folder = new TempFolder();
        var good = Script(folder, """
            if [ "$1" = "list" ] && [ "$2" = "--json" ]; then echo '[{"app_name": "Kena", "app_title": "Kena", "metadata": {}}]'; else exit 3; fi
            """);
        var art = new ArtCache(folder.Folder("art"), new HttpClient(), NullLog.Instance, TimeProvider.System);
        var store = new EpicStore(StoreTestSupport.Places(folder, flags: new() { ["epic.legendaryPath"] = good }), art);
        Assert.True(store.Features.HasFlag(StoreFeatures.OwnedGames));
        Assert.Equal("epic:Kena", Assert.Single(await store.GetOwnedAsync(Ct).ListAsync()).Id);

        using var second = new TempFolder();
        var signedOut = new EpicStore(StoreTestSupport.Places(second, flags: new() { ["epic.legendaryPath"] = Script(second, "echo 'Login failed' >&2; exit 1") }), art);
        Assert.Equal(StoreProblem.NotSignedIn, (await Assert.ThrowsAsync<StoreUnavailableException>(() => signedOut.GetOwnedAsync(Ct).ListAsync())).Problem);

        using var third = new TempFolder();
        var hanging = new EpicStore(StoreTestSupport.Places(third, flags: new() { ["epic.legendaryPath"] = Script(third, "sleep 30") }), art) { LegendaryTimeout = TimeSpan.FromMilliseconds(300) };
        Assert.Equal(StoreProblem.Busy, (await Assert.ThrowsAsync<StoreUnavailableException>(() => hanging.GetOwnedAsync(Ct).ListAsync())).Problem);

        using var fourth = new TempFolder();
        var none = new EpicStore(StoreTestSupport.Places(fourth, flags: new() { ["epic.legendaryPath"] = Path.Combine(fourth.Path, "missing") }), art);
        Assert.False(none.Features.HasFlag(StoreFeatures.OwnedGames));
        Assert.Equal(StoreProblem.NotSignedIn, (await Assert.ThrowsAsync<StoreUnavailableException>(() => none.GetOwnedAsync(Ct).ListAsync())).Problem);
    }

    [Fact]
    public void Heroics_copy_of_legendary_is_used_with_heroics_own_sign_in()
    {
        using var folder = new TempFolder();
        var local = folder.Folder("Local");
        var roaming = folder.Folder("Roaming");
        Assert.Null(Legendary.Find("", local, roaming) is { } found && found.Program.StartsWith(folder.Path, StringComparison.Ordinal) ? "found" : null);
        var program = folder.File("Local/Programs/heroic/resources/app.asar.unpacked/build/bin/x64/win32/legendary.exe");
        var config = folder.Folder("Roaming/heroic/legendaryConfig/legendary");
        // Only when nothing on PATH answers first, which is the normal case on a test machine.
        if (ToolRunner.OnPath(OperatingSystem.IsWindows() ? "legendary.exe" : "legendary") is not null) return;
        var heroic = Legendary.Find(null, local, roaming)!.Value;
        Assert.Equal(program, heroic.Program);
        Assert.Equal(config, heroic.Environment["LEGENDARY_CONFIG_PATH"]);
    }
}

public class ManualStoreTests
{
    [Fact]
    public async Task A_program_is_added_once_started_directly_and_can_be_taken_off_again()
    {
        using var folder = new TempFolder();
        var program = folder.File("Games/Star/launcher.exe");
        var list = new ManualList(Path.Combine(folder.Path, "data", "manual.json"));
        var processes = new FakeProcesses();
        var store = new ManualStore(list, StoreTestSupport.Places(folder, processes: processes));
        Assert.Empty(await store.GetInstalledAsync(Ct).ListAsync());

        var added = list.Add("Star  Rail™", program, "--skip \"intro video\"", null)!;
        Assert.Equal(added, list.Add("Another name", program, "--skip \"intro video\"", null));
        Assert.NotEqual(added.Id, list.Add("Other arguments", program, null, null)!.Id);
        Assert.Null(list.Add("", program, null, null));
        Assert.Null(list.Add("x", new string('a', 500), null, null));

        var reread = new ManualStore(new ManualList(Path.Combine(folder.Path, "data", "manual.json")), StoreTestSupport.Places(folder, processes: processes));
        var games = await reread.GetInstalledAsync(Ct).ListAsync();
        Assert.Equal(["Star Rail", "Other arguments"], games.Select(g => g.Title));
        var session = await reread.LaunchAsync(games[0], Ct);
        Assert.Equal((program, Path.GetDirectoryName(program)), (processes.Started[0].FileName, processes.Started[0].WorkingDirectory));
        Assert.Equal(["--skip", "intro video"], processes.Started[0].Arguments);
        Assert.Equal("job-1", session.JobId);

        Assert.True(reread.Remove(games[1]));
        Assert.False(reread.Remove(games[1]));
        Assert.Single(await store.GetInstalledAsync(Ct).ListAsync());
        // A program that is no longer there is not shown, and comes back with its file.
        File.Delete(program);
        Assert.Empty(await store.GetInstalledAsync(Ct).ListAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.LaunchAsync(games[0], Ct));
    }

    [Fact]
    public async Task An_emulators_folder_becomes_games_started_with_the_file_in_the_arguments()
    {
        using var folder = new TempFolder();
        var emulator = folder.File("Emu/dolphin.exe");
        var roms = folder.Folder("Roms");
        folder.File("Roms/Wave_Race (USA) [!].iso");
        folder.File("Roms/sub/Second Game.RVZ");
        folder.File("Roms/notes.txt");
        var file = folder.File("manual.json", $$"""
            {
              // written by hand
              "emulators": [
                { "name": "Dolphin", "program": {{System.Text.Json.JsonSerializer.Serialize(emulator)}}, "arguments": "-b -e {rom}", "folder": {{System.Text.Json.JsonSerializer.Serialize(roms)}}, "extensions": ["iso", ".rvz"] },
                { "name": "No endings", "program": {{System.Text.Json.JsonSerializer.Serialize(emulator)}}, "folder": {{System.Text.Json.JsonSerializer.Serialize(roms)}} },
              ],
            }
            """);
        var processes = new FakeProcesses();
        var store = new ManualStore(new ManualList(file), StoreTestSupport.Places(folder, processes: processes));
        var games = (await store.GetInstalledAsync(Ct).ListAsync()).OrderBy(g => g.Title).ToList();
        Assert.Equal(["Second Game", "Wave Race"], games.Select(g => g.Title));
        await store.LaunchAsync(games[1], Ct);
        Assert.Equal(emulator, processes.Started[0].FileName);
        Assert.Equal(["-b", "-e", Path.Combine(roms, "Wave_Race (USA) [!].iso")], processes.Started[0].Arguments);
        Assert.False(store.Remove(games[1]));

        // Adding a game from the UI keeps what was written by hand.
        Assert.NotNull(store.List.Add("Star", folder.File("star.exe"), null, null));
        Assert.Single(new ManualList(file).Emulators);
        Assert.Equal(["-x", "/a b/c.iso"], ManualList.RomArguments(new("e", "e.exe", "-x", "f", [".iso"]), "/a b/c.iso"));
        Assert.Equal("Zelda", ManualList.RomTitle("Zelda (Europe) (Rev 1) [b]"));
    }

    [Fact]
    public void A_broken_file_is_an_empty_list_until_it_is_whole_again()
    {
        using var folder = new TempFolder();
        var file = folder.File("manual.json", "{ \"games\": [ { \"title\": ");
        var list = new ManualList(file);
        Assert.Empty(list.Games);
        File.WriteAllText(file, """{ "games": [ { "title": "A", "program": "C:\\a.exe" }, { "program": "C:\\b\\Named By File.exe" }, { "title": "no program" }, 5 ] }""");
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddSeconds(5));
        Assert.Equal(["A", "Named By File"], list.Games.Select(g => g.Title));
    }
}

public class XboxStoreTests
{
    private const string Config = """
        <?xml version="1.0" encoding="utf-8"?>
        <Game configVersion="1">
          <Identity Name="41336Publisher.ExampleGame" Publisher="CN=A4954634-DF4B-47C7-AB70-D3215D246AF1" Version="1.6.0.0"/>
          <ExecutableList>
            <Executable Name="Debug.exe" IsDevOnly="true"/>
            <Executable Name="ExampleGame.exe" TargetDeviceFamily="PC" Id="Game" />
          </ExecutableList>
          <ShellVisuals DefaultDisplayName="Example Game" PublisherDisplayName="Example" Square150x150Logo="Logo150.png" Square480x480Logo="Logo480.png" />
        </Game>
        """;

    [Fact]
    public void A_family_name_is_made_the_way_windows_makes_it()
    {
        // Microsoft's own publisher id, known from every package of theirs, such as Microsoft.WindowsCalculator_8wekyb3d8bbwe.
        Assert.Equal("Microsoft.WindowsCalculator_8wekyb3d8bbwe",
            XboxFiles.FamilyName("Microsoft.WindowsCalculator", "CN=Microsoft Corporation, O=Microsoft Corporation, L=Redmond, S=Washington, C=US"));
    }

    [Fact]
    public async Task Games_are_found_in_windows_list_and_in_the_xbox_folder_and_started_as_packaged_apps()
    {
        using var folder = new TempFolder();
        // One game registered for the user, with a name that only the package could resolve.
        var registered = folder.Folder("WindowsApps/Maker.Halo_1.0.0.0_x64__abcdefghjkmnp");
        folder.File("WindowsApps/Maker.Halo_1.0.0.0_x64__abcdefghjkmnp/MicrosoftGame.config", Config.Replace("Example Game", "ms-resource:AppName").Replace("41336Publisher.ExampleGame", "Maker.Halo"));
        folder.File("WindowsApps/Maker.Halo_1.0.0.0_x64__abcdefghjkmnp/Logo480.png");
        // An ordinary app, registered too, which is not a game.
        var app = folder.Folder("WindowsApps/Microsoft.Calculator_1.0.0.0_x64__8wekyb3d8bbwe");
        var registry = new MemoryRegistry()
            .Set(RegistryRoot.CurrentUser, XboxFiles.PackagesKey + @"\Maker.Halo_1.0.0.0_x64__abcdefghjkmnp", "PackageRootFolder", registered)
            .Set(RegistryRoot.CurrentUser, XboxFiles.PackagesKey + @"\Maker.Halo_1.0.0.0_x64__abcdefghjkmnp", "DisplayName", "Halo Infinite")
            .Set(RegistryRoot.CurrentUser, XboxFiles.PackagesKey + @"\Microsoft.Calculator_1.0.0.0_x64__8wekyb3d8bbwe", "PackageRootFolder", app);
        // One game only in the Xbox app's folder on a drive.
        folder.File("XboxGames/Example Game/Content/MicrosoftGame.config", Config);
        folder.File("XboxGames/Not a game/readme.txt");

        var processes = new FakeProcesses();
        var apps = new FakeApps();
        var store = new XboxStore(StoreTestSupport.Places(folder, registry, processes), apps);
        var games = (await store.GetInstalledAsync(Ct).ListAsync()).OrderBy(g => g.Title).ToList();
        Assert.Equal(["Example Game", "Halo Infinite"], games.Select(g => g.Title));
        Assert.All(games, g => Assert.True(g.KeepExplorer));
        Assert.Equal("xbox:Maker.Halo_abcdefghjkmnp", games[1].Id);
        Assert.Equal("41336Publisher.ExampleGame_" + XboxFiles.FamilyName("x", "CN=A4954634-DF4B-47C7-AB70-D3215D246AF1")[2..], games[0].StoreGameId);
        Assert.EndsWith("Logo480.png", (await store.GetArtAsync(games[1], false, Ct)).Header);

        processes.Running.Add(new(new(4242, 99), 1, "ExampleGame", null));
        apps.Answer = 4242;
        var session = await store.LaunchAsync(games[1], Ct);
        Assert.Equal(["Maker.Halo_abcdefghjkmnp!Game"], apps.Asked);
        Assert.Equal(new ProcessKey(4242, 99), session.Root);
        Assert.Contains(registered, session.InstallDirs);

        // When Windows refuses the direct way, the Start menu's own address for the app is opened.
        apps.Answer = null;
        await store.LaunchAsync(games[0], Ct);
        Assert.Equal(@"shell:AppsFolder\" + games[0].StoreGameId + "!Game", Assert.Single(processes.Opened));

        var onlyFolders = new XboxStore(StoreTestSupport.Places(folder, registry, flags: new() { ["xbox.find"] = "folders" }), apps);
        Assert.Equal("Example Game", Assert.Single(await onlyFolders.GetInstalledAsync(Ct).ListAsync()).Title);
    }

    [Fact]
    public void A_config_file_that_is_not_one_is_skipped()
    {
        using var folder = new TempFolder();
        folder.File("a/MicrosoftGame.config", "<Game><Identity Name=\"x\" /></Game>");
        folder.File("b/MicrosoftGame.config", "<!DOCTYPE x [<!ENTITY e SYSTEM \"file:///etc/passwd\">]><Game>&e;</Game>");
        folder.File("c/MicrosoftGame.config", "not xml");
        foreach (var name in new[] { "a", "b", "c", "missing" }) Assert.Null(XboxFiles.ReadConfig(Path.Combine(folder.Path, name)));
    }

    private sealed class FakeApps : IPackagedApps
    {
        public List<string> Asked { get; } = [];
        public int? Answer { get; set; }
        public int? Activate(string appUserModelId) { Asked.Add(appUserModelId); return Answer; }
    }
}

public class LauncherStoreTests
{
    [Fact]
    public async Task Ea_games_are_found_by_their_installer_file_and_started_by_their_own_program()
    {
        using var folder = new TempFolder();
        var game = folder.Folder("Games/Apex");
        folder.File("Games/Apex/r5apex.exe");
        folder.File("Games/Apex/__Installer/installerdata.xml", """
            <?xml version="1.0" encoding="utf-8"?>
            <DiPManifest version="4.0">
              <contentIDs><contentID>1026023</contentID></contentIDs>
              <gameTitles><gameTitle locale="de_DE">Apex (de)</gameTitle><gameTitle locale="en_US">Apex Legends™</gameTitle></gameTitles>
              <runtime>
                <launcher uid="0"><filePath>[HKEY_LOCAL_MACHINE\SOFTWARE\Respawn\Apex\Install Dir]trial.exe</filePath><trial>1</trial></launcher>
                <launcher uid="1"><filePath>[HKEY_LOCAL_MACHINE\SOFTWARE\Respawn\Apex\Install Dir]r5apex.exe</filePath><trial>0</trial></launcher>
              </runtime>
            </DiPManifest>
            """);
        var steamCopy = folder.Folder("Steam/Titanfall2");
        folder.File("Steam/Titanfall2/Titanfall2.exe");
        folder.File("Steam/Titanfall2/__Installer/installerdata.xml", "<DiPManifest><runtime><launcher><filePath>[x]Titanfall2.exe</filePath></launcher></runtime></DiPManifest>");
        var registry = new MemoryRegistry()
            .Program("{GUID-APEX}", "Apex Legends", "Electronic Arts", game, wow32: true)
            .Program("Steam App 1237970", "Titanfall 2", "Respawn", steamCopy)
            .Program("Other", "Not EA", "Someone", folder.Folder("Other"))
            .Program("EA", "EA app", "Electronic Arts");
        var processes = new FakeProcesses();
        var store = new EaStore(StoreTestSupport.Places(folder, registry, processes));
        var found = Assert.Single(await store.GetInstalledAsync(Ct).ListAsync());
        Assert.Equal(("ea:1026023", "Apex Legends", game), (found.Id, found.Title, found.InstallDir));
        Assert.True(store.ClientInstalled);
        var session = await store.LaunchAsync(found, Ct);
        Assert.Equal(Path.Combine(game, "r5apex.exe"), Assert.Single(processes.Started).FileName);
        Assert.Equal([game], session.InstallDirs);
    }

    [Fact]
    public async Task Ubisoft_games_come_from_the_launchers_registry_entries()
    {
        using var folder = new TempFolder();
        var game = folder.Folder("Games/Anno 1800");
        var registry = new MemoryRegistry()
            .Set(RegistryRoot.LocalMachine, UbisoftFiles.InstallsKey + @"\4553", "InstallDir", game.Replace(Path.DirectorySeparatorChar, '/') + "/", wow32: true)
            .Set(RegistryRoot.LocalMachine, UbisoftFiles.InstallsKey + @"\720", "InstallDir", Path.Combine(folder.Path, "gone"), wow32: true)
            .Set(RegistryRoot.LocalMachine, UbisoftFiles.InstallsKey + @"\x;y", "InstallDir", game, wow32: true)
            .Set(RegistryRoot.LocalMachine, UbisoftFiles.InstallsKey + @"\635", "InstallDir", folder.Folder("Games/acodyssey"))
            .Program("Uplay Install 4553", "Anno 1800", "Ubisoft", game, wow32: true)
            .Program("Uplay", "Ubisoft Connect", "Ubisoft", wow32: true);
        var processes = new FakeProcesses();
        var store = new UbisoftStore(StoreTestSupport.Places(folder, registry, processes));
        var games = (await store.GetInstalledAsync(Ct).ListAsync()).OrderBy(g => g.StoreGameId).ToList();
        Assert.Equal([("4553", "Anno 1800"), ("635", "acodyssey")], games.Select(g => (g.StoreGameId, g.Title)));
        Assert.True(store.ClientInstalled);
        var session = await store.LaunchAsync(games[0], Ct);
        Assert.Equal(["uplay://launch/4553"], processes.Opened);
        Assert.Equal([game], session.InstallDirs);
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.LaunchAsync(new Game { Store = "ubisoft", StoreGameId = "1/../2", Title = "x" }, Ct));
    }

    [Fact]
    public async Task Battle_net_games_are_named_by_their_uninstall_command_and_started_by_the_launcher()
    {
        using var folder = new TempFolder();
        var client = folder.Folder("Battle.net");
        folder.File("Battle.net/Battle.net.exe");
        var overwatch = folder.Folder("Games/Overwatch");
        var warcraft = folder.Folder("Games/Warcraft I Remastered");
        var classic = folder.Folder("Games/Diablo II");
        folder.File("Games/Diablo II/Diablo II.exe");
        string Uninstall(string uid) => $"\"C:\\ProgramData\\Battle.net\\Agent\\Blizzard Uninstaller.exe\" --lang=enUS --uid={uid} --displayname=\"X\"";
        var registry = new MemoryRegistry()
            .Program("Battle.net", "Battle.net", "Blizzard Entertainment", client, "\"C:\\ProgramData\\Battle.net\\Agent\\Blizzard Uninstaller.exe\" --lang=enUS -uid=battle.net --displayname=\"Battle.net\"", wow32: true)
            .Program("Overwatch", "Overwatch", "Blizzard Entertainment", overwatch, Uninstall("prometheus_enus"), wow32: true)
            .Program("W1R", "Warcraft: Remastered", "Blizzard Entertainment", warcraft, Uninstall("w1r"), wow32: true)
            .Program("PTR", "Overwatch Test", "Blizzard Entertainment", overwatch, Uninstall("prometheus_test"), wow32: true)
            .Program("New", "Something New", "Blizzard Entertainment", overwatch, Uninstall("brandnew"), wow32: true)
            .Program("Diablo II", "Diablo II", "Blizzard Entertainment", classic, "\"C:\\Games\\Diablo II\\Uninstall.exe\"", wow32: true);
        var processes = new FakeProcesses();
        var store = new BattleNetStore(StoreTestSupport.Places(folder, registry, processes)) { ClientStartTime = TimeSpan.FromMilliseconds(20) };
        var games = (await store.GetInstalledAsync(Ct).ListAsync()).OrderBy(g => g.Title).ToList();
        Assert.Equal([("D2", "Diablo II"), ("Pro", "Overwatch 2"), ("W1R", "Warcraft: Remastered")], games.Select(g => (g.StoreGameId, g.Title)));
        Assert.True(store.ClientInstalled);
        var unknown = new List<string>();
        BattleNetFiles.Installed(InstalledPrograms.Read(registry), unknown.Add);
        Assert.Equal(["brandnew"], unknown);

        // The launcher is not running: it is started first, then asked.
        var session = await store.LaunchAsync(games[1], Ct);
        Assert.Equal(2, processes.Started.Count);
        Assert.Empty(processes.Started[0].Arguments);
        Assert.Equal((Path.Combine(client, "Battle.net.exe"), "--exec=launch Pro"), (processes.Started[1].FileName, processes.Started[1].Arguments[0]));
        Assert.Equal("\"x\" \"--exec=launch Pro\"", CommandLine.Build("x", processes.Started[1].Arguments));
        Assert.Null(session.JobId);
        Assert.Equal([overwatch], session.InstallDirs);

        processes.Running.Add(new(new(7, 1), 1, "Battle.net", null));
        await store.LaunchAsync(games[2], Ct);
        Assert.Equal(3, processes.Started.Count);

        // A game from before the launcher is started by its own program.
        var old = await store.LaunchAsync(games[0], Ct);
        Assert.Equal(Path.Combine(classic, "Diablo II.exe"), processes.Started[^1].FileName);
        Assert.NotNull(old.JobId);
    }

    [Fact]
    public async Task A_helper_program_that_does_not_end_is_given_up_on()
    {
        if (OperatingSystem.IsWindows()) return;
        var result = await ToolRunner.RunAsync("/bin/sh", ["-c", "sleep 30"], null, TimeSpan.FromMilliseconds(200), Ct);
        Assert.True(result.TimedOut);
        Assert.Null(result.ExitCode);
        var printed = await ToolRunner.RunAsync("/bin/sh", ["-c", "echo \"$GREETING there\"; exit 4"], new Dictionary<string, string> { ["GREETING"] = "hello" }, TimeSpan.FromSeconds(10), Ct);
        Assert.Equal((4, "hello there\n"), (printed.ExitCode, printed.Output));
        Assert.Null((await ToolRunner.RunAsync("/nonexistent/program", [], null, TimeSpan.FromSeconds(1), Ct)).ExitCode);
    }
}

public class MergedLibraryTests
{
    private static App.Library.LibraryGame Copy(string store, string id, string title, bool installed = false, int minutes = 0, int? playedDaysAgo = null, string? cover = null, string? hero = null) =>
        new(new()
        {
            Store = store, StoreGameId = id, Title = title, Installed = installed, PlaytimeMinutes = minutes,
            LastPlayed = playedDaysAgo is { } days ? new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero).AddDays(-days) : null,
        }, new(cover, hero, null, null), true);

    [Fact]
    public void Copies_of_one_game_become_one_entry_that_adds_up_what_they_know()
    {
        App.Library.LibraryGame[] games =
        [
            Copy("steam", "1", "Hollow Harbor", minutes: 120, playedDaysAgo: 9, cover: "steam-cover"), Copy("gog", "2", "Hollow Harbor™", installed: true, minutes: 30, playedDaysAgo: 2, hero: "gog-hero"),
            Copy("epic", "3", "hollow harbor"), Copy("steam", "4", "Iron Circuit", installed: true, minutes: 5),
        ];
        var choices = new Dictionary<string, GameChoice> { ["steam:1"] = new(["Racing"], false), ["epic:3"] = new(["Favorites", "racing"], true) };
        var merged = App.Library.MergedLibrary.Build(games, id => choices.GetValueOrDefault(id, GameChoice.None));

        Assert.Equal(2, merged.Count);
        var harbor = merged.Single(g => g.Copies.Count == 3);
        // The installed copy is the one to start. Stores come in their fixed order.
        Assert.Equal("gog:2", harbor.Id);
        Assert.Equal(["steam:1", "gog:2", "epic:3"], harbor.Copies.Select(c => c.Id));
        Assert.Equal(150, harbor.PlaytimeMinutes);
        Assert.Equal(new DateTimeOffset(2026, 5, 30, 0, 0, 0, TimeSpan.Zero), harbor.LastPlayed);
        // Pictures come from the shown copy first, then from any other.
        Assert.Equal(("steam-cover", "gog-hero"), (harbor.Cover, harbor.Hero));
        Assert.Equal(["Favorites", "Racing"], harbor.Collections);
        Assert.Equal("steam:4", merged.Single(g => g.Copies.Count == 1).Id);
        Assert.Equal(["steam:1", "gog:2", "epic:3"], App.Library.MergedLibrary.CopiesOf(games, id => choices.GetValueOrDefault(id, GameChoice.None), "epic:3").Select(c => c.Id));
        Assert.Empty(App.Library.MergedLibrary.CopiesOf(games, _ => GameChoice.None, "epic:99"));
    }

    [Fact]
    public void The_users_choice_of_copy_and_their_corrections_win()
    {
        App.Library.LibraryGame[] games = [Copy("steam", "1", "Hollow Harbor"), Copy("gog", "2", "Hollow Harbor", installed: true), Copy("epic", "3", "Harbor (2019)")];
        var choices = new Dictionary<string, GameChoice> { ["steam:1"] = new([], false, Preferred: true) };
        Assert.Equal("steam:1", App.Library.MergedLibrary.Build(games, id => choices.GetValueOrDefault(id, GameChoice.None)).Single(g => g.Copies.Count == 2).Id);

        choices = new() { ["gog:2"] = new([], false, Separate: true), ["epic:3"] = new([], false, SameAs: "steam:1") };
        var merged = App.Library.MergedLibrary.Build(games, id => choices.GetValueOrDefault(id, GameChoice.None));
        Assert.Equal(2, merged.Count);
        Assert.Equal(["steam:1", "epic:3"], merged.Single(g => g.Copies.Count == 2).Copies.Select(c => c.Id));
        Assert.Equal("gog:2", merged.Single(g => g.Copies.Count == 1).Id);
    }

    [Fact]
    public void Taking_a_game_apart_also_undoes_what_was_joined_to_it_by_hand()
    {
        using var folder = new TempFolder();
        var choices = new GameChoices(Path.Combine(folder.Path, "games.json"));
        Assert.True(choices.SetSameAs("epic:3", "steam:1"));
        Assert.True(choices.SetSeparate("steam:1", true));
        Assert.Null(choices.For("epic:3").SameAs);
        // Joining it again by hand takes the separation back.
        Assert.True(choices.SetSameAs("steam:1", "epic:3"));
        Assert.False(choices.For("steam:1").Separate);
    }

    [Fact]
    public void Playtime_is_measured_from_the_games_first_window_to_its_end()
    {
        var clock = new App.Library.PlayClock();
        var start = new DateTimeOffset(2026, 6, 1, 20, 0, 0, TimeSpan.Zero);
        Assert.Null(clock.Observe(null, false, start));
        // The launcher's five minutes before the game shows are not play.
        Assert.Null(clock.Observe("gog:2", false, start));
        Assert.Null(clock.Observe("gog:2", true, start.AddMinutes(5)));
        Assert.Null(clock.Observe("gog:2", true, start.AddMinutes(30)));
        Assert.Null(clock.Observe("gog:2", false, start.AddMinutes(47)));
        Assert.Equal(("gog:2", 42), clock.Observe(null, false, start.AddMinutes(47).AddSeconds(20)));
        Assert.Null(clock.Observe(null, false, start.AddMinutes(50)));

        // A game that never showed a window was not played, and one game following another ends the first.
        Assert.Null(clock.Observe("epic:3", false, start.AddHours(1)));
        Assert.Null(clock.Observe(null, false, start.AddHours(2)));
        Assert.Null(clock.Observe("epic:3", true, start.AddHours(3)));
        Assert.Equal(("epic:3", 10), clock.Observe("steam:1", true, start.AddHours(3).AddMinutes(10)));
        Assert.Equal(("steam:1", 0), clock.Observe(null, false, start.AddHours(3).AddMinutes(10).AddSeconds(20)));
    }
}
