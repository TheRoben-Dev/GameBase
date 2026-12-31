using System.Runtime.CompilerServices;
using App.Core.Config;
using App.Core.Diagnostics;
using App.Core.Stores;

namespace App.Stores.Epic;

/// <summary>
/// Epic Games as a store. Installed games come from the launcher's manifest files and are started through
/// the launcher's own address, without its window. What the account owns is asked of Legendary when the
/// user has it; installing is the launcher's business.
/// </summary>
public sealed class EpicStore(StorePlaces places, ArtCache art) : IStoreProvider, IStoreClient, IStoreInstaller, IStoreArt
{
    private static readonly string[] PictureHosts = [".epicgames.com", ".unrealengine.com"];
    private volatile IReadOnlyDictionary<string, LegendaryGame> _owned = new Dictionary<string, LegendaryGame>(StringComparer.OrdinalIgnoreCase);

    public string Id => StoreIds.Epic;
    public TimeSpan LegendaryTimeout { get; init; } = TimeSpan.FromSeconds(90);

    public StoreFeatures Features =>
        (ClientInstalled ? StoreFeatures.Install : StoreFeatures.None) | (FindLegendary() is not null ? StoreFeatures.OwnedGames : StoreFeatures.None);

    public bool ClientInstalled =>
        Directory.Exists(EpicFiles.ManifestFolder(places.ProgramData)) || places.Programs().Any(p => p.Name == "Epic Games Launcher");

    private (string Program, IReadOnlyDictionary<string, string> Environment)? FindLegendary() =>
        Legendary.Find(places.Flags.Get(FeatureFlags.EpicLegendaryPath), places.LocalAppData, places.RoamingAppData);

    public async IAsyncEnumerable<Game> GetInstalledAsync([EnumeratorCancellation] CancellationToken ct)
    {
        var installed = await Task.Run(() => EpicFiles.Installed(places.ProgramData), ct).ConfigureAwait(false);
        foreach (var game in installed)
        {
            ct.ThrowIfCancellationRequested();
            yield return new()
            {
                Store = Id, StoreGameId = game.AppName, Title = game.Title, Installed = true, InstallDir = game.Folder, SizeBytes = game.SizeBytes,
                State = game.Incomplete ? InstallState.Working : InstallState.Ready,
            };
        }
    }

    public async IAsyncEnumerable<Game> GetOwnedAsync([EnumeratorCancellation] CancellationToken ct)
    {
        if (FindLegendary() is not var (program, environment)) throw new StoreUnavailableException(StoreProblem.NotSignedIn);
        var result = await ToolRunner.RunAsync(program, ["list", "--json"], environment, LegendaryTimeout, ct).ConfigureAwait(false);
        places.Log.Info("epic.legendary", ("exit", result.ExitCode), ("timedOut", result.TimedOut), ("bytes", result.Output.Length));
        if (result.TimedOut) throw new StoreUnavailableException(StoreProblem.Busy);
        // Legendary ends with 1 when nobody is signed in with it.
        if (result.ExitCode != 0) throw new StoreUnavailableException(result.ExitCode is null ? StoreProblem.Failed : StoreProblem.NotSignedIn);
        if (Legendary.ParseList(result.Output) is not { } games) throw new StoreUnavailableException(StoreProblem.Failed);
        _owned = games.GroupBy(g => g.AppName, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        foreach (var game in games) yield return new() { Store = Id, StoreGameId = game.AppName, Title = game.Title };
    }

    public Task<LaunchSession> LaunchAsync(Game game, CancellationToken ct)
    {
        if (game.Store != Id || EpicFiles.Installed(places.ProgramData).FirstOrDefault(g => g.AppName.Equals(game.StoreGameId, StringComparison.OrdinalIgnoreCase)) is not { } installed)
            throw new InvalidOperationException("The Epic launcher no longer lists the game as installed.");
        if (!places.Open(Id, EpicFiles.LaunchAddress(installed))) throw new InvalidOperationException("The Epic launcher did not accept the request to start the game.");
        // The launcher starts the game itself. The game is whatever then runs from its folder.
        return Task.FromResult(new LaunchSession { Game = game, InstallDirs = [installed.Folder] });
    }

    /// <summary>The launcher's library page, where its own install button is. Its address for one game's installation opens an outdated dialog.</summary>
    public bool Install(Game game) => game.Store == Id && ClientInstalled && places.Open(Id, EpicFiles.LibraryAddress);

    public bool Uninstall(Game game) => game.Store == Id && ClientInstalled && places.Open(Id, EpicFiles.LibraryAddress);

    public async Task<GameArt> GetArtAsync(Game game, bool mayDownload, CancellationToken ct)
    {
        var (cover, wide) = (art.Find(Id, game.StoreGameId, "cover"), art.Find(Id, game.StoreGameId, "hero"));
        if (mayDownload && places.Flags.IsOn(FeatureFlags.StoreArtDownload) && _owned.TryGetValue(game.StoreGameId, out var known))
        {
            cover ??= await art.FetchAsync(Id, game.StoreGameId, "cover", known.Cover, PictureHosts, ct).ConfigureAwait(false);
            wide ??= await art.FetchAsync(Id, game.StoreGameId, "hero", known.Wide, PictureHosts, ct).ConfigureAwait(false);
        }
        // The wide box picture is the background, and stands in on the card where Epic has no upright one.
        return new(cover, wide, null, cover is null ? wide : null);
    }
}
