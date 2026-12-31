using System.IO.Pipes;
using App.Core;
using App.Core.Diagnostics;
using App.Core.Focus;
using App.Core.Input;
using App.Core.Safety;
using App.Core.Session;
using App.Host;
using App.Platform.Sim;
using App.Protocol;

namespace App.Tests.Simulation;

/// <summary>The host over a real pipe, in real time.</summary>
public sealed class IpcTests : IAsyncLifetime
{
    private readonly string _pipe = "gm-test-" + Guid.NewGuid().ToString("N")[..8];
    private readonly CancellationTokenSource _stop = new();
    private readonly string _home = Directory.CreateTempSubdirectory("gm-ipc-").FullName;
    private Task _host = Task.CompletedTask;
    private readonly SimUpdates _updates = new("1.4.2", TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(50));
    private App.Core.Updates.Updater _updater = null!;
    private App.Core.Updates.UpdateChoice? _saved;
    private volatile bool _demoAsked;
    private volatile int _refreshAsked;
    private readonly FakeWeb _web = new();
    private readonly ListLog _log = new();
    private readonly List<App.Core.Platform.PowerAction> _powerAsked = [];
    private SimSteam _steam = null!;
    private readonly ManualTime _pinTime = new();
    private HostLibrary _library = null!;
    private SimWorld _world = null!;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        var world = _world = new SimWorld(TimeProvider.System);
        var platform = SimPlatform.Create(world);
        var store = new SnapshotStore(Path.Combine(_home, "snapshot.json"));
        var engine = new SessionEngine(platform, new DirectSafetyNet(store, platform, NullLog.Instance), new("test"), new(),
            new(WindowClassifier.BuiltInRules()), TimeProvider.System, NullLog.Instance);
        _steam = new SimSteam(world, _home);
        _steam.AddApp(620, "Portal 2");
        var own = new SimUserStore(world);
        _library = new HostLibrary(platform, new(), new(_home), _log, [new SimStore(world), .. SimSideStore.ForDemo(world), own], withSteam: true, _web);
        var server = new HostServer(_pipe, "test", platform.Name, engine, _library.Library, _log, _ =>
        {
            var ui = world.StartProcess("ui");
            return (world.OpenWindow(ui.Pid, "UI").Handle, ui.Pid);
        }, world.Signal, new DiagnosticsExport(new(_home), platform, new(), TimeProvider.System),
            _updater = new(_updates, () => _saved ?? App.Core.Updates.UpdateChoice.Ask, choice => _saved = choice, NullLog.Instance),
            () => _demoAsked = true, () => _refreshAsked++, platform.Input.Report, Path.Combine(_home, "config.json"),
            platform.Audio, action => { lock (_powerAsked) _powerAsked.Add(action); return true; },
            new App.Core.Config.GameChoices(Path.Combine(_home, "games.json")), own, display: platform.Display, quick: platform.Quick, plans: new(platform.Power, NullLog.Instance), processorLimit: true, processes: platform.Processes, askSessionInSimulator: true,
            hiddenPin: new(Path.Combine(_home, "hidden-pin.json"), _pinTime));
        await _library.Library.RefreshInstalledAsync(_stop.Token);
        await _library.Library.RefreshOwnedAsync(_stop.Token);
        _host = Task.WhenAll(server.RunAsync(_stop.Token), SessionLoop.RunAsync(engine, world.Step, _stop.Token));
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        await _host.WaitAsync(TimeSpan.FromSeconds(10));
        _library.Dispose();
        Directory.Delete(_home, recursive: true);
    }

    private Task<HostClient> Connect(Action<HostMessage>? received = null) =>
        HostClient.ConnectAsync(_pipe, "test", 1, TimeSpan.FromSeconds(10), Ct, received);

    [Fact]
    public async Task Collections_and_a_games_own_setting_are_kept_by_the_host_and_sent_with_the_library()
    {
        var libraries = new List<LibraryData>();
        await using var client = await Connect(m => { if (m is LibraryData l) lock (libraries) libraries.Add(l); });
        var before = Assert.IsType<LibraryData>(await client.SendAsync(new GetLibrary(), Ct));
        Assert.All(before.Games, g => Assert.Null(g.Collections));
        Assert.IsType<Ack>(await client.SendAsync(new SetGameCollection("sim:5001", "  Co-op   nights ", true), Ct));
        Assert.IsType<Ack>(await client.SendAsync(new SetGameOption("sim:5001", "keepShell", true), Ct));
        var after = Assert.IsType<LibraryData>(await client.SendAsync(new GetLibrary(), Ct));
        var game = after.Games.Single(g => g.Id == "sim:5001");
        Assert.Equal(["Co-op nights"], game.Collections);
        Assert.True(game.KeepShell);
        // Only a packaged app keeps the shell without being told to, and the user can still say no.
        Assert.All(after.Games.Where(g => g.Id != "sim:5001"), g => Assert.True(g.Collections is null && g.KeepShell == (g.Id == "xbox:7201")));
        Assert.IsType<Ack>(await client.SendAsync(new SetGameOption("xbox:7201", "keepShell", false), Ct));
        Assert.False((await Library(client)).Games.Single(g => g.Id == "xbox:7201").KeepShell);
        Assert.False(new App.Core.Config.GameChoices(Path.Combine(_home, "games.json")).For("xbox:7201").KeepShell);
        Assert.IsType<Ack>(await client.SendAsync(new SetGameOption("xbox:7201", "keepShell", true), Ct));
        Assert.Null(new App.Core.Config.GameChoices(Path.Combine(_home, "games.json")).For("xbox:7201").KeepShell);
        // Everyone who is connected hears about it.
        for (var i = 0; i < 200; i++)
        {
            lock (libraries) if (libraries.Any(l => l.Games.Any(g => g is { Id: "sim:5001", KeepShell: true }))) break;
            await Task.Delay(25, Ct);
        }
        lock (libraries) Assert.Contains(libraries, l => l.Games.Any(g => g is { Id: "sim:5001", KeepShell: true }));

        foreach (var request in new Request[]
                 {
                     new SetGameCollection("sim:99999", "Racing", true), new SetGameOption("no:game", "keepShell", true), new SetGameCollection(new string('x', 500), "Racing", true),
                 })
            Assert.StartsWith("not-found", (await Assert.ThrowsAsync<ProtocolException>(() => client.SendAsync(request, Ct))).Message);
        foreach (var request in new Request[]
                 {
                     new SetGameCollection("sim:5001", "", true), new SetGameCollection("sim:5001", "line\nbreak", true), new SetGameCollection("sim:5001", new string('n', 41), true),
                     new SetGameCollection("sim:5001", new string('n', 5000), true), new SetGameOption("sim:5001", "runAsAdmin", true), new SetGameOption("sim:5001", "", true),
                 })
            Assert.StartsWith("invalid", (await Assert.ThrowsAsync<ProtocolException>(() => client.SendAsync(request, Ct))).Message);

        Assert.IsType<Ack>(await client.SendAsync(new SetGameCollection("sim:5001", "co-op NIGHTS", false), Ct));
        Assert.Null(Assert.IsType<LibraryData>(await client.SendAsync(new GetLibrary(), Ct)).Games.Single(g => g.Id == "sim:5001").Collections);
    }

    [Fact]
    public async Task Hidden_games_leave_the_library_until_the_pin_is_entered()
    {
        var libraries = new List<LibraryData>();
        await using var client = await Connect(m => { if (m is LibraryData l) lock (libraries) libraries.Add(l); });
        Assert.Contains("hidden", client.Welcome.Features);
        var all = (await Library(client)).Games.Count;
        Assert.Equal(new HiddenLock(false, false) { Seq = 0 }, Assert.IsType<HiddenLock>(await client.SendAsync(new GetHiddenLock(), Ct)) with { Seq = 0 });

        // Hiding needs no PIN. The game is gone from what the UI is sent, for everyone who is connected.
        Assert.IsType<Ack>(await client.SendAsync(new SetGameOption("sim:5001", "hidden", true), Ct));
        Assert.DoesNotContain((await Library(client)).Games, g => g.Id == "sim:5001");
        Assert.Equal(all - 1, (await Library(client)).Games.Count);
        Assert.True(new App.Core.Config.GameChoices(Path.Combine(_home, "games.json")).For("sim:5001").Hidden);
        // It can still be asked for by its id, as a game that runs or a link to it would.
        Assert.StartsWith("no-pin", (await Refused(client, new UnlockHidden("1234"))).Message);
        // Showing it again is behind the lock, also for whoever knows its id without having been shown the game.
        Assert.StartsWith("locked", (await Refused(client, new SetGameOption("sim:5001", "hidden", false))).Message);
        Assert.True(new App.Core.Config.GameChoices(Path.Combine(_home, "games.json")).For("sim:5001").Hidden);

        // A PIN is four or six digits and nothing else.
        foreach (var bad in new[] { "", "123", "12345", "1234567", "12a4", "١٢٣٤", new string('1', 5000) })
            Assert.StartsWith("invalid", (await Refused(client, new SetHiddenPin(null, bad))).Message);
        Assert.True(Assert.IsType<HiddenLock>(await client.SendAsync(new SetHiddenPin(null, "4821"), Ct)).PinSet);
        var kept = File.ReadAllText(Path.Combine(_home, "hidden-pin.json"));
        Assert.DoesNotContain("4821", kept);
        Assert.DoesNotContain(_log.Lines, l => l.Contains("4821"));

        Assert.StartsWith("wrong-pin", (await Refused(client, new UnlockHidden("0000"))).Message);
        Assert.DoesNotContain((await Library(client)).Games, g => g.Id == "sim:5001");
        var open = Assert.IsType<HiddenLock>(await client.SendAsync(new UnlockHidden("4821"), Ct));
        Assert.True(open.Unlocked);
        var shown = (await Library(client)).Games;
        Assert.Equal(all, shown.Count);
        Assert.Equal("user", shown.Single(g => g.Id == "sim:5001").HiddenBy);
        Assert.All(shown.Where(g => g.Id != "sim:5001"), g => Assert.Null(g.HiddenBy));
        lock (libraries) Assert.Contains(libraries, l => l.Games.Any(g => g is { Id: "sim:5001", HiddenBy: "user" }));

        Assert.IsType<Ack>(await client.SendAsync(new LockHidden(), Ct));
        Assert.DoesNotContain((await Library(client)).Games, g => g.Id == "sim:5001");
        // A UI that connects starts locked, whatever the one before had open.
        Assert.True(Assert.IsType<HiddenLock>(await client.SendAsync(new UnlockHidden("4821"), Ct)).Unlocked);
        await using (var second = await Connect())
            Assert.DoesNotContain((await Library(second)).Games, g => g.Id == "sim:5001");

        // Another PIN needs the one so far.
        Assert.StartsWith("wrong-pin", (await Refused(client, new SetHiddenPin(null, "111111"))).Message);
        Assert.StartsWith("wrong-pin", (await Refused(client, new SetHiddenPin("9999", "111111"))).Message);
        Assert.IsType<HiddenLock>(await client.SendAsync(new SetHiddenPin("4821", "111111"), Ct));
        Assert.StartsWith("wrong-pin", (await Refused(client, new UnlockHidden("4821"))).Message);
        // Five wrong ones in a row cost a wait, and during it even the right PIN is not looked at.
        for (var i = 0; i < 3; i++) Assert.StartsWith("wrong-pin", (await Refused(client, new UnlockHidden("0000"))).Message);
        Assert.StartsWith("wait", (await Refused(client, new UnlockHidden("0000"))).Message);
        Assert.StartsWith("wait", (await Refused(client, new UnlockHidden("111111"))).Message);
        Assert.InRange(Assert.IsType<HiddenLock>(await client.SendAsync(new GetHiddenLock(), Ct)).WaitSeconds, 1, 30);
        _pinTime.Advance(31_000);
        Assert.True(Assert.IsType<HiddenLock>(await client.SendAsync(new UnlockHidden("111111"), Ct)).Unlocked);

        // Showing it again takes the mark away and leaves nothing behind in the file.
        Assert.IsType<Ack>(await client.SendAsync(new SetGameOption("sim:5001", "hidden", false), Ct));
        Assert.Null((await Library(client)).Games.Single(g => g.Id == "sim:5001").HiddenBy);
        Assert.Null(new App.Core.Config.GameChoices(Path.Combine(_home, "games.json")).For("sim:5001").Hidden);
        Assert.StartsWith("not-found", (await Refused(client, new SetGameOption("no:game", "hidden", true))).Message);
    }

    [Fact]
    public async Task A_game_hidden_in_steam_is_hidden_here_and_the_user_can_still_decide_otherwise()
    {
        await using var client = await Connect();
        Assert.Contains((await Library(client)).Games, g => g.Id == "steam:620");
        _steam.SetHidden([620, 99999]);
        await _library.Library.RefreshInstalledAsync(Ct);
        Assert.DoesNotContain((await Library(client)).Games, g => g.Id == "steam:620");
        Assert.Contains(_log.Lines, l => l.Contains("steam.hidden") && l.Contains("count=2"));

        Assert.IsType<HiddenLock>(await client.SendAsync(new SetHiddenPin(null, "123456"), Ct));
        Assert.IsType<HiddenLock>(await client.SendAsync(new UnlockHidden("123456"), Ct));
        Assert.Equal("steam", (await Library(client)).Games.Single(g => g.Id == "steam:620").HiddenBy);
        // "Show this game again" holds here although Steam goes on hiding it, also after the next lock.
        Assert.IsType<Ack>(await client.SendAsync(new SetGameOption("steam:620", "hidden", false), Ct));
        Assert.IsType<Ack>(await client.SendAsync(new LockHidden(), Ct));
        Assert.Null((await Library(client)).Games.Single(g => g.Id == "steam:620").HiddenBy);
        Assert.False(new App.Core.Config.GameChoices(Path.Combine(_home, "games.json")).For("steam:620").Hidden);
        // Hiding it again here is what Steam says anyway, so nothing of the user's is kept.
        Assert.IsType<Ack>(await client.SendAsync(new SetGameOption("steam:620", "hidden", true), Ct));
        Assert.Null(new App.Core.Config.GameChoices(Path.Combine(_home, "games.json")).For("steam:620").Hidden);
        Assert.DoesNotContain((await Library(client)).Games, g => g.Id == "steam:620");

        // Unhidden in Steam: back here at the next look.
        _steam.SetHidden([], removed: [620]);
        await _library.Library.RefreshInstalledAsync(Ct);
        Assert.Null((await Library(client)).Games.Single(g => g.Id == "steam:620").HiddenBy);
    }

    private async Task<LibraryData> Library(HostClient client) => Assert.IsType<LibraryData>(await client.SendAsync(new GetLibrary(), Ct));

    private static Task<ProtocolException> Refused(HostClient client, Request request) => Assert.ThrowsAsync<ProtocolException>(() => client.SendAsync(request, Ct));

    [Fact]
    public async Task A_games_display_can_be_set_to_what_the_display_lists_and_to_nothing_else()
    {
        await using var client = await Connect(_ => { });
        Assert.Contains("gameDisplay", client.Welcome.Features);
        var modes = Assert.IsType<DisplayModes>(await client.SendAsync(new GetDisplayModes(), Ct));
        Assert.Equal((1920, 1080, 60, false), (modes.Width, modes.Height, modes.RefreshHz, modes.Hdr));
        Assert.Contains(new DisplayModeDto(2560, 1440, 144), modes.Modes);
        Assert.All((await Library(client)).Games, g => Assert.Null(g.Display));

        Assert.IsType<Ack>(await client.SendAsync(new SetGameDisplay("sim:5001", 2560, 1440, 144, true), Ct));
        Assert.Equal(new GameDisplayDto(2560, 1440, 144, true), (await Library(client)).Games.Single(g => g.Id == "sim:5001").Display);
        var other = (await Library(client)).Games.First(g => g.Id != "sim:5001").Id;
        Assert.IsType<Ack>(await client.SendAsync(new SetGameDisplay(other, RefreshHz: 120), Ct));
        Assert.Equal(new GameDisplayDto(RefreshHz: 120), (await Library(client)).Games.Single(g => g.Id == other).Display);
        Assert.Equal(new App.Core.Platform.GameDisplay(2560, 1440, 144, true), new App.Core.Config.GameChoices(Path.Combine(_home, "games.json")).For("sim:5001").Display);

        foreach (var request in new Request[]
                 {
                     // Not listed by this display: the size, the rate at that size, the rate at any size.
                     new SetGameDisplay("sim:5001", 1600, 900), new SetGameDisplay("sim:5001", 3840, 2160, 144), new SetGameDisplay("sim:5001", RefreshHz: 75),
                     // Never a display at all.
                     new SetGameDisplay("sim:5001", Width: 1920), new SetGameDisplay("sim:5001", -1, -1), new SetGameDisplay("sim:5001", int.MaxValue, int.MaxValue, int.MaxValue),
                 })
            Assert.StartsWith("invalid", (await Assert.ThrowsAsync<ProtocolException>(() => client.SendAsync(request, Ct))).Message);
        Assert.StartsWith("not-found", (await Assert.ThrowsAsync<ProtocolException>(() => client.SendAsync(new SetGameDisplay("no:game", 1920, 1080), Ct))).Message);
        // What was refused changed nothing.
        Assert.Equal(new GameDisplayDto(2560, 1440, 144, true), (await Library(client)).Games.Single(g => g.Id == "sim:5001").Display);

        Assert.IsType<Ack>(await client.SendAsync(new SetGameDisplay("sim:5001"), Ct));
        Assert.Null((await Library(client)).Games.Single(g => g.Id == "sim:5001").Display);
    }

    [Fact]
    public async Task A_game_that_several_stores_have_is_one_entry_and_the_user_picks_the_copy()
    {
        await using var client = await Connect();
        Assert.Contains("copies", client.Welcome.Features);
        var library = await Library(client);
        // Three stores have this game. Two have it installed, and of those the better known store is shown.
        var game = library.Games.Single(g => g.Title == SimStore.Library[2].Title);
        Assert.Equal("gog:7001", game.Id);
        Assert.Equal([("gog:7001", "gog", true), ("epic:7101", "epic", false), ("sim:5002", "sim", true)], game.Copies!.Select(c => (c.Id, c.Store, c.Installed)));
        Assert.Equal(SimStore.Library[2].PlaytimeMinutes, game.PlaytimeMinutes);
        Assert.Equal(SimStore.Library[2].LastPlayed, game.LastPlayed);
        // A trademark sign in one store's title does not make it another game, and the installed copy is the one shown.
        var marked = library.Games.Single(g => g.Copies?.Any(c => c.Id == "gog:7003") == true);
        Assert.Equal(("sim:5005", SimStore.Library[5].Title), (marked.Id, marked.Title));
        Assert.Null(library.Games.Single(g => g.Id == "sim:5000").Copies);
        Assert.DoesNotContain(library.Games, g => g.Id is "sim:5002" or "epic:7101" or "gog:7003");

        Assert.IsType<Ack>(await client.SendAsync(new ChooseCopy("sim:5002"), Ct));
        game = (await Library(client)).Games.Single(g => g.Title == SimStore.Library[2].Title);
        Assert.Equal(("sim:5002", "sim", 3), (game.Id, game.Store, game.Copies!.Count));
        // A collection belongs to the game, whichever copy it was said about, and leaves all copies together.
        Assert.IsType<Ack>(await client.SendAsync(new SetGameCollection("gog:7001", "Racing", true), Ct));
        Assert.Equal(["Racing"], (await Library(client)).Games.Single(g => g.Id == "sim:5002").Collections);
        Assert.IsType<Ack>(await client.SendAsync(new SetGameCollection("sim:5002", "Racing", false), Ct));
        Assert.Null((await Library(client)).Games.Single(g => g.Id == "sim:5002").Collections);

        Assert.StartsWith("not-found", (await Refused(client, new ChooseCopy("sim:5000"))).Message);
        Assert.StartsWith("not-found", (await Refused(client, new ChooseCopy("gog:1"))).Message);
        Assert.StartsWith("not-found", (await Refused(client, new ChooseCopy(new string('x', 500)))).Message);
    }

    [Fact]
    public async Task A_wrong_match_is_taken_apart_and_a_missed_one_is_joined_by_hand()
    {
        await using var client = await Connect();
        Assert.IsType<Ack>(await client.SendAsync(new SetGameMatch("gog:7001", null, true), Ct));
        var library = await Library(client);
        Assert.Null(library.Games.Single(g => g.Id == "gog:7001").Copies);
        Assert.Equal(["epic:7101", "sim:5002"], library.Games.Single(g => g.Id == "sim:5002").Copies!.Select(c => c.Id));

        // Two titles no rule would put together.
        Assert.IsType<Ack>(await client.SendAsync(new SetGameMatch("gog:7004", "epic:7102", false), Ct));
        library = await Library(client);
        Assert.Equal(["gog:7004", "epic:7102"], library.Games.Single(g => g.Id == "gog:7004").Copies!.Select(c => c.Id));
        Assert.DoesNotContain(library.Games, g => g.Id == "epic:7102");
        // And back to what the titles say.
        Assert.IsType<Ack>(await client.SendAsync(new SetGameMatch("gog:7004", null, false), Ct));
        Assert.IsType<Ack>(await client.SendAsync(new SetGameMatch("gog:7001", null, false), Ct));
        library = await Library(client);
        Assert.Null(library.Games.Single(g => g.Id == "gog:7004").Copies);
        Assert.Equal(3, library.Games.Single(g => g.Id == "gog:7001").Copies!.Count);

        foreach (var request in new[]
                 {
                     // Two entries of one store, a game with itself, an unknown game, and both things at once.
                     new SetGameMatch("gog:7004", "gog:7005", false), new SetGameMatch("gog:7004", "sim:5002", false), new SetGameMatch("gog:7004", "gog:7004", false),
                     new SetGameMatch("gog:7004", "epic:1", false), new SetGameMatch("gog:7004", "epic:7102", true), new SetGameMatch("gog:7004", new string('x', 500), false),
                 })
            Assert.StartsWith("invalid", (await Refused(client, request)).Message);
        Assert.StartsWith("not-found", (await Refused(client, new SetGameMatch("gog:1", null, true))).Message);
    }

    [Fact]
    public async Task A_program_from_the_start_menu_becomes_a_game_and_can_be_taken_off_again()
    {
        await using var client = await Connect();
        Assert.Contains("programs", client.Welcome.Features);
        var programs = Assert.IsType<ProgramsData>(await client.SendAsync(new GetPrograms(), Ct)).Programs;
        Assert.Equal(10, programs.Count);
        Assert.Equal(("8001", "Pixel Kart Classic", "manual:8001", true), (programs[0].Id, programs[0].Name, programs[0].GameId, programs[0].Added));
        Assert.All(programs.Skip(1), p => Assert.False(p.Added));
        Assert.Contains("userList", (await Library(client)).Stores!.Single(s => s.Id == "manual").Features);

        var asked = _refreshAsked;
        Assert.Equal("manual:8003", Assert.IsType<GameAdded>(await client.SendAsync(new AddProgram("8003"), Ct)).GameId);
        Assert.Equal(asked + 1, _refreshAsked);
        await _library.Library.RefreshInstalledAsync(Ct);
        var added = (await Library(client)).Games.Single(g => g.Id == "manual:8003");
        Assert.Equal(("Dungeon Tiles", "manual", true), (added.Title, added.Store, added.Installed));
        Assert.True(Assert.IsType<ProgramsData>(await client.SendAsync(new GetPrograms(), Ct)).Programs.Single(p => p.Id == "8003").Added);

        // Only what the list holds is taken: never a path, and nothing that is not there.
        foreach (var id in new[] { @"C:\Windows\System32\cmd.exe", "9999", "", new string('8', 500) })
            Assert.StartsWith("not-found", (await Refused(client, new AddProgram(id))).Message);

        Assert.IsType<Ack>(await client.SendAsync(new SetGameCollection("manual:8003", "Racing", true), Ct));
        Assert.IsType<Ack>(await client.SendAsync(new RemoveGame("manual:8003"), Ct));
        await _library.Library.RefreshInstalledAsync(Ct);
        var library = await Library(client);
        Assert.DoesNotContain(library.Games, g => g.Id == "manual:8003");
        Assert.DoesNotContain(library.Games, g => g.Collections?.Contains("Racing") == true);
        // Games of a store are not the user's to take off a list.
        foreach (var id in new[] { "sim:5001", "gog:7001", "manual:8003", "manual:1", new string('x', 500) })
            Assert.StartsWith("not-found", (await Refused(client, new RemoveGame(id))).Message);
    }

    [Fact]
    public async Task The_volume_is_read_and_set_within_its_range()
    {
        await using var client = await Connect();
        var before = Assert.IsType<SystemData>(await client.SendAsync(new GetSystem(), Ct));
        Assert.Equal(0.6, before.Volume!.Value, 3);
        Assert.False(before.Muted);
        Assert.Equal(["sleep", "restart", "shutDown"], before.Power);
        var after = Assert.IsType<SystemData>(await client.SendAsync(new SetVolume(0.25), Ct));
        Assert.Equal(0.25, after.Volume!.Value, 3);
        foreach (var level in new[] { -0.01, 1.01, 50, double.MaxValue })
            Assert.StartsWith("invalid", (await Assert.ThrowsAsync<ProtocolException>(() => client.SendAsync(new SetVolume(level), Ct))).Message);
        Assert.Equal(0.25, Assert.IsType<SystemData>(await client.SendAsync(new GetSystem(), Ct)).Volume!.Value, 3);
    }

    [Fact]
    public async Task Brightness_radios_and_power_plans_are_read_and_set_and_nothing_else_is_taken()
    {
        await using var client = await Connect();
        var before = Assert.IsType<SystemData>(await client.SendAsync(new GetSystem(), Ct));
        Assert.Equal((0.6, true, true), (before.Brightness, before.Wifi, before.Bluetooth));
        // No session yet: nothing would put a power plan back, so none is offered.
        Assert.Null(before.Plans);
        Assert.StartsWith("unsupported", (await Assert.ThrowsAsync<ProtocolException>(() => client.SendAsync(new SetPowerPlan("51000000-0000-4000-8000-000000000002"), Ct))).Message);

        Assert.Equal(0.3, Assert.IsType<SystemData>(await client.SendAsync(new SetBrightness(0.3), Ct)).Brightness!.Value, 3);
        foreach (var level in new[] { -0.01, 1.01, 50, double.MaxValue })
            Assert.StartsWith("invalid", (await Assert.ThrowsAsync<ProtocolException>(() => client.SendAsync(new SetBrightness(level), Ct))).Message);
        Assert.False(Assert.IsType<SystemData>(await client.SendAsync(new SetRadio("bluetooth", false), Ct)).Bluetooth);
        Assert.True(Assert.IsType<SystemData>(await client.SendAsync(new SetRadio("bluetooth", true), Ct)).Bluetooth);
        Assert.False(Assert.IsType<SystemData>(await client.SendAsync(new SetRadio("wifi", false), Ct)).Wifi);
        foreach (var radio in new[] { "Wifi", "wi-fi", "", "nfc", "bluetooth off", "wifi;bluetooth" })
            Assert.StartsWith("invalid", (await Assert.ThrowsAsync<ProtocolException>(() => client.SendAsync(new SetRadio(radio, false), Ct))).Message);

        await client.SendAsync(new EnterSession(), Ct);
        SystemData? inSession = null;
        for (var i = 0; i < 200 && inSession?.Plans is null; i++)
        {
            await Task.Delay(25, Ct);
            inSession = Assert.IsType<SystemData>(await client.SendAsync(new GetSystem(), Ct));
        }
        Assert.Equal(["Balanced", "High performance", "Power saver"], inSession!.Plans!.Select(p => p.Name));
        Assert.Equal("51000000-0000-4000-8000-000000000001", inSession.Plan);
        var chosen = Assert.IsType<SystemData>(await client.SendAsync(new SetPowerPlan("51000000-0000-4000-8000-000000000002"), Ct));
        Assert.Equal("51000000-0000-4000-8000-000000000002", chosen.Plan);
        // Only a plan this PC lists: no other id, no name, no command.
        foreach (var id in new[] { "381b4222-f694-41f0-9685-ff5bb260df2e", "High performance", "", "51000000-0000-4000-8000-000000000002 /f" })
            Assert.StartsWith("invalid", (await Assert.ThrowsAsync<ProtocolException>(() => client.SendAsync(new SetPowerPlan(id), Ct))).Message);
        Assert.Equal("51000000-0000-4000-8000-000000000002", Assert.IsType<SystemData>(await client.SendAsync(new GetSystem(), Ct)).Plan);
    }

    [Fact]
    public async Task The_processor_limit_takes_six_steps_in_a_session_and_nothing_outside_one()
    {
        await using var client = await Connect();
        var before = Assert.IsType<SystemData>(await client.SendAsync(new GetSystem(), Ct));
        // No session: nothing would take the limit away again, so it is not offered.
        Assert.Null(before.ProcessorLimit);
        Assert.StartsWith("unsupported", (await Assert.ThrowsAsync<ProtocolException>(() => client.SendAsync(new SetProcessorLimit(70), Ct))).Message);

        await client.SendAsync(new EnterSession(), Ct);
        SystemData? inSession = null;
        for (var i = 0; i < 200 && inSession?.ProcessorLimit is null; i++)
        {
            await Task.Delay(25, Ct);
            inSession = Assert.IsType<SystemData>(await client.SendAsync(new GetSystem(), Ct));
        }
        Assert.Equal(100, inSession!.ProcessorLimit);
        foreach (var percent in new[] { 0, 49, 75, 101, -70, int.MinValue })
            Assert.StartsWith("invalid", (await Assert.ThrowsAsync<ProtocolException>(() => client.SendAsync(new SetProcessorLimit(percent), Ct))).Message);

        var limited = Assert.IsType<SystemData>(await client.SendAsync(new SetProcessorLimit(70), Ct));
        Assert.Equal(70, limited.ProcessorLimit);
        // The user's plan is still the one shown, and the copy is not among the plans to choose.
        Assert.Equal("51000000-0000-4000-8000-000000000001", limited.Plan);
        Assert.Equal(3, limited.Plans!.Count);
        Assert.StartsWith("invalid", (await Assert.ThrowsAsync<ProtocolException>(() => client.SendAsync(new SetPowerPlan(App.Core.Platform.PowerLimit.Plan.ToString()), Ct))).Message);
        Assert.Equal(100, Assert.IsType<SystemData>(await client.SendAsync(new SetProcessorLimit(100), Ct)).ProcessorLimit);
    }

    [Fact]
    public async Task Power_takes_three_fixed_words_and_nothing_else()
    {
        await using var client = await Connect();
        foreach (var word in new[] { "Sleep", "hibernate", "shutdown", "shutDown /f", "", "restart now" })
            Assert.StartsWith("invalid", (await Assert.ThrowsAsync<ProtocolException>(() => client.SendAsync(new PowerOff(word), Ct))).Message);
        lock (_powerAsked) Assert.Empty(_powerAsked);
        Assert.IsType<Ack>(await client.SendAsync(new PowerOff("sleep"), Ct));
        Assert.IsType<Ack>(await client.SendAsync(new PowerOff("restart"), Ct));
        Assert.IsType<Ack>(await client.SendAsync(new PowerOff("shutDown"), Ct));
        lock (_powerAsked) Assert.Equal([App.Core.Platform.PowerAction.Sleep, App.Core.Platform.PowerAction.Restart, App.Core.Platform.PowerAction.ShutDown], _powerAsked);
    }

    [Fact]
    public void A_restart_waits_until_the_session_has_ended_and_sleep_does_not()
    {
        var platform = (SimPlatform)SimPlatform.Create(new SimWorld(TimeProvider.System)).Power;
        var ended = 0;
        var requests = new PowerRequests(platform, () => ended++, NullLog.Instance);
        Assert.True(requests.Ask(App.Core.Platform.PowerAction.Sleep));
        Assert.Equal(App.Core.Platform.PowerAction.Sleep, platform.LastPowerAction);
        Assert.Equal(0, ended);
        Assert.Null(requests.Waiting);

        Assert.True(requests.Ask(App.Core.Platform.PowerAction.Restart));
        Assert.Equal(1, ended);
        // Nothing has happened to the PC yet: the session ends first.
        Assert.Equal(App.Core.Platform.PowerAction.Sleep, platform.LastPowerAction);
        Assert.Equal(App.Core.Platform.PowerAction.Restart, requests.Waiting);
        requests.CarryOut(desktopBack: true);
        Assert.Equal(App.Core.Platform.PowerAction.Restart, platform.LastPowerAction);
    }

    [Fact]
    public void Without_a_request_the_end_of_the_host_does_nothing_to_the_pc()
    {
        var platform = (SimPlatform)SimPlatform.Create(new SimWorld(TimeProvider.System)).Power;
        new PowerRequests(platform, () => { }, NullLog.Instance).CarryOut(desktopBack: true);
        Assert.Null(platform.LastPowerAction);
    }

    [Fact]
    public async Task The_choice_between_the_full_session_and_safe_mode_is_open_until_it_is_made()
    {
        await using var client = await Connect();
        var before = Assert.IsType<SettingsData>(await client.SendAsync(new GetSettings(), Ct));
        Assert.True(before.SessionUndecided);
        // Another setting does not answer it.
        Assert.True(Assert.IsType<SettingsData>(await client.SendAsync(new SetSetting("focus.guard", "off"), Ct)).SessionUndecided);
        // Either answer does, safe mode as much as the full session.
        var safe = Assert.IsType<SettingsData>(await client.SendAsync(new SetSetting("session.safeMode", "on"), Ct));
        Assert.False(safe.SessionUndecided);
        Assert.Equal("on", safe.Settings.Single(s => s.Name == "session.safeMode").Value);
        var full = Assert.IsType<SettingsData>(await client.SendAsync(new SetSetting("session.safeMode", "off"), Ct));
        Assert.Equal((false, "off"), (full.SessionUndecided, full.Settings.Single(s => s.Name == "session.safeMode").Value));
        Assert.True(App.Core.Config.UserSettings.SessionDecided(Path.Combine(_home, "config.json")));
    }

    [Fact]
    public async Task Settings_are_read_and_only_offered_values_are_stored()
    {
        await using var client = await Connect();
        Assert.Contains("settings", client.Welcome.Features);
        var config = Path.Combine(_home, "config.json");
        var before = Assert.IsType<SettingsData>(await client.SendAsync(new GetSettings(), Ct));
        Assert.False(File.Exists(config));
        Assert.Equal("on", before.Settings.Single(s => s.Name == "focus.guard").Value);
        Assert.Equal(["2000", "3000", "5000"], before.Settings.Single(s => s.Name == "input.exitHoldMs").Allowed);
        Assert.All(before.Settings, s => Assert.NotEmpty(s.Allowed));

        var after = Assert.IsType<SettingsData>(await client.SendAsync(new SetSetting("focus.guard", "off"), Ct));
        Assert.Equal("off", after.Settings.Single(s => s.Name == "focus.guard").Value);
        Assert.Equal("off", App.Core.Config.FeatureFlags.Load(config).Get(App.Core.Config.FeatureFlags.GuardEnabled));
        lock (_log.Lines) Assert.Contains(_log.Lines, l => l.StartsWith("settings.changed name=focus.guard value=off", StringComparison.Ordinal));

        // What the settings screen does not offer is refused, whoever asks: other flags, other values, and anything long.
        var written = File.ReadAllText(config);
        foreach (var (name, value) in new[]
                 {
                     ("input.exitHoldMs", "0"), ("input.exitHoldMs", "1"), ("input.exitShortcut", "f1"), ("update.source", "https://example.com"),
                     ("focus.guard", "maybe"), ("no.such.flag", "on"), ("", ""), (new string('a', 65), "on"), ("focus.guard", new string('o', 65)),
                 })
        {
            var refused = await Assert.ThrowsAsync<ProtocolException>(() => client.SendAsync(new SetSetting(name, value), Ct));
            Assert.StartsWith("invalid", refused.Message);
        }
        Assert.Equal(written, File.ReadAllText(config));

        // Other values in the file stay as they are when one is changed.
        File.WriteAllText(config, """{ "flags": { "focus.guard": "off", "focus.exitGraceMs": 3500 }, "note": "mine" }""");
        await client.SendAsync(new SetSetting("input.exitHoldMs", "5000"), Ct);
        var flags = App.Core.Config.FeatureFlags.Load(config);
        Assert.Equal("5000", flags.Get(App.Core.Config.FeatureFlags.ExitHoldMs));
        Assert.Equal("off", flags.Get(App.Core.Config.FeatureFlags.GuardEnabled));
        Assert.Equal("3500", flags.Get(App.Core.Config.FeatureFlags.ExitGraceMs));
    }

    [Fact]
    public async Task Updates_wait_for_the_users_yes_and_then_report_each_step()
    {
        var seen = new List<UpdatesChanged>();
        var ready = new TaskCompletionSource();
        await using var client = await Connect(m =>
        {
            if (m is not UpdatesChanged u) return;
            lock (seen) seen.Add(u);
            if (u.Ready) ready.TrySetResult();
        });
        Assert.Equal(["demo", "updates", "stores", "pads", "settings", "system", "choices", "copies", "programs", "gameDisplay", "interrupters", "hidden"], client.Welcome.Features);
        var before = Assert.IsType<UpdatesChanged>(await client.SendAsync(new GetUpdates(), Ct));
        Assert.Equal(("ask", "1.4.2", null, false), (before.Choice, before.Current, before.Available, before.Ready));
        // Nothing was asked of anyone yet. Give it time to prove that.
        await Task.Delay(200, Ct);
        Assert.Empty(seen);

        var answer = Assert.IsType<UpdatesChanged>(await client.SendAsync(new ChooseUpdates(true), Ct));
        Assert.Equal("on", answer.Choice);
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        Assert.Equal(App.Core.Updates.UpdateChoice.On, _saved);
        lock (seen) Assert.Equal(("on", "1.5.0", true), (seen[^1].Choice, seen[^1].Available, seen[^1].Ready));
        Assert.False(_updates.InstallRequested);
        Assert.True(_updater.InstallOnExit());
        Assert.True(_updates.InstallRequested);
    }

    [Fact]
    public async Task A_no_to_updates_is_remembered_and_nothing_is_looked_up()
    {
        await using var client = await Connect();
        var answer = Assert.IsType<UpdatesChanged>(await client.SendAsync(new ChooseUpdates(false), Ct));
        Assert.Equal(("off", null), (answer.Choice, answer.Available));
        await Task.Delay(300, Ct);
        Assert.Equal(App.Core.Updates.UpdateChoice.Off, _saved);
        Assert.Null(_updater.Status.Available);
        Assert.False(_updater.InstallOnExit());
    }

    [Fact]
    public async Task The_library_names_its_stores_and_carries_install_state_and_pictures()
    {
        var cover = _steam.AddArt(620, "library_600x900.jpg", [0xFF, 0xD8, 1]);
        _steam.AddApp(730, "Counter-Strike 2", stateFlags: 1026, toDownload: 1000, downloaded: 500);
        var pushed = new TaskCompletionSource<LibraryData>();
        await using var client = await Connect(m => { if (m is LibraryData { Seq: 0 } data) pushed.TrySetResult(data); });
        Assert.Contains("stores", client.Welcome.Features);
        await _library.Library.RefreshInstalledAsync(Ct);
        await _library.Library.RefreshArtAsync(mayDownload: false, Ct);

        // The change arrives by itself, without being asked for.
        var library = await pushed.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        var steam = library.Stores!.Single(s => s.Id == "steam");
        Assert.Equal((true, false, "notSignedIn"), (steam.ClientInstalled, steam.SignedIn, steam.Problem));
        Assert.Equal(["ownedGames", "install", "playtime", "achievements", "friends"], steam.Features);
        Assert.Null(library.Stores!.Single(s => s.Id == "sim").Problem);

        library = Assert.IsType<LibraryData>(await client.SendAsync(new GetLibrary(), Ct));
        var portal = library.Games.Single(g => g.Id == "steam:620");
        Assert.Equal(("ready", cover, true, false), (portal.State, portal.Cover, portal.Installed, portal.Owned));
        var updating = library.Games.Single(g => g.Id == "steam:730");
        Assert.Equal(("working", 0.375), (updating.State, updating.Progress));
    }

    [Fact]
    public async Task Signing_in_to_steam_checks_the_key_keeps_it_encrypted_and_never_logs_it()
    {
        const string key = "ABCDEF0123456789ABCDEF0123456789";
        await using var client = await Connect();
        // Not the shape of a key: refused without asking anyone.
        var refused = await Assert.ThrowsAsync<ProtocolException>(() => client.SendAsync(new SignInStore("steam", "hunter2"), Ct));
        Assert.StartsWith("keyRefused", refused.Message);
        Assert.Empty(_web.Asked);
        Assert.StartsWith("not-found", (await Assert.ThrowsAsync<ProtocolException>(() => client.SendAsync(new SignInStore("sim", key), Ct))).Message);

        _web.Answer("GetPlayerSummaries", "", System.Net.HttpStatusCode.Forbidden);
        Assert.StartsWith("keyRefused", (await Assert.ThrowsAsync<ProtocolException>(() => client.SendAsync(new SignInStore("steam", key), Ct))).Message);

        _web.Answer("GetPlayerSummaries", """{"response":{"players":[{"steamid":"1","personaname":"Sim Player"}]}}""");
        _web.Answer("GetOwnedGames", """{"response":{"game_count":1,"games":[{"appid":440,"name":"Team Fortress 2","playtime_forever":61}]}}""");
        var signedIn = Assert.IsType<SignedIn>(await client.SendAsync(new SignInStore("steam", key.ToLowerInvariant()), Ct));
        Assert.Equal(("steam", "Sim Player"), (signedIn.Store, signedIn.Account));
        Assert.Equal(1, _refreshAsked);
        // The account that last signed in to Steam on this PC was used, and Steam was the only one asked.
        Assert.All(_web.Asked, a => Assert.StartsWith("https://api.steampowered.com/", a));
        Assert.Contains($"steamids={SimSteam.UserId}", _web.Asked[^1]);
        Assert.DoesNotContain(_log.Lines, l => l.Contains(key, StringComparison.OrdinalIgnoreCase));

        await _library.Library.RefreshOwnedAsync(Ct);
        var library = Assert.IsType<LibraryData>(await client.SendAsync(new GetLibrary(), Ct));
        Assert.Equal((false, true, 61, "notInstalled"), library.Games.Where(g => g.Id == "steam:440").Select(g => (g.Installed, g.Owned, g.PlaytimeMinutes, g.State)).Single());
        Assert.Equal((true, null), library.Stores!.Where(s => s.Id == "steam").Select(s => (s.SignedIn, s.Problem)).Single());

        Assert.IsType<Ack>(await client.SendAsync(new SignOutStore("steam"), Ct));
        await _library.Library.RefreshOwnedAsync(Ct);
        library = Assert.IsType<LibraryData>(await client.SendAsync(new GetLibrary(), Ct));
        Assert.Equal((false, "notSignedIn"), library.Stores!.Where(s => s.Id == "steam").Select(s => (s.SignedIn, s.Problem)).Single());
        // What the account owned is still remembered; it is simply not refreshed any more.
        Assert.Contains(library.Games, g => g.Id == "steam:440");
    }

    [Fact]
    public async Task Installing_removing_and_opening_things_are_handed_to_steam_and_only_for_known_games()
    {
        await using var client = await Connect();
        Assert.IsType<Ack>(await client.SendAsync(new InstallGame("steam:620"), Ct));
        Assert.IsType<Ack>(await client.SendAsync(new UninstallGame("steam:620"), Ct));
        Assert.IsType<Ack>(await client.SendAsync(new OpenInStore("steam", "storePage", "steam:620"), Ct));
        Assert.IsType<Ack>(await client.SendAsync(new OpenInStore("steam", "workshop", "steam:620"), Ct));
        Assert.IsType<Ack>(await client.SendAsync(new OpenInStore("steam", "downloads"), Ct));
        Assert.IsType<Ack>(await client.SendAsync(new OpenInStore("steam", "chat", FriendId: "76561197960269970"), Ct));
        Assert.Equal(["steam://install/620", "steam://uninstall/620", "steam://store/620", "steam://url/SteamWorkshopPage/620", "steam://open/downloads", "steam://friends/message/76561197960269970"],
            _world.SteamReceived);

        foreach (var bad in new Request[]
        {
            new InstallGame("steam:999999"), new InstallGame("sim:99"), new UninstallGame("nonsense"), new OpenInStore("steam", "storePage", "sim:5000"),
            new OpenInStore("steam", "console"), new OpenInStore("steam", "chat", FriendId: "calc.exe"), new OpenInStore("sim", "friends"), new SignOutStore("sim"),
        })
            await Assert.ThrowsAsync<ProtocolException>(() => client.SendAsync(bad, Ct));
        Assert.Equal(6, _world.SteamReceived.Count);
        Assert.IsType<Ack>(await client.SendAsync(new RefreshLibrary(), Ct));
        // The two requests Steam took made the library look again; the refused ones did not.
        Assert.Equal(3, _refreshAsked);
    }

    [Fact]
    public async Task The_simulators_store_installs_and_removes_and_has_achievements()
    {
        await using var client = await Connect();
        var store = _library.Library.Stores.OfType<SimStore>().Single();
        store.InstallTime = TimeSpan.FromMilliseconds(400);
        var wanted = SimStore.Library.First(g => !g.Installed).Id;
        async Task<GameDto> Now()
        {
            await _library.Library.RefreshInstalledAsync(Ct);
            return Assert.IsType<LibraryData>(await client.SendAsync(new GetLibrary(), Ct)).Games.Single(g => g.Id == wanted);
        }

        Assert.Equal(("notInstalled", false, true), ((await Now()).State, (await Now()).Installed, (await Now()).Owned));
        Assert.IsType<Ack>(await client.SendAsync(new InstallGame(wanted), Ct));
        Assert.Equal(1, _refreshAsked);
        var during = await Now();
        Assert.Equal(("working", true), (during.State, during.Installed));
        Assert.InRange(during.Progress ?? -1, 0, 1);
        await Task.Delay(500, Ct);
        var after = await Now();
        Assert.Equal(("ready", true, true), (after.State, after.Installed, after.SizeBytes > 0));
        Assert.IsType<Ack>(await client.SendAsync(new UninstallGame(wanted), Ct));
        Assert.Equal(("notInstalled", false, true), ((await Now()).State, (await Now()).Installed, (await Now()).Owned));

        var played = SimStore.Library.First(g => g.PlaytimeMinutes > 1200 && int.Parse(g.StoreGameId) % 3 != 0);
        var achievements = Assert.IsType<AchievementsData>(await client.SendAsync(new GetAchievements(played.Id), Ct));
        Assert.Equal((played.Id, null, true), (achievements.GameId, achievements.Problem, achievements.Fresh));
        Assert.Equal(played.PlaytimeMinutes / 600, achievements.Achievements.Count(a => a.Unlocked));
        Assert.Contains(achievements.Achievements, a => a is { Hidden: true, Description: null });
    }

    [Fact]
    public async Task Achievements_and_friends_answer_with_a_reason_when_not_signed_in()
    {
        await using var client = await Connect();
        var achievements = Assert.IsType<AchievementsData>(await client.SendAsync(new GetAchievements("steam:620"), Ct));
        Assert.Equal(("steam:620", 0, "notSignedIn", false), (achievements.GameId, achievements.Achievements.Count, achievements.Problem, achievements.Fresh));
        var friends = Assert.IsType<FriendsData>(await client.SendAsync(new GetFriends(), Ct));
        // The simulator's store has friends and needs no account. Steam's are missing, and the answer says why.
        Assert.Equal((10, "notSignedIn", false), (friends.Friends.Count, friends.Problem, friends.Fresh));
        Assert.All(friends.Friends, f => Assert.Equal("sim", f.Store));
        Assert.Contains(friends.Friends, f => f is { Status: "online", GameTitle: not null });
        await Assert.ThrowsAsync<ProtocolException>(() => client.SendAsync(new GetAchievements("steam:1"), Ct));
        Assert.Empty(_web.Asked);
    }

    [Fact]
    public async Task A_frame_report_is_accepted_and_nonsense_is_refused()
    {
        await using var client = await Connect();
        Assert.IsType<Ack>(await client.SendAsync(new ReportFrames("idle", 600, 0, 16.7, 0.9, 0.2, 60), Ct));
        foreach (var nonsense in new[] { new ReportFrames("whenever", 600, 0, 16.7, 0.9, 0.2, 60), new ReportFrames("idle", -1, 0, 16.7, 0.9, 0.2, 60), new ReportFrames("idle", 600, 0, -16.7, 0.9, 0.2, 60) })
            Assert.StartsWith("invalid", (await Assert.ThrowsAsync<ProtocolException>(() => client.SendAsync(nonsense, Ct))).Message);
        // The connection is still good after a refusal.
        Assert.IsType<Ack>(await client.SendAsync(new ReportFrames("leaving", 10, 1, 33.3, 2, 0.5, 144), Ct));
    }

    [Fact]
    public async Task The_ui_can_pass_on_a_controller_the_host_cannot_read_and_nonsense_is_refused()
    {
        await using var client = await Connect();
        Assert.Contains("pads", client.Welcome.Features);
        Assert.IsType<Ack>(await client.SendAsync(new ReportPad(0x0030, 0.25, -1, 0, 1), Ct));
        Assert.Equal((PadButtons.Back | PadButtons.Start, 0.25f, -1f), (_world.ReportedPad!.Value.Buttons, _world.ReportedPad.Value.LeftX, _world.ReportedPad.Value.LeftY));
        foreach (var nonsense in new[] { new ReportPad(0x0400, 0, 0, 0, 0), new ReportPad(-1, 0, 0, 0, 0), new ReportPad(0, 2, 0, 0, 0), new ReportPad(0, 0, double.MaxValue, 0, 0) })
            Assert.StartsWith("invalid", (await Assert.ThrowsAsync<ProtocolException>(() => client.SendAsync(nonsense, Ct))).Message);
        Assert.Equal(PadButtons.Back | PadButtons.Start, _world.ReportedPad!.Value.Buttons);
    }

    [Fact]
    public async Task The_demo_can_be_asked_for_where_the_host_offers_it()
    {
        await using var client = await Connect();
        Assert.IsType<Ack>(await client.SendAsync(new StartDemo(), Ct));
        Assert.True(_demoAsked);
    }

    [Fact]
    public async Task Diagnostics_can_be_previewed_and_written_over_the_pipe()
    {
        await using var client = await Connect();
        var preview = Assert.IsType<DiagnosticsData>(await client.SendAsync(new ExportDiagnostics(Preview: true), Ct));
        Assert.Null(preview.Path);
        Assert.Contains(preview.Entries, e => e is { Name: "system.json", Bytes: > 0, Contains.Length: > 0 });
        Assert.False(Directory.Exists(Path.Combine(_home, "exports")));

        var written = Assert.IsType<DiagnosticsData>(await client.SendAsync(new ExportDiagnostics(Preview: false), Ct));
        Assert.True(File.Exists(written.Path));
        Assert.StartsWith(Path.Combine(_home, "exports"), written.Path);
        Assert.Equal(preview.Entries.Select(e => e.Name), written.Entries.Select(e => e.Name));
    }

    // From a real PC, version 1.0.0: "Leave to the desktop" in the menu did nothing. The menu asks the PC for its
    // volume, brightness and power plans while it is open, on the same connection the request to leave comes in on.
    [Fact]
    public async Task A_request_that_hangs_in_Windows_holds_up_neither_leaving_nor_anything_else_the_session_needs()
    {
        var home = new TaskCompletionSource();
        var desktop = new TaskCompletionSource();
        var states = new List<string>();
        await using var client = await Connect(m =>
        {
            if (m is not SessionChanged s) return;
            lock (states) states.Add(s.State);
            if (s.State == "home") home.TrySetResult();
            if (s.State == "desktop" && home.Task.IsCompleted) desktop.TrySetResult();
        });
        await client.SendAsync(new EnterSession(), Ct);
        await home.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        using var held = new ManualResetEventSlim();
        _world.AudioHeld = held;
        try
        {
            // The menu's question about the PC, which the sound device never answers. And a second one behind it.
            var stuck = client.SendAsync(new GetSystem(), Ct);
            var behind = client.SendAsync(new GetSettings(), Ct);
            await Task.Delay(200, Ct);
            Assert.False(stuck.IsCompleted || behind.IsCompleted);
            Assert.IsType<LibraryData>(await client.SendAsync(new GetLibrary(), Ct).WaitAsync(TimeSpan.FromSeconds(5), Ct));
            Assert.IsType<Ack>(await client.SendAsync(new ExitSession(), Ct).WaitAsync(TimeSpan.FromSeconds(5), Ct));
            await desktop.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
            // The way out is said before it is done, so that a UI can show it.
            lock (states) Assert.Contains("exiting", states);
            Assert.False(stuck.IsCompleted);
            held.Set();
            // What waited is answered after all, in its order.
            Assert.IsType<SystemData>(await stuck.WaitAsync(TimeSpan.FromSeconds(5), Ct));
            Assert.IsType<SettingsData>(await behind.WaitAsync(TimeSpan.FromSeconds(5), Ct));
        }
        finally
        {
            held.Set();
            _world.AudioHeld = null;
        }
    }

    [Fact]
    public async Task Full_launch_over_the_pipe()
    {
        var states = new List<string>();
        var inGame = new TaskCompletionSource();
        await using var client = await Connect(m =>
        {
            if (m is not SessionChanged s) return;
            lock (states) states.Add(s.State);
            if (s.State == "inGame") inGame.TrySetResult();
        });
        Assert.Equal((AppInfo.Name, "simulator"), (client.Welcome.Product, client.Welcome.Platform));
        var library = Assert.IsType<LibraryData>(await client.SendAsync(new GetLibrary(), Ct));
        Assert.Equal(240, library.Games.Count(g => g.Store == "sim" || g.Copies?.Any(c => c.Store == "sim") == true));
        await client.SendAsync(new EnterSession(), Ct);
        await client.SendAsync(new LaunchGame(library.Games.First(g => g.Store == "sim").Id), Ct);
        await inGame.Task.WaitAsync(TimeSpan.FromSeconds(20), Ct);
        lock (states) Assert.Contains("launching", states);
        await client.SendAsync(new ExitSession(), Ct);
    }

    [Fact]
    public async Task Text_for_a_launcher_goes_from_the_keyboard_button_to_that_window_and_only_one_clean_line_is_taken()
    {
        var asked = new TaskCompletionSource<string?>();
        var inGame = new TaskCompletionSource();
        await using var client = await Connect(m =>
        {
            if (m is InputSignaled { Signal: "type" } signal) asked.TrySetResult(signal.Detail);
            if (m is SessionChanged { State: "inGame" }) inGame.TrySetResult();
        });
        var library = Assert.IsType<LibraryData>(await client.SendAsync(new GetLibrary(), Ct));
        await client.SendAsync(new EnterSession(), Ct);
        await client.SendAsync(new SimControl(SimScenarios.LauncherSignIn), Ct);
        await client.SendAsync(new LaunchGame(library.Games.First(g => g.Store == "sim").Id), Ct);
        for (var i = 0; i < 600 && !_world!.PointerMode; i++) await Task.Delay(25, Ct);
        Assert.True(_world!.PointerMode);

        foreach (var bad in new[] { "", "two\nlines", "tab\there", new string('x', 257) })
            Assert.StartsWith("invalid", (await Assert.ThrowsAsync<ProtocolException>(() => client.SendAsync(new TypeText(bad), Ct))).Message);
        // Text nobody asked for is taken and goes nowhere.
        Assert.IsType<Ack>(await client.SendAsync(new TypeText("unasked"), Ct));

        await client.SendAsync(new SimControl(null, "type"), Ct);
        Assert.Equal("Sign in", await asked.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct));
        Assert.IsType<Ack>(await client.SendAsync(new TypeText("Pa$$w0rd ñ€"), Ct));
        // The simulated launcher starts the game once it was written into.
        await inGame.Task.WaitAsync(TimeSpan.FromSeconds(20), Ct);
        Assert.Equal("Pa$$w0rd ñ€", Assert.Single(_world.Typed).Text);
        await client.SendAsync(new ExitSession(), Ct);
    }

    [Fact]
    public async Task Programs_that_may_interrupt_are_listed_and_only_windows_own_places_are_opened()
    {
        await using var client = await Connect();
        Assert.Contains("interrupters", client.Welcome.Features);
        _world.StartProcess("Discord", @"C:\Users\Player\AppData\Local\Discord\Discord.exe");
        var listed = Assert.IsType<InterruptersData>(await client.SendAsync(new GetInterrupters(), Ct)).Programs;
        Assert.Equal(["windows-notifications", "game-bar", "discord"], listed.Select(p => p.Id));
        Assert.Equal([(false, true), (false, true), (true, false)], listed.Select(p => (p.Running, p.CanOpen)));

        // Never an address from the request, and nothing for a program that is not part of Windows.
        foreach (var id in new[] { "discord", "ms-settings:notifications", "https://example.com", "", "calc.exe" })
            Assert.StartsWith("not-found", (await Assert.ThrowsAsync<ProtocolException>(() => client.SendAsync(new OpenInterrupterSettings(id), Ct))).Message);
        lock (_world.OpenedUris) Assert.Empty(_world.OpenedUris);
        Assert.IsType<Ack>(await client.SendAsync(new OpenInterrupterSettings("game-bar"), Ct));
        lock (_world.OpenedUris) Assert.Equal(["ms-settings:gaming-gamebar"], _world.OpenedUris);
    }

    [Fact]
    public async Task Invalid_requests_are_refused_and_the_connection_survives()
    {
        await using var client = await Connect();
        foreach (var bad in new Request[] { new LaunchGame("nope"), new LaunchGame(new('x', 5000)), new ChooseLaunch("format"), new SimControl("nope") })
            await Assert.ThrowsAsync<ProtocolException>(() => client.SendAsync(bad, Ct));
        Assert.IsType<Ack>(await client.SendAsync(new SimControl(SimScenarios.Crash), Ct));
    }

    [Fact]
    public async Task Hello_must_come_first_and_match_the_version()
    {
        foreach (var first in new Request[] { new ExitSession { Seq = 1 }, new Hello(999, "old", 1, 0) { Seq = 1 } })
        {
            await using var pipe = new NamedPipeClientStream(".", _pipe, PipeDirection.InOut, PipeOptions.Asynchronous);
            await pipe.ConnectAsync(10_000, Ct);
            await Frames.WriteAsync(pipe, first, ProtocolJson.Default.Request, Ct);
            var reply = await Frames.ReadAsync(pipe, ProtocolJson.Default.HostMessage, ProtocolInfo.MaxEventBytes, Ct);
            Assert.Equal("protocol", Assert.IsType<Failure>(reply).Code);
            Assert.Null(await Frames.ReadAsync(pipe, ProtocolJson.Default.HostMessage, ProtocolInfo.MaxEventBytes, Ct));
        }
    }

    [Fact]
    public async Task Garbage_only_ends_its_own_connection()
    {
        await using var good = await Connect();
        await using (var pipe = new NamedPipeClientStream(".", _pipe, PipeDirection.InOut, PipeOptions.Asynchronous))
        {
            await pipe.ConnectAsync(10_000, Ct);
            // The host may hang up while the rest is still being written. That is the expected outcome.
            try
            {
                await pipe.WriteAsync(new byte[] { 255, 255, 255, 255, 1, 2, 3 }, Ct);
                Assert.Equal("protocol", Assert.IsType<Failure>(
                    await Frames.ReadAsync(pipe, ProtocolJson.Default.HostMessage, ProtocolInfo.MaxEventBytes, Ct)).Code);
            }
            catch (IOException) { }
        }
        Assert.IsType<LibraryData>(await good.SendAsync(new GetLibrary(), Ct));
    }
}
