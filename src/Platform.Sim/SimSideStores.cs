using System.Runtime.CompilerServices;
using App.Core.Platform;
using App.Core.Stores;

namespace App.Platform.Sim;

/// <summary>
/// A further store in the simulator, so that one game in several stores, the store picker and stores that can
/// only start what is installed can be seen without any of the real programs.
/// </summary>
public sealed class SimSideStore(SimWorld world, string id, IReadOnlyList<Game> games, bool withAccount) : IStoreProvider, IStoreClient
{
    public string Id => id;
    public StoreFeatures Features => withAccount ? StoreFeatures.OwnedGames : StoreFeatures.None;
    public bool ClientInstalled => true;

    public async IAsyncEnumerable<Game> GetInstalledAsync([EnumeratorCancellation] CancellationToken ct)
    {
        await Task.Yield();
        foreach (var game in games.Where(g => g.Installed)) yield return game;
    }

    public async IAsyncEnumerable<Game> GetOwnedAsync([EnumeratorCancellation] CancellationToken ct)
    {
        await Task.Yield();
        if (!world.Online) throw new StoreUnavailableException(StoreProblem.Offline);
        foreach (var game in games) yield return game;
    }

    public Task<LaunchSession> LaunchAsync(Game game, CancellationToken ct) => Task.FromResult(SimScenarios.Start(world, game, SimScenarios.Normal));

    /// <summary>
    /// The stores the demo shows beside its main one. Three of the first store's games are here too: one installed
    /// in both, one installed only here, one installed only there.
    /// </summary>
    public static IReadOnlyList<SimSideStore> ForDemo(SimWorld world)
    {
        var main = SimStore.Library;
        Game Copy(string store, int number, string title, bool installed, bool keepExplorer = false) => new()
        {
            Store = store, StoreGameId = number.ToString(), Title = title, Installed = installed, State = installed ? InstallState.Ready : InstallState.NotInstalled,
            InstallDir = installed ? $@"C:\Games\{store}\{number}" : null, KeepExplorer = keepExplorer,
        };
        var onlyThere = main.Where(g => !g.Installed).ElementAt(1);
        return
        [
            new(world, StoreIds.Gog,
            [
                Copy(StoreIds.Gog, 7001, main[2].Title, true), Copy(StoreIds.Gog, 7002, onlyThere.Title, true), Copy(StoreIds.Gog, 7003, main[5].Title + "™", false),
                Copy(StoreIds.Gog, 7004, "Lanterns of the Deep", true), Copy(StoreIds.Gog, 7005, "A Quiet Orbit", false),
            ], withAccount: true),
            new(world, StoreIds.Epic, [Copy(StoreIds.Epic, 7101, main[2].Title, false), Copy(StoreIds.Epic, 7102, "Rust & Ribbons", true)], withAccount: true),
            new(world, StoreIds.Xbox, [Copy(StoreIds.Xbox, 7201, "Tidewater Rally", true, keepExplorer: true)], withAccount: false),
            new(world, StoreIds.BattleNet, [Copy(StoreIds.BattleNet, 7301, "Stormhold Legends", true)], withAccount: false),
        ];
    }
}

/// <summary>The simulator's list of what the user added themselves, with made-up programs to pick from.</summary>
public sealed class SimUserStore(SimWorld world) : IStoreProvider, IStoreUserList, IProgramList
{
    private readonly Lock _gate = new();
    private readonly List<StartMenuProgram> _added = [Program(0)];

    private static readonly string[] Names =
        ["Pixel Kart Classic", "Brightside Notes", "Dungeon Tiles", "Farm & Field 2", "Media Player", "Nebula Emulator", "Orbit Chess", "Photo Studio", "Skyline Builder", "Word Garden"];

    private static StartMenuProgram Program(int index) =>
        new(Names[index], $@"C:\ProgramData\Microsoft\Windows\Start Menu\Programs\{Names[index]}.lnk", $@"C:\Program Files\{Names[index]}\{8001 + index}.exe", null, null);

    public string Id => StoreIds.Manual;
    public StoreFeatures Features => StoreFeatures.None;

    public IReadOnlyList<StartMenuProgram> StartMenu() => [.. Names.Select((_, i) => Program(i))];

    public string IdFor(StartMenuProgram program) => Path.GetFileNameWithoutExtension(program.Target.Replace('\\', '/'));

    public string? Add(StartMenuProgram program)
    {
        lock (_gate)
        {
            if (!_added.Contains(program)) _added.Add(program);
        }
        return IdFor(program);
    }

    public bool Remove(Game game)
    {
        lock (_gate) return _added.RemoveAll(p => IdFor(p) == game.StoreGameId) > 0;
    }

    public async IAsyncEnumerable<Game> GetInstalledAsync([EnumeratorCancellation] CancellationToken ct)
    {
        await Task.Yield();
        List<StartMenuProgram> added;
        lock (_gate) added = [.. _added];
        foreach (var program in added)
            yield return new() { Store = Id, StoreGameId = IdFor(program), Title = program.Name, Installed = true, State = InstallState.Ready, InstallDir = $@"C:\Program Files\{program.Name}" };
    }

#pragma warning disable CS1998 // Nothing to await: the user's list has no account behind it.
    public async IAsyncEnumerable<Game> GetOwnedAsync([EnumeratorCancellation] CancellationToken ct) { yield break; }
#pragma warning restore CS1998

    public Task<LaunchSession> LaunchAsync(Game game, CancellationToken ct) => Task.FromResult(SimScenarios.Start(world, game, SimScenarios.Normal));
}
