using App.Core.Platform;

namespace App.Core.Stores;

[Flags]
public enum StoreFeatures
{
    None = 0, OwnedGames = 1, Install = 2,
    Playtime = 4, Achievements = 8, Friends = 16,
}

public sealed record Game
{
    public required string Store { get; init; }
    public required string StoreGameId { get; init; }
    public required string Title { get; init; }
    public bool Installed { get; init; }
    public string? InstallDir { get; init; }
    public int PlaytimeMinutes { get; init; }
    public DateTimeOffset? LastPlayed { get; init; }
    /// <summary>Packaged apps need Explorer, so they default to keeping it.</summary>
    public bool KeepExplorer { get; init; }
    public string Id => $"{Store}:{StoreGameId}";
}

/// <summary>
/// What is known about a launch. The launched process is often only a launcher, so the engine uses all of
/// these hints together to find the real game.
/// </summary>
public sealed record LaunchSession
{
    public required Game Game { get; init; }
    public ProcessKey? Root { get; init; }
    public string? JobId { get; init; }
    public IReadOnlyList<string> InstallDirs { get; init; } = [];
    public uint? SteamAppId { get; init; }
}

public interface IStoreProvider
{
    string Id { get; }
    StoreFeatures Features { get; }
    IAsyncEnumerable<Game> GetInstalledAsync(CancellationToken ct);
    IAsyncEnumerable<Game> GetOwnedAsync(CancellationToken ct);
    Task<LaunchSession> LaunchAsync(Game game, CancellationToken ct);
}
