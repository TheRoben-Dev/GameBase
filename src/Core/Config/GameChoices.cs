using System.Text.Json;
using System.Text.Json.Nodes;

namespace App.Core.Config;

/// <param name="Collections">The collections the user put the game in, in the order of their names.</param>
/// <param name="KeepShell">Keep the Windows shell running while this game runs, whatever its store says.</param>
public sealed record GameChoice(IReadOnlyList<string> Collections, bool KeepShell)
{
    public static GameChoice None { get; } = new([], false);
}

/// <summary>
/// What the user decided about single games: the collections a game is in, and its own settings. Kept in a file
/// of its own beside the settings, not in the library's memory, because the library can always be fetched again
/// and this cannot.
/// </summary>
public sealed class GameChoices
{
    public const string Favorites = "Favorites";
    public const int MaxNameLength = 40, MaxCollections = 60, MaxGameIdLength = 128;
    private readonly string _path;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, (SortedSet<string> Collections, bool KeepShell)> _games = new(StringComparer.Ordinal);

    public GameChoices(string path)
    {
        _path = path;
        try
        {
            if (!File.Exists(path)) return;
            var root = JsonNode.Parse(File.ReadAllText(path), documentOptions: new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (root?["games"] is not JsonObject games) return;
            foreach (var (id, node) in games)
            {
                if (id.Length is 0 or > MaxGameIdLength || node is not JsonObject game) continue;
                var collections = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
                if (game["collections"] is JsonArray names)
                    foreach (var name in names)
                        if (name is JsonValue value && value.TryGetValue<string>(out var text) && CleanName(text) is { } clean) collections.Add(clean);
                var keepShell = game["keepShell"] is JsonValue keep && keep.TryGetValue<bool>(out var on) && on;
                if (collections.Count > 0 || keepShell) _games[id] = (collections, keepShell);
            }
        }
        // A file that can't be read is treated as empty. It is only replaced when the user decides something again.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { _games.Clear(); }
    }

    public GameChoice For(string gameId)
    {
        lock (_gate) return _games.TryGetValue(gameId, out var game) ? new([.. game.Collections], game.KeepShell) : GameChoice.None;
    }

    /// <summary>Every collection that has a game in it. Favorites comes first, the others by name.</summary>
    public IReadOnlyList<string> Collections
    {
        get
        {
            lock (_gate)
            {
                return [.. _games.Values.SelectMany(g => g.Collections).Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(n => n == Favorites ? 0 : 1).ThenBy(n => n, StringComparer.OrdinalIgnoreCase)];
            }
        }
    }

    /// <returns>False for a name that can't be one, or when there are already as many collections as fit.</returns>
    public bool SetCollection(string gameId, string name, bool member)
    {
        if (gameId.Length is 0 or > MaxGameIdLength || CleanName(name) is not { } clean) return false;
        lock (_gate)
        {
            var game = _games.TryGetValue(gameId, out var known) ? known : (new SortedSet<string>(StringComparer.OrdinalIgnoreCase), false);
            if (member)
            {
                // A name that differs only in upper and lower case is the collection that is already there.
                var existing = Collections.FirstOrDefault(c => string.Equals(c, clean, StringComparison.OrdinalIgnoreCase));
                if (existing is null && Collections.Count >= MaxCollections) return false;
                game.Item1.Add(existing ?? clean);
            }
            else game.Item1.Remove(clean);
            Put(gameId, game);
            return Save();
        }
    }

    public bool SetKeepShell(string gameId, bool on)
    {
        if (gameId.Length is 0 or > MaxGameIdLength) return false;
        lock (_gate)
        {
            var game = _games.TryGetValue(gameId, out var known) ? known : (new SortedSet<string>(StringComparer.OrdinalIgnoreCase), false);
            Put(gameId, (game.Item1, on));
            return Save();
        }
    }

    private void Put(string gameId, (SortedSet<string> Collections, bool KeepShell) game)
    {
        if (game.Collections.Count == 0 && !game.KeepShell) _games.Remove(gameId);
        else _games[gameId] = game;
    }

    /// <summary>A collection's name as it is kept: trimmed, single spaces, no control characters. Null when nothing usable is left or it is too long.</summary>
    public static string? CleanName(string name)
    {
        if (name.Any(char.IsControl) || name.Any(char.IsSurrogate)) return null;
        var clean = string.Join(' ', name.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        return clean.Length is 0 or > MaxNameLength ? null : clean;
    }

    private bool Save()
    {
        var games = new JsonObject();
        foreach (var (id, game) in _games.OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var o = new JsonObject();
            if (game.Collections.Count > 0) o["collections"] = new JsonArray([.. game.Collections.Select(c => (JsonNode)c)]);
            if (game.KeepShell) o["keepShell"] = true;
            games[id] = o;
        }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
            File.WriteAllText(_path + ".new", new JsonObject { ["games"] = games }.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            File.Move(_path + ".new", _path, overwrite: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
