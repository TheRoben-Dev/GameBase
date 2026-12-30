using System.Runtime.CompilerServices;
using App.Core.Stores;

namespace App.Platform.Sim;

/// <summary>A fake library of 240 games. The first ones each play one scenario; the rest launch normally.</summary>
public sealed class SimStore(SimWorld world) : IStoreProvider, IStoreInstaller, IStoreAchievements, IStoreFriends
{
    private static readonly string[] First =
        ["Hollow", "Iron", "Neon", "Silent", "Crimson", "Lost", "Astral", "Broken", "Velvet", "Frozen", "Golden", "Paper", "Solar", "Hidden", "Electric"];
    private static readonly string[] Second =
        ["Harbor", "Circuit", "Kingdom", "Drift", "Signal", "Orchard", "Vanguard", "Lantern", "Tides", "Engine", "Atlas", "Garden", "Protocol", "Summit", "Echoes", "Outpost"];

    public static IReadOnlyList<Game> Library { get; } = Build();

    public string Id => "sim";
    public StoreFeatures Features => StoreFeatures.OwnedGames | StoreFeatures.Playtime | StoreFeatures.Install | StoreFeatures.Achievements | StoreFeatures.Friends;

    private readonly Lock _gate = new();
    private readonly Dictionary<string, DateTimeOffset> _installing = [];
    private readonly HashSet<string> _added = [], _removed = [];

    /// <summary>How long a made-up download takes.</summary>
    public TimeSpan InstallTime { get; set; } = TimeSpan.FromSeconds(24);

    /// <summary>The game as it stands now: what was installed or removed since the start, and how far a download is.</summary>
    private Game Now(Game game)
    {
        lock (_gate)
        {
            if (_installing.TryGetValue(game.StoreGameId, out var started))
            {
                var progress = (world.Time.GetUtcNow() - started) / InstallTime;
                if (progress < 1) return game with { Installed = true, State = InstallState.Working, Progress = Math.Max(0, progress), InstallDir = $@"C:\Games\{game.StoreGameId}" };
                _installing.Remove(game.StoreGameId);
                _added.Add(game.StoreGameId);
            }
            if (_added.Contains(game.StoreGameId)) return game with { Installed = true, State = InstallState.Ready, InstallDir = $@"C:\Games\{game.StoreGameId}", SizeBytes = Size(game) };
            if (_removed.Contains(game.StoreGameId)) return game with { Installed = false, InstallDir = null };
            return game.Installed ? game with { SizeBytes = Size(game) } : game;
        }
    }

    private static long Size(Game game) => (int.Parse(game.StoreGameId) % 90 + 2) * 1_300_000_000L;

    public bool Install(Game game)
    {
        lock (_gate)
        {
            _removed.Remove(game.StoreGameId);
            _installing.TryAdd(game.StoreGameId, world.Time.GetUtcNow());
        }
        return true;
    }

    public bool Uninstall(Game game)
    {
        lock (_gate)
        {
            _installing.Remove(game.StoreGameId);
            _added.Remove(game.StoreGameId);
            _removed.Add(game.StoreGameId);
        }
        return true;
    }

    public Task<StoreAnswer<IReadOnlyList<Achievement>>> GetAchievementsAsync(Game game, CancellationToken ct)
    {
        if (!world.Online) return Task.FromResult<StoreAnswer<IReadOnlyList<Achievement>>>(StoreProblem.Offline);
        var n = int.Parse(game.StoreGameId);
        string[] deeds = ["First steps", "Halfway there", "Collector", "No stone unturned", "Speed run", "Pacifist", "Night owl", "Sharp eye", "Old friends", "The long way round",
            "Untouchable", "Full house", "Against the odds", "Quiet finish", "One more turn", "The end"];
        var earned = game.PlaytimeMinutes / 600;
        var epoch = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        IReadOnlyList<Achievement> list =
        [
            .. Enumerable.Range(0, n % 3 == 0 ? 0 : 6 + n % 11).Select(i => new Achievement($"a{i}", deeds[(i + n) % deeds.Length],
                i % 5 == 4 ? null : $"Made up for the simulator, number {i + 1}.", i < earned, i < earned ? epoch.AddDays(-i * 3 - n % 20) : null, null, i % 5 == 4)),
        ];
        return Task.FromResult<StoreAnswer<IReadOnlyList<Achievement>>>(new(list, StoreProblem.None));
    }

