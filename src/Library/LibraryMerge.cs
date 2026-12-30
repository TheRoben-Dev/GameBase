using App.Core.Stores;

namespace App.Library;

/// <summary>A game as the library knows it: what the store said, the pictures found for it, and whether the account owns it.</summary>
public sealed record LibraryGame(Game Game, GameArt Art, bool Owned)
{
    public string Id => Game.Id;
}

/// <summary>
/// How fresh answers from a store change what the library already knows about that store's games.
/// Pure, so that every case can be tested: installed games need no account, owned games need no installation,
/// and neither refresh may lose what the other one found.
/// </summary>
public static class LibraryMerge
{
    /// <summary>The store's games after it reported what is installed right now.</summary>
    public static IReadOnlyList<LibraryGame> Installed(IEnumerable<LibraryGame> known, IEnumerable<Game> installed)
    {
        var result = new Dictionary<string, LibraryGame>(StringComparer.Ordinal);
        var before = known.ToDictionary(g => g.Id, StringComparer.Ordinal);
        foreach (var game in installed)
        {
            before.Remove(game.Id, out var old);
            result[game.Id] = new(game with
            {
                Installed = true,
                State = game.State == InstallState.NotInstalled ? InstallState.Ready : game.State,
                PlaytimeMinutes = Math.Max(game.PlaytimeMinutes, old?.Game.PlaytimeMinutes ?? 0),
                LastPlayed = Later(game.LastPlayed, old?.Game.LastPlayed),
                KeepExplorer = game.KeepExplorer || (old?.Game.KeepExplorer ?? false),
            }, old?.Art ?? GameArt.None, old?.Owned ?? false);
        }
        // What was installed and no longer is stays in the library only if the account owns it.
        foreach (var old in before.Values)
            if (old.Owned)
                result[old.Id] = old with { Game = old.Game with { Installed = false, State = InstallState.NotInstalled, InstallDir = null, Progress = null, SizeBytes = 0 } };
        return [.. result.Values];
    }

    /// <summary>The store's games after it reported what the account owns.</summary>
    public static IReadOnlyList<LibraryGame> Owned(IEnumerable<LibraryGame> known, IEnumerable<Game> owned)
    {
        var result = new Dictionary<string, LibraryGame>(StringComparer.Ordinal);
        var before = known.ToDictionary(g => g.Id, StringComparer.Ordinal);
        foreach (var game in owned)
        {
            if (before.Remove(game.Id, out var old))
            {
                // The installed copy's own details stay; the account adds what it knows across all the user's PCs.
                result[game.Id] = old with
                {
                    Owned = true,
                    Game = old.Game with
                    {
                        Title = old.Game.Installed ? old.Game.Title : game.Title,
                        PlaytimeMinutes = Math.Max(game.PlaytimeMinutes, old.Game.PlaytimeMinutes),
                        LastPlayed = Later(game.LastPlayed, old.Game.LastPlayed),
                    },
                };
            }
            else
            {
                result[game.Id] = new(game with { Installed = false, State = InstallState.NotInstalled, InstallDir = null }, GameArt.None, true);
            }
        }
        // Installed games the account does not list (a family member's, or a free game never played) stay as they are.
        foreach (var old in before.Values)
            if (old.Game.Installed) result[old.Id] = old with { Owned = false };
        return [.. result.Values];
    }

    private static DateTimeOffset? Later(DateTimeOffset? a, DateTimeOffset? b) => a is null ? b : b is null ? a : a > b ? a : b;
}
