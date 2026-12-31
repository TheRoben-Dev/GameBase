using System.Runtime.CompilerServices;
using App.Core.Platform;
using App.Core.Stores;

namespace App.Stores.Ubisoft;

public sealed record UbisoftGame(string Id, string Title, string Folder);

/// <summary>
/// Installed Ubisoft Connect games, from the launcher's own registry entries: one key per game, named by
/// Ubisoft's number for it, with the folder. The title is the one in Windows' list of installed programs.
/// The same entries Playnite's Ubisoft plugin reads (MIT, see THIRD_PARTY_NOTICES.md).
/// </summary>
public static class UbisoftFiles
{
    public const string InstallsKey = @"SOFTWARE\ubisoft\Launcher\Installs";

    public static IReadOnlyList<UbisoftGame> Installed(IRegistryReader registry, IReadOnlyList<InstalledProgram> programs)
    {
        var games = new Dictionary<string, UbisoftGame>(StringComparer.Ordinal);
        // The launcher is a 32-bit program, so its entries are normally on that side of the registry.
        foreach (var wow32 in new[] { true, false })
        {
            foreach (var id in registry.SubKeys(RegistryRoot.LocalMachine, InstallsKey, wow32))
            {
                if (id.Length is 0 or > 12 || !id.All(char.IsAsciiDigit) || games.ContainsKey(id)) continue;
                var folder = InstalledPrograms.Folder(registry.Value(RegistryRoot.LocalMachine, InstallsKey + "\\" + id, "InstallDir", wow32));
                if (!StoreFolders.Exists(folder)) continue;
                var title = Titles.Clean(programs.FirstOrDefault(p => p.Key.Equals("Uplay Install " + id, StringComparison.OrdinalIgnoreCase))?.Name ?? Path.GetFileName(folder!));
                if (title.Length > 0) games[id] = new(id, title, folder!);
            }
        }
        return [.. games.Values];
    }

    /// <summary>The launcher's own address for starting a game.</summary>
    public static string LaunchAddress(string id) => "uplay://launch/" + id;
}

public sealed class UbisoftStore(StorePlaces places) : IStoreProvider, IStoreClient
{
    public string Id => StoreIds.Ubisoft;
    public StoreFeatures Features => StoreFeatures.None;
    public bool ClientInstalled => places.Programs().Any(p => p.Name is "Ubisoft Connect" or "Uplay");

    public async IAsyncEnumerable<Game> GetInstalledAsync([EnumeratorCancellation] CancellationToken ct)
    {
        var games = await Task.Run(() => UbisoftFiles.Installed(places.Registry, places.Programs()), ct).ConfigureAwait(false);
        foreach (var game in games)
            yield return new() { Store = Id, StoreGameId = game.Id, Title = game.Title, Installed = true, State = InstallState.Ready, InstallDir = game.Folder };
    }

#pragma warning disable CS1998 // Nothing to await: installed games only.
    public async IAsyncEnumerable<Game> GetOwnedAsync([EnumeratorCancellation] CancellationToken ct) { yield break; }
#pragma warning restore CS1998

    public Task<LaunchSession> LaunchAsync(Game game, CancellationToken ct)
    {
        if (game.Store != Id || game.StoreGameId.Length is 0 or > 12 || !game.StoreGameId.All(char.IsAsciiDigit)) throw new InvalidOperationException("Not a Ubisoft Connect game.");
        if (!places.Open(Id, UbisoftFiles.LaunchAddress(game.StoreGameId))) throw new InvalidOperationException("Ubisoft Connect did not accept the request to start the game.");
        // The launcher starts the game. The game is whatever then runs from its folder.
        return Task.FromResult(new LaunchSession { Game = game, InstallDirs = game.InstallDir is { } folder ? [folder] : [] });
    }
}