    public Task<StoreAnswer<IReadOnlyList<Friend>>> GetFriendsAsync(CancellationToken ct)
    {
        if (!world.Online) return Task.FromResult<StoreAnswer<IReadOnlyList<Friend>>>(StoreProblem.Offline);
        var now = world.Time.GetUtcNow();
        (string Name, FriendStatus Status, int? Game, int DaysAgo)[] people =
        [
            ("Mara", FriendStatus.Online, 3, 0), ("pixelfox", FriendStatus.Online, 17, 0), ("Jonas K.", FriendStatus.Online, null, 0), ("Lumi", FriendStatus.Away, null, 0),
            ("Dre", FriendStatus.Busy, 41, 0), ("Sakura", FriendStatus.Snooze, null, 0), ("oldtimer_82", FriendStatus.Offline, null, 2), ("T-Bone", FriendStatus.Offline, null, 19),
            ("Nyx", FriendStatus.Offline, null, 240), ("Wren", FriendStatus.LookingToPlay, null, 0),
        ];
        IReadOnlyList<Friend> list =
        [
            .. people.Select((p, i) => new Friend(Id, (9000 + i).ToString(), p.Name, p.Status, p.Game is { } g ? Library[g].Title : null, p.Game is { } id ? Library[id].Id : null, null,
                p.Status == FriendStatus.Offline ? now.AddDays(-p.DaysAgo).AddHours(-3) : null)),
        ];
        return Task.FromResult<StoreAnswer<IReadOnlyList<Friend>>>(new(list, StoreProblem.None));
    }

    /// <summary>Nobody is there to chat with.</summary>
    public bool OpenChat(Friend friend) => false;

    /// <summary>Forces a scenario for every launch until it is cleared.</summary>
    public string? ForcedScenario { get; set; }

    public static string ScenarioFor(Game game)
    {
        var index = int.Parse(game.StoreGameId) - 5000;
        return index < SimScenarios.All.Count ? SimScenarios.All[index] : SimScenarios.Normal;
    }

    public async IAsyncEnumerable<Game> GetInstalledAsync([EnumeratorCancellation] CancellationToken ct)
    {
        await Task.Yield();
        foreach (var game in Library.Select(Now).Where(g => g.Installed)) { ct.ThrowIfCancellationRequested(); yield return game; }
    }

    public async IAsyncEnumerable<Game> GetOwnedAsync([EnumeratorCancellation] CancellationToken ct)
    {
        await Task.Yield();
        if (!world.Online) throw new HttpRequestException("Simulated network loss");
        foreach (var game in Library) { ct.ThrowIfCancellationRequested(); yield return game; }
    }

    public Task<LaunchSession> LaunchAsync(Game game, CancellationToken ct) =>
        Task.FromResult(SimScenarios.Start(world, game, ForcedScenario ?? ScenarioFor(game)));

    private static List<Game> Build()
    {
        var epoch = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var games = new List<Game>();
        for (var i = 0; i < First.Length * Second.Length; i++)
        {
            var id = (5000 + i).ToString();
            // 7 shares no factor with 15 or 16, so every combination is used once, in mixed order.
            var n = i * 7 % (First.Length * Second.Length);
            var installed = i < 40 || i % 6 == 0;
            games.Add(new()
            {
                Store = "sim", StoreGameId = id, Title = $"{First[n % First.Length]} {Second[n / First.Length]}",
                Installed = installed, InstallDir = installed ? $@"C:\Games\{id}" : null,
                PlaytimeMinutes = i * 977 % 9000,
                LastPlayed = i < 60 ? epoch.AddDays(-i).AddHours(-i * 5 % 24) : null,
            });
        }
        return games;
    }
}
