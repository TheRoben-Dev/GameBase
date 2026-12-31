using System.Runtime.CompilerServices;
using App.Core.Diagnostics;
using App.Core.Config;
using App.Core.Platform;
using App.Core.Stores;

namespace App.Stores.Gog;

/// <summary>
/// GOG as a store. Installed games are found without GOG Galaxy and started directly, since they carry no
/// launcher of their own. What the account owns, and how long it played, comes from Galaxy's files when
/// Galaxy is installed; installing is asked of Galaxy.
/// </summary>
public sealed class GogStore(StorePlaces places, ArtCache art, string cacheFolder) : IStoreProvider, IStoreClient, IStoreInstaller, IStoreArt
{
    private static readonly string[] PictureHosts = [".gog.com", ".gog-statics.com"];
    private volatile IReadOnlyDictionary<string, GalaxyGame> _galaxy = new Dictionary<string, GalaxyGame>();

    public string Id => StoreIds.Gog;

    /// <summary>Owned games and installing exist only with Galaxy on the PC.</summary>
    public StoreFeatures Features => ClientInstalled ? StoreFeatures.OwnedGames | StoreFeatures.Install | StoreFeatures.Playtime : StoreFeatures.None;

    public bool ClientInstalled => GalaxyProgram is not null;

    /// <summary>Galaxy's program, from the entry its installer makes. https://www.gog.com/galaxy</summary>
    private string? GalaxyProgram
    {
        get
        {
            foreach (var wow32 in new[] { true, false })
            {
                if (InstalledPrograms.Folder(places.Registry.Value(RegistryRoot.LocalMachine, @"SOFTWARE\GOG.com\GalaxyClient\paths", "client", wow32)) is not { } folder) continue;
                var program = Path.Combine(folder, "GalaxyClient.exe");
                if (File.Exists(program)) return program;
            }
            return null;
        }
    }

    private string GalaxyFile => Path.Combine(places.ProgramData, GalaxyDb.RelativePath.Replace('\\', Path.DirectorySeparatorChar));

    public async IAsyncEnumerable<Game> GetInstalledAsync([EnumeratorCancellation] CancellationToken ct)
    {
        var installed = await Task.Run(() => GogFiles.Installed(places.Programs()), ct).ConfigureAwait(false);
        var galaxy = _galaxy;
        foreach (var game in installed)
        {
            ct.ThrowIfCancellationRequested();
            galaxy.TryGetValue(game.Id, out var known);
            yield return new()
            {
                Store = Id, StoreGameId = game.Id, Title = game.Title, Installed = true, State = InstallState.Ready, InstallDir = game.Folder,
                PlaytimeMinutes = known?.PlaytimeMinutes ?? 0, LastPlayed = known?.LastPlayed,
            };
        }
    }

    public async IAsyncEnumerable<Game> GetOwnedAsync([EnumeratorCancellation] CancellationToken ct)
    {
        var games = await Task.Run(() => GalaxyDb.Read(GalaxyFile, Path.Combine(cacheFolder, "gog", "galaxy.db"), e => places.Log.Warn("gog.galaxy-db", ("error", e))), ct).ConfigureAwait(false);
        // No Galaxy, or a Galaxy nobody signed in to yet: the account is not known on this PC.
        if (games is null) throw new StoreUnavailableException(StoreProblem.NotSignedIn);
        _galaxy = games.ToDictionary(g => g.Id, StringComparer.Ordinal);
        foreach (var game in games)
            yield return new() { Store = Id, StoreGameId = game.Id, Title = game.Title, PlaytimeMinutes = game.PlaytimeMinutes, LastPlayed = game.LastPlayed };
    }

    public Task<LaunchSession> LaunchAsync(Game game, CancellationToken ct)
    {
        if (game.Store != Id || game.InstallDir is not { } folder || GogFiles.ReadInfo(game.StoreGameId, folder, game.Title) is not { } installed)
            throw new InvalidOperationException("The GOG game's own start file is missing.");
        var viaGalaxy = places.Flags.Get(FeatureFlags.GogLaunch) == "galaxy" && GalaxyProgram is not null;
        // Galaxy's own way to start a game, as its shortcuts do it. The game then counts for Galaxy's playtime and cloud saves.
        var launch = viaGalaxy
            ? new ProcessLaunch(GalaxyProgram!, ["/launchViaAutostart", $"/gameId={installed.Id}", "/command=runGame", $"/path={folder}"])
            : new ProcessLaunch(installed.Task.Program, installed.Task.Arguments, installed.Task.WorkingDirectory);
        var (root, job) = places.Start(Id, launch);
        places.Log.Info("gog.launch", ("game", game.Id), ("method", viaGalaxy ? "galaxy" : "direct"));
        // Started directly, the game is the job. Through Galaxy it is whatever then runs from the game's folder.
        return Task.FromResult(new LaunchSession { Game = game, Root = viaGalaxy ? null : root, JobId = viaGalaxy ? null : job, InstallDirs = [folder] });
    }

    /// <summary>Galaxy opens at the game's page, where its own install button is.</summary>
    public bool Install(Game game) => IsId(game) && ClientInstalled && places.Open(Id, "goggalaxy://openGameView/" + game.StoreGameId);

    public bool Uninstall(Game game) => IsId(game) && ClientInstalled && places.Open(Id, "goggalaxy://openGameView/" + game.StoreGameId);

    public async Task<GameArt> GetArtAsync(Game game, bool mayDownload, CancellationToken ct)
    {
        var have = new GameArt(art.Find(Id, game.StoreGameId, "cover"), art.Find(Id, game.StoreGameId, "hero"), null, null);
        if (!mayDownload || !places.Flags.IsOn(FeatureFlags.StoreArtDownload) || !_galaxy.TryGetValue(game.StoreGameId, out var known)) return have;
        return new(
            have.Cover ?? await art.FetchAsync(Id, game.StoreGameId, "cover", known.Cover, PictureHosts, ct).ConfigureAwait(false),
            have.Hero ?? await art.FetchAsync(Id, game.StoreGameId, "hero", known.Background, PictureHosts, ct).ConfigureAwait(false), null, null);
    }

    private bool IsId(Game game) => game.Store == Id && game.StoreGameId.Length is > 0 and <= 20 && game.StoreGameId.All(char.IsAsciiDigit);
}
