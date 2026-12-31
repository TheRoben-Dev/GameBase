using App.Core.Platform;

namespace App.Core.Stores;

[Flags]
public enum StoreFeatures
{
    None = 0, OwnedGames = 1, Install = 2,
    Playtime = 4, Achievements = 8, Friends = 16,
}

/// <summary>Where an installed game stands. Stores that can't tell report Ready for everything installed.</summary>
public enum InstallState
{
    NotInstalled,
    /// <summary>Complete and current.</summary>
    Ready,
    /// <summary>An update is known but has not started. The store updates before it starts the game.</summary>
    UpdateWaiting,
    /// <summary>Downloading or installing right now.</summary>
    Working,
    Paused,
    NeedsRepair,
    Uninstalling,
}

public sealed record Game
{
    public required string Store { get; init; }
    public required string StoreGameId { get; init; }
    public required string Title { get; init; }
    public bool Installed { get; init; }
    public InstallState State { get; init; }
    /// <summary>How far a download or installation is, 0 to 1. Approximate, and null when unknown or not in progress.</summary>
    public double? Progress { get; init; }
    public long SizeBytes { get; init; }
    public string? InstallDir { get; init; }
    public int PlaytimeMinutes { get; init; }
    public DateTimeOffset? LastPlayed { get; init; }
    /// <summary>Packaged apps need Explorer, so they default to keeping it.</summary>
    public bool KeepExplorer { get; init; }
    /// <summary>What the user wants of the display while this game runs. Null leaves the display alone.</summary>
    public App.Core.Platform.GameDisplay? Display { get; init; }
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

public sealed record Achievement(string Id, string Name, string? Description, bool Unlocked, DateTimeOffset? UnlockedAt, string? IconUrl, bool Hidden);

public enum FriendStatus { Offline, Online, Busy, Away, Snooze, LookingToTrade, LookingToPlay }

/// <param name="GameTitle">What the friend is playing right now, as the store names it; null when not in a game.</param>
public sealed record Friend(string Store, string Id, string Name, FriendStatus Status, string? GameTitle, string? GameId, string? AvatarUrl, DateTimeOffset? LastSeen);

/// <summary>Pictures of a game as files on this PC. Any of them can be missing.</summary>
public sealed record GameArt(string? Cover, string? Hero, string? Logo, string? Header)
{
    public static GameArt None { get; } = new(null, null, null, null);
    public bool IsEmpty => Cover is null && Hero is null && Logo is null && Header is null;
}

/// <summary>Why a store could not answer. The UI words these; providers never throw them at it.</summary>
/// <summary><see cref="NotKept"/>: the store accepted what was entered, but this PC could not keep it.</summary>
public enum StoreProblem { None, NotSignedIn, KeyRefused, Private, Offline, Busy, DailyLimit, Failed, NotKept }

/// <summary>Thrown by a store's game lists when it cannot answer. The library keeps what it had and tells the UI the reason.</summary>
public sealed class StoreUnavailableException(StoreProblem problem) : Exception($"The store could not answer: {problem}")
{
    public StoreProblem Problem { get; } = problem;
}

public readonly record struct StoreAnswer<T>(T? Value, StoreProblem Problem)
{
    public bool Ok => Problem == StoreProblem.None;
    public static implicit operator StoreAnswer<T>(T value) => new(value, StoreProblem.None);
    public static implicit operator StoreAnswer<T>(StoreProblem problem) => new(default, problem);
}

/// <summary>For stores with <see cref="StoreFeatures.Install"/>. The store's own client does the work; these only ask it to.</summary>
public interface IStoreInstaller
{
    bool Install(Game game);
    bool Uninstall(Game game);
}

/// <summary>For stores with <see cref="StoreFeatures.Achievements"/>.</summary>
public interface IStoreAchievements
{
    Task<StoreAnswer<IReadOnlyList<Achievement>>> GetAchievementsAsync(Game game, CancellationToken ct);
}

/// <summary>For stores with <see cref="StoreFeatures.Friends"/>.</summary>
public interface IStoreFriends
{
    Task<StoreAnswer<IReadOnlyList<Friend>>> GetFriendsAsync(CancellationToken ct);
    /// <summary>Opens the store client's own chat with this friend. Chat itself is the client's business.</summary>
    bool OpenChat(Friend friend);
}

/// <summary>For stores whose account data needs something from the user first, such as a key.</summary>
public interface IStoreSignIn
{
    bool SignedIn { get; }
    /// <summary>Checks what the user entered with the store and keeps it, encrypted, if the store accepts it. Answers with the account's name.</summary>
    /// <param name="account">The account the secret is for, where the store can't tell by itself. Null means the one signed in on this PC.</param>
    Task<StoreAnswer<string>> SignInAsync(string secret, string? account, CancellationToken ct);
    void SignOut();
}

/// <summary>For stores whose own program lets the user hide games, where that mark can be read.</summary>
public interface IStoreHidden
{
    /// <summary>True for a game the user hid in the store's own program, as last read.</summary>
    bool HiddenInStore(Game game);
    /// <summary>Counts up whenever the set of hidden games was read and differed from the one before.</summary>
    int HiddenVersion { get; }
}

public interface IStoreArt
{
    /// <summary>Pictures for a game, from the store client's files if they are there, otherwise downloaded once and kept.</summary>
    Task<GameArt> GetArtAsync(Game game, bool mayDownload, CancellationToken ct);
}

public interface IStoreProvider
{
    string Id { get; }
    StoreFeatures Features { get; }
    IAsyncEnumerable<Game> GetInstalledAsync(CancellationToken ct);
    IAsyncEnumerable<Game> GetOwnedAsync(CancellationToken ct);
    Task<LaunchSession> LaunchAsync(Game game, CancellationToken ct);
}
