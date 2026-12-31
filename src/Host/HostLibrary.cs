using System.Globalization;
using System.Net;
using App.Core;
using App.Core.Config;
using App.Core.Diagnostics;
using App.Core.Platform;
using App.Core.Stores;
using App.Library;
using App.Stores.BattleNet;
using App.Stores.Ea;
using App.Stores.Epic;
using App.Stores.Gog;
using App.Stores.Manual;
using App.Stores.Steam;
using App.Stores.Ubisoft;
using App.Stores.Xbox;

namespace App.Host;

/// <summary>Builds the library with the stores this Host has, and keeps it up to date while the Host runs.</summary>
public sealed class HostLibrary : IDisposable
{
    private readonly LibraryDb _db;
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _asked = new(0, 1);
    private readonly ILog _log;
    private long _eagerUntil;

    public LibraryService Library { get; }
    public SteamStore? Steam { get; }

    /// <param name="simulated">The simulator's own stores. Null for a real Host, whose stores are the real ones.</param>
    /// <param name="withSteam">Adds the real Steam store, reading whatever Steam installation the platform reports.</param>
    /// <param name="withOthers">Adds the other real stores, reading this PC's registry and files.</param>
    /// <param name="web">Answers web requests instead of the network. Tests use it.</param>
    public HostLibrary(PlatformServices os, FeatureFlags flags, AppPaths paths, ILog log, IReadOnlyList<IStoreProvider>? simulated, bool withSteam, HttpMessageHandler? web = null, bool withOthers = false)
    {
        _log = log;
        // The simulator remembers nothing between starts, so that every demo begins the same.
        _db = new LibraryDb(simulated is null ? Path.Combine(paths.Library, "library.db") : null);
        if (_db.StartedAfresh) log.Warn("library.started-afresh");
        _http = new HttpClient(web ?? new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All, PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
        {
            Timeout = TimeSpan.FromSeconds(20),
        };
        // Says what is asking, as web manners ask for. No account, PC or user is named.
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"{AppInfo.Name}/{AppInfo.Version}");

        var stores = new List<IStoreProvider>(simulated ?? []);
        var off = flags.GetList(FeatureFlags.StoresOff).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (withSteam && !off.Contains(StoreIds.Steam))
        {
            var keys = new SteamKeySignIn(os.Secrets);
            var budget = new SteamCallBudget(flags.GetInt(FeatureFlags.SteamCallsPerDay), TimeProvider.System,
                () => _db.GetNote("steam.calls")?.Split('|') is [var day, var count] && int.TryParse(count, NumberStyles.None, CultureInfo.InvariantCulture, out var used) ? (day, used) : null,
                (day, count) => _db.SetNote("steam.calls", $"{day}|{count.ToString(CultureInfo.InvariantCulture)}"));
            var art = new SteamArt(() => os.Steam.InstallFolder, Path.Combine(paths.Cache, "art"), _http, log, TimeProvider.System);
            Steam = new SteamStore(os.Steam, new SteamWebApi(_http, keys, budget, log), art, flags, log, keys);
            stores.Add(Steam);
        }
        if (withOthers)
        {
            var places = new StorePlaces(os.Registry, os.Processes, flags, log);
            var pictures = new ArtCache(Path.Combine(paths.Cache, "art"), _http, log, TimeProvider.System);
            IStoreProvider[] others =
            [
                new GogStore(places, pictures, paths.Cache), new EpicStore(places, pictures),
                new XboxStore(places, os.Apps), new EaStore(places), new UbisoftStore(places), new BattleNetStore(places),
                new ManualStore(new ManualList(paths.ManualGames), places),
            ];
            stores.AddRange(others.Where(s => !off.Contains(s.Id)));
        }
        if (off.Count > 0) log.Info("stores.left-out", ("stores", string.Join(',', off.Order(StringComparer.Ordinal))));
        Library = new LibraryService(_db, stores, log, TimeProvider.System)
        {
            // Friends' pictures come from the same servers as the games' and follow the same switch.
            Avatars = simulated is null || web is not null ? new ArtCache(Path.Combine(paths.Cache, "art"), _http, log, TimeProvider.System) : null,
            AvatarDownload = flags.IsOn(FeatureFlags.SteamArtDownload),
        };
    }

    /// <summary>Asks for a refresh of everything now, instead of at the next regular time.</summary>
    public void RefreshSoon()
    {
        // Whatever was just asked of a store shows in its files a little later, so the next minutes look often.
        Volatile.Write(ref _eagerUntil, Environment.TickCount64 + 120_000);
        try { _asked.Release(); } catch (SemaphoreFullException) { }
    }

    /// <summary>
    /// Keeps the library current: what is installed every half minute (every few seconds while something is
    /// downloading), what the account owns every half hour, pictures after each. Does nothing while a game
    /// runs, and catches up when it ends.
    /// </summary>
    public async Task RunAsync(Func<bool> gameRunning, Func<bool> online, CancellationToken ct)
    {
        var ownedAt = DateTimeOffset.MinValue;
        var first = true;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var asked = false;
                if (!first)
                {
                    var working = Library.Games.Any(g => g.Game.State == InstallState.Working);
                    var eager = working || Environment.TickCount64 < Volatile.Read(ref _eagerUntil);
                    asked = await _asked.WaitAsync(eager ? TimeSpan.FromSeconds(4) : TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
                    if (gameRunning() && !asked) continue;
                }
                try
                {
                    await Library.RefreshInstalledAsync(ct).ConfigureAwait(false);
                    if (first) await Library.RefreshArtAsync(mayDownload: false, ct).ConfigureAwait(false);
                    if (first || asked || DateTimeOffset.UtcNow - ownedAt > TimeSpan.FromMinutes(30))
                    {
                        ownedAt = DateTimeOffset.UtcNow;
                        await Library.RefreshOwnedAsync(ct).ConfigureAwait(false);
                    }
                    await Library.RefreshArtAsync(mayDownload: online(), ct).ConfigureAwait(false);
                }
                catch (Exception e) when (e is not OperationCanceledException and not OutOfMemoryException)
                {
                    // The library is a convenience. Whatever went wrong with it must not take the session down.
                    _log.Warn("library.refresh-failed", ("error", e));
                }
                first = false;
            }
        }
        catch (OperationCanceledException) { }
    }

    public void Dispose()
    {
        _http.Dispose();
        _db.Dispose();
    }
}
