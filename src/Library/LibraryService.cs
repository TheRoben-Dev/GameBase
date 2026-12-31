using System.Collections.Immutable;
using System.Globalization;
using App.Core.Diagnostics;
using App.Core.Stores;

namespace App.Library;

/// <summary>
/// The one library all stores feed. It answers at once from what it remembers and brings itself up to date in
/// the background. A store that fails, hangs or throws costs only its own fresh answer: what was known stays,
/// the reason is kept for the UI, and the other stores are not held up.
/// </summary>
public sealed class LibraryService(LibraryDb db, IReadOnlyList<IStoreProvider> stores, ILog log, TimeProvider time)
{
    /// <summary>How long one store may take for one list before it is given up on for this round.</summary>
    public TimeSpan StoreTimeout { get; init; } = TimeSpan.FromSeconds(60);
    private readonly Lock _gate = new();
    private readonly SemaphoreSlim _refreshing = new(1, 1);
    private int _hiddenSeen;
    private ImmutableDictionary<string, LibraryGame> _games = ImmutableDictionary.Create<string, LibraryGame>(StringComparer.Ordinal);
    private ImmutableDictionary<string, StoreProblem> _problems = ImmutableDictionary<string, StoreProblem>.Empty;

    /// <summary>Raised from a background thread after the library changed in any way.</summary>
    public event Action? Changed;

    public IReadOnlyCollection<LibraryGame> Games => [.. _games.Values];
    /// <summary>Per store, why its account data could not be fetched last time. Stores that answered are not listed.</summary>
    public IReadOnlyDictionary<string, StoreProblem> Problems => _problems;
    public IReadOnlyList<IStoreProvider> Stores => stores;

    public LibraryGame? Find(string id) => _games.GetValueOrDefault(id);
    /// <summary>True for a game its store's own program hides, where the store can tell.</summary>
    public bool HiddenInStore(LibraryGame game) => StoreOf(game) is IStoreHidden store && store.HiddenInStore(game.Game);
    public IStoreProvider? StoreOf(LibraryGame game) => stores.FirstOrDefault(s => s.Id == game.Game.Store);

    /// <summary>What was known when the program last ran. Fast, local, and enough to show the home screen.</summary>
    public void Load()
    {
        var known = stores.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        // Games of a store that this build no longer has cannot be started, so they are not shown.
        var games = db.LoadGames().Where(g => known.Contains(g.Game.Store));
        lock (_gate) _games = games.ToImmutableDictionary(g => g.Id, StringComparer.Ordinal);
        log.Info("library.loaded", ("games", _games.Count));
    }

    /// <summary>Asks every store what is installed right now. Needs no account and no network.</summary>
    public Task RefreshInstalledAsync(CancellationToken ct) =>
        RefreshAsync("installed", s => s.GetInstalledAsync, LibraryMerge.Installed, ct, setsProblems: false);

    /// <summary>Asks every store with accounts what the user owns.</summary>
    public Task RefreshOwnedAsync(CancellationToken ct) =>
        RefreshAsync("owned", s => s.Features.HasFlag(StoreFeatures.OwnedGames) ? s.GetOwnedAsync : null, LibraryMerge.Owned, ct, setsProblems: true);

