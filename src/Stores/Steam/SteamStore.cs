using System.Globalization;
using System.Runtime.CompilerServices;
using App.Core.Config;
using App.Core.Diagnostics;
using App.Core.Platform;
using App.Core.Stores;

namespace App.Stores.Steam;

/// <summary>
/// Steam as a store. Installed games come from Steam's files and need neither a key nor a network. Everything
/// about the account comes from the Web API with the user's own key. Installing, starting and removing are asked
/// of the Steam client, which keeps doing all the work it always did.
/// </summary>
public sealed class SteamStore(ISteamRuntime steam, SteamWebApi api, SteamArt art, FeatureFlags flags, ILog log, SteamKeySignIn? keys = null) :
    IStoreProvider, IStoreClient, IStoreInstaller, IStoreAchievements, IStoreFriends, IStoreArt, IStoreSignIn, IStoreHidden
{
    public const string StoreId = "steam";

    public string Id => StoreId;
    public StoreFeatures Features =>
        StoreFeatures.OwnedGames | StoreFeatures.Install | StoreFeatures.Playtime | StoreFeatures.Achievements | StoreFeatures.Friends;

    public bool ClientInstalled => steam.InstallFolder is not null;
    public bool SignedIn => api.SignedIn;

    public async Task<StoreAnswer<string>> SignInAsync(string secret, string? account, CancellationToken ct)
    {
        if (keys is null) return StoreProblem.Failed;
        secret = secret.Trim();
        // A Web API key is 32 hexadecimal digits. Anything else is not sent anywhere.
        if (secret.Length != 32 || !secret.All(char.IsAsciiHexDigit)) return StoreProblem.KeyRefused;
        ulong id;
        if (string.IsNullOrWhiteSpace(account))
        {
            if (LocalUser is not { } user) return StoreProblem.NotSignedIn;
            id = user.SteamId;
        }
        else if (!ulong.TryParse(account.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out id) || !SteamFiles.IsPersonId(id))
        {
            return StoreProblem.NotSignedIn;
        }
        var credentials = new SteamCredentials(secret.ToUpperInvariant(), id);
        var answer = await api.CheckAsync(credentials, ct).ConfigureAwait(false);
        if (!answer.Ok)
        {
            log.Warn("steam.sign-in.refused", ("problem", answer.Problem), ("localAccount", string.IsNullOrWhiteSpace(account)));
            return answer.Problem;
        }
        try
        {
            keys.Keep(credentials);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.Cryptography.CryptographicException)
        {
            // Steam said yes and the PC could not keep it. That is another problem than a key Steam refuses, and
            // the user is told so. Only the kind of error is written down: its text could hold a path with a name.
            log.Warn("steam.sign-in.not-kept", ("error", e.GetType().Name));
            return StoreProblem.NotKept;
        }
        log.Info("steam.signed-in", ("localAccount", string.IsNullOrWhiteSpace(account)));
        return answer;
    }

    public void SignOut()
    {
        keys?.Forget();
        log.Info("steam.signed-out");
    }

    private SteamFiles? Files => steam.InstallFolder is { } folder ? new SteamFiles(folder) : null;

    /// <summary>The account that last signed in to the Steam client on this PC.</summary>
    public SteamUser? LocalUser => Files?.Users().FirstOrDefault();

    /// <summary>Everything Steam's files say is installed or being installed, tools left out.</summary>
    public IReadOnlyList<SteamApp> ReadApps()
    {
        if (Files is not { } files) return [];
        var hidden = flags.GetList(FeatureFlags.SteamHiddenApps);
        return [.. files.Apps().Where(app => !hidden.Contains(app.AppId.ToString(CultureInfo.InvariantCulture)) && !IsTool(app.Name))];
    }

    private IReadOnlySet<uint> _hidden = new HashSet<uint>();
    private int _hiddenVersion;

    public int HiddenVersion => Volatile.Read(ref _hiddenVersion);

    public bool HiddenInStore(Game game) =>
        game.Store == StoreId && uint.TryParse(game.StoreGameId, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && Volatile.Read(ref _hidden).Contains(id);

    /// <summary>Reads again which games the account hid in Steam. Called with every look at what is installed.</summary>
    public void ReadHidden()
    {
        IReadOnlySet<uint>? read = null;
        if (flags.IsOn(FeatureFlags.SteamRespectHidden) && Files is { } files && LocalUser is { } user) read = files.HiddenApps(user);
        var next = read ?? new HashSet<uint>();
        if (next.SetEquals(Volatile.Read(ref _hidden))) return;
        Volatile.Write(ref _hidden, next);
        Interlocked.Increment(ref _hiddenVersion);
        // How many, and whether a file answered at all. Which games they are is nobody's business but the user's.
        log.Info("steam.hidden", ("count", next.Count), ("found", read is not null));
    }

    public async IAsyncEnumerable<Game> GetInstalledAsync([EnumeratorCancellation] CancellationToken ct)
    {
        var (apps, play) = await Task.Run(() =>
        {
            var list = ReadApps();
            ReadHidden();
            var user = LocalUser;
            return (list, user is not null && Files is { } files ? files.LocalPlay(user) : new Dictionary<uint, SteamLocalPlay>());
        }, ct).ConfigureAwait(false);
        foreach (var app in apps)
        {
            ct.ThrowIfCancellationRequested();
            play.TryGetValue(app.AppId, out var local);
            yield return new()
            {
                Store = StoreId, StoreGameId = app.AppId.ToString(CultureInfo.InvariantCulture), Title = app.Name,
                Installed = true, InstallDir = app.Folder, State = Map(app.State), Progress = app.Progress, SizeBytes = app.SizeOnDisk,
                PlaytimeMinutes = local.PlaytimeMinutes, LastPlayed = Later(local.LastPlayed, app.LastPlayed),
            };
        }
    }

    public async IAsyncEnumerable<Game> GetOwnedAsync([EnumeratorCancellation] CancellationToken ct)
    {
        var answer = await api.GetOwnedGamesAsync(ct).ConfigureAwait(false);
        if (!answer.Ok) throw new StoreUnavailableException(answer.Problem);
        foreach (var game in answer.Value!)
        {
            if (string.IsNullOrWhiteSpace(game.Name)) continue;
            yield return new()
            {
                Store = StoreId, StoreGameId = game.AppId.ToString(CultureInfo.InvariantCulture), Title = game.Name,
                PlaytimeMinutes = game.PlaytimeMinutes, LastPlayed = game.LastPlayed,
            };
        }
    }

    public Task<LaunchSession> LaunchAsync(Game game, CancellationToken ct)
    {
        var id = AppId(game);
        if (!Open(SteamAction.Run, id)) throw new InvalidOperationException("Steam did not accept the request to start the game.");
        // Steam starts the game itself, often through a launcher of the game's own. The game is whatever then runs
        // from its folder, and Steam's RunningAppID names it for as long as Steam sees it running.
        return Task.FromResult(new LaunchSession { Game = game, InstallDirs = game.InstallDir is { } dir ? [dir] : [], SteamAppId = id });
    }

    public bool Install(Game game) => Open(SteamAction.Install, AppId(game));
    public bool Uninstall(Game game) => Open(SteamAction.Uninstall, AppId(game));

    public Task<StoreAnswer<IReadOnlyList<Achievement>>> GetAchievementsAsync(Game game, CancellationToken ct) =>
        api.GetAchievementsAsync(AppId(game), "english", ct);

    public Task<StoreAnswer<IReadOnlyList<Friend>>> GetFriendsAsync(CancellationToken ct) => api.GetFriendsAsync(ct);

    public bool OpenChat(Friend friend) =>
        ulong.TryParse(friend.Id, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && SteamFiles.IsPersonId(id) && Open(SteamAction.Chat, id);

    public Task<GameArt> GetArtAsync(Game game, bool mayDownload, CancellationToken ct) =>
        art.GetAsync(AppId(game), mayDownload && flags.IsOn(FeatureFlags.SteamArtDownload), ct);

    public GameArt LocalArt(Game game) => art.Local(AppId(game));

    /// <summary>Starts the client without its window if it is installed and not running. Called when a session begins.</summary>
    public bool EnsureClient()
    {
        if (!ClientInstalled || steam.ClientRunning || !flags.IsOn(FeatureFlags.SteamStartSilently)) return false;
        var started = steam.StartSilently();
        log.Info("steam.client.start", ("silent", true), ("started", started));
        return started;
    }

    /// <summary>Things that stay Steam's business: its store, Workshop, friends list, chat and downloads window.</summary>
    public bool Open(SteamAction action, ulong id = 0)
    {
        var address = SteamLinks.For(action, id);
        var method = flags.Get(FeatureFlags.SteamLinkMethod);
        var how = "none";
        var ok = false;
        if (method is "auto" or "exe") { ok = steam.Open(address, throughShell: false); how = "exe"; }
        if (!ok && method is "auto" or "shell") { ok = steam.Open(address, throughShell: true); how = "shell"; }
        log.Info("steam.link", ("action", action.ToString()), ("id", id), ("method", how), ("accepted", ok));
        return ok;
    }

    private static uint AppId(Game game) =>
        game.Store == StoreId && uint.TryParse(game.StoreGameId, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0
            ? id : throw new ArgumentException($"'{game.Id}' is not a Steam game.", nameof(game));

    private static InstallState Map(SteamInstallState state) => state switch
    {
        SteamInstallState.Ready => InstallState.Ready,
        SteamInstallState.UpdateWaiting => InstallState.UpdateWaiting,
        SteamInstallState.Working => InstallState.Working,
        SteamInstallState.Paused => InstallState.Paused,
        SteamInstallState.NeedsRepair => InstallState.NeedsRepair,
        SteamInstallState.Uninstalling => InstallState.Uninstalling,
        _ => InstallState.Ready,
    };

    private static DateTimeOffset? Later(DateTimeOffset? a, DateTimeOffset? b) => a is null ? b : b is null ? a : a > b ? a : b;

    // Runtimes that Steam installs like games on Linux and the Steam Deck. They can show up in a library folder that is shared between systems.
    private static bool IsTool(string name) =>
        name.StartsWith("Proton ", StringComparison.Ordinal) || name.StartsWith("Steam Linux Runtime", StringComparison.Ordinal) || name.StartsWith("Steamworks Common", StringComparison.Ordinal);
}
