using System.Runtime.CompilerServices;
using App.Core.Config;
using App.Core.Diagnostics;
using App.Core.Platform;
using App.Core.Stores;

namespace App.Stores.Xbox;

/// <summary>
/// The Xbox app's games, Game Pass included: what is installed, started the way the Start menu starts a
/// packaged app. They keep the Windows shell running unless the user says otherwise, because packaged apps
/// lean on it.
/// </summary>
public sealed class XboxStore(StorePlaces places, IPackagedApps? apps) : IStoreProvider, IStoreArt
{
    private volatile IReadOnlyDictionary<string, XboxGame> _found = new Dictionary<string, XboxGame>(StringComparer.OrdinalIgnoreCase);

    public string Id => StoreIds.Xbox;
    public StoreFeatures Features => StoreFeatures.None;

    private IReadOnlyList<XboxGame> Find() => XboxFiles.Installed(places.Registry, places.Drives(), places.Flags.Get(FeatureFlags.XboxFind));

    public async IAsyncEnumerable<Game> GetInstalledAsync([EnumeratorCancellation] CancellationToken ct)
    {
        var games = await Task.Run(Find, ct).ConfigureAwait(false);
        _found = games.ToDictionary(g => g.FamilyName, StringComparer.OrdinalIgnoreCase);
        foreach (var game in games)
            yield return new() { Store = Id, StoreGameId = game.FamilyName, Title = game.Title, Installed = true, State = InstallState.Ready, InstallDir = game.Folders[^1], KeepExplorer = true };
    }

#pragma warning disable CS1998 // Nothing to await: what the account owns is not known without the Xbox app's sign-in.
    public async IAsyncEnumerable<Game> GetOwnedAsync([EnumeratorCancellation] CancellationToken ct) { yield break; }
#pragma warning restore CS1998

    public Task<LaunchSession> LaunchAsync(Game game, CancellationToken ct)
    {
        if (game.Store != Id || Find().FirstOrDefault(g => g.FamilyName.Equals(game.StoreGameId, StringComparison.OrdinalIgnoreCase)) is not { } installed)
            throw new InvalidOperationException("Windows no longer lists the game as installed.");
        var pid = apps?.Activate(installed.AppUserModelId);
        var method = "activation";
        if (pid is null)
        {
            // The address the Start menu itself uses for an app.
            method = "shell";
            if (!places.Open(Id, @"shell:AppsFolder\" + installed.AppUserModelId)) throw new InvalidOperationException("Windows did not start the game.");
        }
        places.Log.Info("xbox.launch", ("game", game.Id), ("method", method), ("pid", pid));
        var root = pid is { } started ? places.Processes.Snapshot().FirstOrDefault(p => p.Pid == started)?.Key : null;
        return Task.FromResult(new LaunchSession { Game = game, Root = root, InstallDirs = installed.Folders });
    }

    /// <summary>The logo the game brings in its own package. Nothing is fetched.</summary>
    public Task<GameArt> GetArtAsync(Game game, bool mayDownload, CancellationToken ct) =>
        Task.FromResult(_found.TryGetValue(game.StoreGameId, out var found) && found.Logo is { } logo ? new GameArt(null, null, null, logo) : GameArt.None);
}
