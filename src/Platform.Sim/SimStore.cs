using System.Runtime.CompilerServices;
using App.Core.Stores;

namespace App.Platform.Sim;

/// <summary>A fake library of 240 games. The first ones each play one scenario; the rest launch normally.</summary>
public sealed class SimStore(SimWorld world) : IStoreProvider
{
    private static readonly string[] First =
        ["Hollow", "Iron", "Neon", "Silent", "Crimson", "Lost", "Astral", "Broken", "Velvet", "Frozen", "Golden", "Paper", "Solar", "Hidden", "Electric"];
    private static readonly string[] Second =
        ["Harbor", "Circuit", "Kingdom", "Drift", "Signal", "Orchard", "Vanguard", "Lantern", "Tides", "Engine", "Atlas", "Garden", "Protocol", "Summit", "Echoes", "Outpost"];

    public static IReadOnlyList<Game> Library { get; } = Build();

    public string Id => "sim";
    public StoreFeatures Features => StoreFeatures.OwnedGames | StoreFeatures.Playtime;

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
        foreach (var game in Library.Where(g => g.Installed)) { ct.ThrowIfCancellationRequested(); yield return game; }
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
