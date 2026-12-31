using App.Core.Config;
using App.Core.Stores;

namespace App.Library;

/// <summary>One game as the user sees it: every store's copy of it together.</summary>
/// <param name="Shown">The copy that stands for the game, and the one that starts.</param>
/// <param name="Copies">All copies, the best store first. One entry for a game that only one store has.</param>
/// <param name="PlaytimeMinutes">Played in all copies together.</param>
/// <param name="Collections">The collections any copy is in.</param>
/// <param name="HiddenBy">Null for a game that is shown. "user" when the user hid it here, otherwise the store whose own program hides it.</param>
public sealed record MergedGame(LibraryGame Shown, IReadOnlyList<LibraryGame> Copies, int PlaytimeMinutes, DateTimeOffset? LastPlayed,
    string? Cover, string? Hero, IReadOnlyList<string> Collections, string? HiddenBy = null)
{
    public bool Hidden => HiddenBy is not null;
    public string Id => Shown.Id;
}

/// <summary>
/// Puts the same game from several stores into one entry. Pure: the library's games and the user's choices go
/// in, the entries come out, so that every case can be tested.
/// </summary>
public static class MergedLibrary
{
    public const string HiddenByUser = "user";

    /// <summary>
    /// Whether a game is hidden, and by whom. What the user said here about any copy decides, and hiding wins
    /// over showing. Without a word from the user, a game is hidden when a store's own program hides a copy of it.
    /// </summary>
    public static string? HiddenBy(IReadOnlyList<LibraryGame> copies, Func<string, GameChoice> choice, Func<LibraryGame, bool>? hiddenInStore)
    {
        var said = copies.Select(c => choice(c.Id).Hidden).Where(h => h is not null).ToList();
        if (said.Count > 0) return said.Contains(true) ? HiddenByUser : null;
        return hiddenInStore is null ? null : copies.FirstOrDefault(hiddenInStore)?.Game.Store;
    }

    /// <param name="hiddenInStore">True for a copy that its store's own program hides. Null where no store can tell.</param>
    public static IReadOnlyList<MergedGame> Build(IReadOnlyCollection<LibraryGame> games, Func<string, GameChoice> choice, Func<LibraryGame, bool>? hiddenInStore = null)
    {
        var groups = Groups(games, choice);
        var merged = new List<MergedGame>();
        foreach (var group in games.GroupBy(g => groups[g.Id], StringComparer.Ordinal))
        {
            var copies = group.OrderBy(g => StoreIds.Rank(g.Game.Store)).ThenBy(g => g.Id, StringComparer.Ordinal).ToList();
            var shown = GameMatcher.Shown(copies, c => c.Game.Store, c => c.Id, c => c.Game.Installed, c => choice(c.Id).Preferred);
            // A picture any copy has is better than none.
            var pictured = copies.Prepend(shown).ToList();
            DateTimeOffset? last = null;
            foreach (var copy in copies)
                if (copy.Game.LastPlayed is { } played && (last is null || played > last)) last = played;
            merged.Add(new(shown, copies, (int)Math.Min(int.MaxValue, copies.Sum(c => (long)c.Game.PlaytimeMinutes)), last,
                pictured.Select(c => c.Art.Cover ?? c.Art.Header).FirstOrDefault(p => p is not null), pictured.Select(c => c.Art.Hero).FirstOrDefault(p => p is not null),
                [.. copies.SelectMany(c => choice(c.Id).Collections).Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(n => n == GameChoices.Favorites ? 0 : 1).ThenBy(n => n, StringComparer.OrdinalIgnoreCase)],
                HiddenBy(copies, choice, hiddenInStore)));
        }
        return merged;
    }

    /// <summary>Every copy of the game this copy belongs to, itself included. Empty for a game the library does not have.</summary>
    public static IReadOnlyList<LibraryGame> CopiesOf(IReadOnlyCollection<LibraryGame> games, Func<string, GameChoice> choice, string gameId)
    {
        var groups = Groups(games, choice);
        return groups.TryGetValue(gameId, out var group) ? [.. games.Where(g => groups[g.Id] == group)] : [];
    }

    private static IReadOnlyDictionary<string, string> Groups(IReadOnlyCollection<LibraryGame> games, Func<string, GameChoice> choice) =>
        GameMatcher.Group([.. games.Select(g => (g.Id, g.Game.Store, g.Game.Title))], id => choice(id) is var c ? new(c.SameAs, c.Separate) : default);
}

/// <summary>
/// Measures how long a game ran, for stores that do not count it themselves. Pure: it is told what the session
/// shows and what time it is.
/// </summary>
public sealed class PlayClock
{
    private string? _game;
    private DateTimeOffset? _since;

    /// <param name="gameId">The game the session has, or null for none.</param>
    /// <param name="running">The game has shown a window, so the waiting before it does not count.</param>
    /// <returns>The game that just ended and the minutes it ran, once per game.</returns>
    public (string GameId, int Minutes)? Observe(string? gameId, bool running, DateTimeOffset now)
    {
        (string, int)? ended = null;
        if (_game is not null && gameId != _game)
        {
            if (_since is { } since) ended = (_game, (int)Math.Clamp(Math.Round((now - since).TotalMinutes), 0, 60 * 24 * 30));
            _game = null;
            _since = null;
        }
        if (gameId is not null)
        {
            _game = gameId;
            if (running) _since ??= now;
        }
        return ended;
    }
}