    private async Task RefreshAsync(string what, Func<IStoreProvider, Func<CancellationToken, IAsyncEnumerable<Game>>?> ask,
        Func<IEnumerable<LibraryGame>, IEnumerable<Game>, IReadOnlyList<LibraryGame>> merge, CancellationToken ct, bool setsProblems)
    {
        await _refreshing.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var changed = false;
            // All stores at once: one slow store does not delay the others.
            await Task.WhenAll(stores.Select(async store =>
            {
                if (ask(store) is not { } source) return;
                var problem = StoreProblem.None;
                var changedHere = false;
                List<Game>? fresh = null;
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
                limit.CancelAfter(StoreTimeout);
                try
                {
                    // On another thread, so that a store that blocks instead of awaiting cannot hold anyone up either.
                    fresh = await Task.Run(async () =>
                    {
                        var list = new List<Game>();
                        await foreach (var game in source(limit.Token).ConfigureAwait(false))
                            if (game.Store == store.Id && !string.IsNullOrWhiteSpace(game.StoreGameId) && !string.IsNullOrWhiteSpace(game.Title)) list.Add(game);
                        return list;
                    }, limit.Token).WaitAsync(limit.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { problem = StoreProblem.Busy; }
                catch (OperationCanceledException) { throw; }
                catch (StoreUnavailableException e) { problem = e.Problem; }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    problem = StoreProblem.Failed;
                    log.Warn("store.failed", ("store", store.Id), ("what", what), ("error", e));
                }

                if (fresh is not null)
                {
                    IReadOnlyList<LibraryGame> merged;
                    lock (_gate)
                    {
                        var mine = _games.Values.Where(g => g.Game.Store == store.Id).ToList();
                        merged = merge(mine, fresh);
                        if (!Same(mine, merged))
                        {
                            _games = _games.RemoveRange(mine.Select(g => g.Id)).SetItems(merged.Select(g => KeyValuePair.Create(g.Id, g)));
                            changed = changedHere = true;
                        }
                        else merged = [];
                    }
                    if (merged.Count > 0 || fresh.Count == 0) Save(store.Id);
                }
                // The regular look that finds nothing new is not worth a line every few seconds.
                if (changedHere || problem != StoreProblem.None || setsProblems)
                    log.Info("library.refresh", ("store", store.Id), ("what", what), ("games", fresh?.Count), ("problem", problem.ToString()));
                if (setsProblems)
                {
                    lock (_gate)
                    {
                        var next = problem == StoreProblem.None ? _problems.Remove(store.Id) : _problems.SetItem(store.Id, problem);
                        if (!ReferenceEquals(next, _problems)) { _problems = next; changed = true; }
                    }
                }
            })).ConfigureAwait(false);
            // What a store's own program hides is read along with its games, and changes what the library shows.
            var hidden = stores.OfType<IStoreHidden>().Sum(s => s.HiddenVersion);
            if (hidden != _hiddenSeen) (_hiddenSeen, changed) = (hidden, true);
            if (changed) Changed?.Invoke();
        }
        finally
        {
            _refreshing.Release();
        }
    }

    /// <summary>
    /// Finds pictures for every game: first what is already on this PC, for all of them at once, then, if
    /// allowed, downloads for those that have none, most recently played first.
    /// </summary>
    public async Task RefreshArtAsync(bool mayDownload, CancellationToken ct)
    {
        var order = _games.Values.OrderByDescending(g => g.Game.Installed).ThenByDescending(g => g.Game.LastPlayed ?? DateTimeOffset.MinValue).ToList();
        foreach (var pass in mayDownload ? new[] { false, true } : [false])
        {
            var changed = false;
            foreach (var game in order)
            {
                ct.ThrowIfCancellationRequested();
                if (stores.FirstOrDefault(s => s.Id == game.Game.Store) is not IStoreArt source) continue;
                if (pass && _games.GetValueOrDefault(game.Id) is { Art: { Cover: not null, Hero: not null } }) continue;
                GameArt art;
                try { art = await source.GetArtAsync(game.Game, pass, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { throw; }
                catch (Exception e) when (e is not OutOfMemoryException) { log.Warn("store.art-failed", ("store", game.Game.Store), ("error", e)); continue; }
                lock (_gate)
                {
                    if (!_games.TryGetValue(game.Id, out var now) || now.Art == art) continue;
                    _games = _games.SetItem(game.Id, now with { Art = art });
                }
                db.SaveArt(game.Id, art);
                changed = true;
                // Downloads trickle in; show each as it arrives instead of all at the end.
                if (pass) Changed?.Invoke();
            }
            if (changed && !pass) Changed?.Invoke();
        }
    }

    /// <summary>A game's achievements: fresh if the store answers, otherwise what was fetched last time, with the reason.</summary>
    public async Task<(IReadOnlyList<Achievement> List, StoreProblem Problem, bool Fresh)> AchievementsAsync(string gameId, TimeSpan maxAge, CancellationToken ct)
    {
        if (Find(gameId) is not { } game || StoreOf(game) is not IStoreAchievements source) return ([], StoreProblem.None, false);
        var note = "achievements:" + gameId;
        if (Age(note) < maxAge) return (db.LoadAchievements(gameId), StoreProblem.None, true);
        StoreAnswer<IReadOnlyList<Achievement>> answer;
        try { answer = await source.GetAchievementsAsync(game.Game, ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { throw; }
        catch (Exception e) when (e is not OutOfMemoryException) { log.Warn("store.failed", ("store", game.Game.Store), ("what", "achievements"), ("error", e)); answer = StoreProblem.Failed; }
        if (!answer.Ok) return (db.LoadAchievements(gameId), answer.Problem, false);
        db.SaveAchievements(gameId, answer.Value!);
        Stamp(note);
        return (answer.Value!, StoreProblem.None, true);
    }

    /// <summary>Where friends' pictures are kept once fetched. Null where nothing is kept, as in tests.</summary>
    public ArtCache? Avatars { get; init; }
    /// <summary>False keeps to the pictures that are already here.</summary>
    public bool AvatarDownload { get; init; } = true;
    private static readonly string[] AvatarHosts = [".steamstatic.com", "steamcdn-a.akamaihd.net"];
    private int _fetchingAvatars;

    private static (string Id, string Kind)? AvatarName(Friend friend) => friend.AvatarUrl is not { Length: > 0 and <= 400 } address ? null
        // Named after its address, so that a friend's new picture is fetched and the old one is not shown for it.
        : ("friend-" + friend.Id, Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(address)))[..16]);

    /// <summary>The friend's picture as a file on this PC, if it was fetched before.</summary>
    public string? AvatarFile(Friend friend) => Avatars is { } cache && AvatarName(friend) is var (id, kind) ? cache.Find(friend.Store, id, kind) : null;

    /// <summary>Fetches the pictures that are missing, a few at a time. One round at a time; a second call while one runs does nothing.</summary>
    public async Task FetchAvatarsAsync(IReadOnlyList<Friend> friends, CancellationToken ct)
    {
        if (Avatars is not { } cache || !AvatarDownload || Interlocked.Exchange(ref _fetchingAvatars, 1) == 1) return;
        try
        {
            var missing = friends.Where(f => AvatarName(f) is not null && AvatarFile(f) is null).Take(400).ToList();
            await Parallel.ForEachAsync(missing, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct }, async (friend, stop) =>
            {
                var (id, kind) = AvatarName(friend)!.Value;
                await cache.FetchAsync(friend.Store, id, kind, friend.AvatarUrl, AvatarHosts, stop).ConfigureAwait(false);
            }).ConfigureAwait(false);
        }
        finally { Volatile.Write(ref _fetchingAvatars, 0); }
    }

    /// <summary>Friends from every store that has them, with what they are doing.</summary>
    public async Task<(IReadOnlyList<Friend> List, StoreProblem Problem, bool Fresh)> FriendsAsync(TimeSpan maxAge, CancellationToken ct)
    {
        var all = new List<Friend>();
        var worst = StoreProblem.None;
        var fresh = true;
        foreach (var store in stores)
        {
            if (store is not IStoreFriends source || !store.Features.HasFlag(StoreFeatures.Friends)) continue;
            var note = "friends:" + store.Id;
            if (Age(note) >= maxAge)
            {
                StoreAnswer<IReadOnlyList<Friend>> answer;
                try { answer = await source.GetFriendsAsync(ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { throw; }
                catch (Exception e) when (e is not OutOfMemoryException) { log.Warn("store.failed", ("store", store.Id), ("what", "friends"), ("error", e)); answer = StoreProblem.Failed; }
                if (answer.Ok) { db.SaveFriends(store.Id, answer.Value!); Stamp(note); }
                else { worst = answer.Problem; fresh = false; }
            }
            all.AddRange(db.LoadFriends(store.Id));
        }
        return (all, worst, fresh);
    }

    /// <summary>
    /// Adds time that this program measured itself, for a store that does not count it. What the store reports
    /// later is compared with this and the larger number stays, so nothing is counted twice.
    /// </summary>
    public void AddPlay(string gameId, int minutes, DateTimeOffset when)
    {
        string store;
        lock (_gate)
        {
            if (!_games.TryGetValue(gameId, out var game)) return;
            store = game.Game.Store;
            _games = _games.SetItem(gameId, game with
            {
                Game = game.Game with { PlaytimeMinutes = (int)Math.Min(int.MaxValue, (long)game.Game.PlaytimeMinutes + Math.Max(0, minutes)), LastPlayed = when },
            });
        }
        Save(store);
        Changed?.Invoke();
    }

    private void Save(string store)
    {
        try { db.SaveStore(store, [.. _games.Values.Where(g => g.Game.Store == store)]); }
        catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or IOException) { log.Warn("library.not-saved", ("store", store), ("error", e)); }
    }

    private TimeSpan Age(string note) =>
        long.TryParse(db.GetNote(note), NumberStyles.None, CultureInfo.InvariantCulture, out var at) ? time.GetUtcNow() - DateTimeOffset.FromUnixTimeSeconds(at) : TimeSpan.MaxValue;

    private void Stamp(string note) => db.SetNote(note, time.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));

    private static bool Same(List<LibraryGame> before, IReadOnlyList<LibraryGame> after)
    {
        if (before.Count != after.Count) return false;
        var byId = before.ToDictionary(g => g.Id, StringComparer.Ordinal);
        return after.All(g => byId.TryGetValue(g.Id, out var old) && old == g);
    }
}
