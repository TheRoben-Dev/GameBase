using System.Text.Json;
using System.Text.Json.Nodes;

namespace App.Core.Config;

/// <param name="Collections">The collections the user put the game in, in the order of their names.</param>
/// <param name="KeepShell">Keep the Windows shell running while this game runs, or not, whatever its store says. Null leaves it to the store.</param>
/// <param name="SameAs">The user said this entry is the same game as the one with that id in another store.</param>
/// <param name="Separate">The user said this entry is not the game its title put it together with.</param>
/// <param name="Preferred">Of the copies of one game in several stores, this is the one the user wants to see and start.</param>
/// <param name="Display">Resolution, refresh rate and HDR for this game. Null leaves the display alone.</param>
/// <param name="Hidden">True: the user hid the game here. False: the user wants it shown although its store hides it. Null leaves it to the store.</param>
public sealed record GameChoice(IReadOnlyList<string> Collections, bool? KeepShell, string? SameAs = null, bool Separate = false, bool Preferred = false,
    Platform.GameDisplay? Display = null, bool? Hidden = null)
{
    public static GameChoice None { get; } = new([], null);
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
    private readonly Dictionary<string, Entry> _games = new(StringComparer.Ordinal);

    private sealed class Entry
    {
        public SortedSet<string> Collections { get; } = new(StringComparer.OrdinalIgnoreCase);
        public bool Separate, Preferred;
        public bool? KeepShell, Hidden;
        public string? SameAs;
        public Platform.GameDisplay? Display;
        public bool Empty => Collections.Count == 0 && KeepShell is null && !Separate && !Preferred && SameAs is null && Display is null && Hidden is null;
    }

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
                var entry = new Entry();
                if (game["collections"] is JsonArray names)
                    foreach (var name in names)
                        if (name is JsonValue value && value.TryGetValue<string>(out var text) && CleanName(text) is { } clean) entry.Collections.Add(clean);
                entry.KeepShell = game["keepShell"] is JsonValue keep && keep.TryGetValue<bool>(out var kept) ? kept : null;
                entry.Hidden = game["hidden"] is JsonValue hide && hide.TryGetValue<bool>(out var hid) ? hid : null;
                entry.Separate = Flag(game, "separate");
                entry.Preferred = Flag(game, "preferred");
                if (game["sameAs"] is JsonValue same && same.TryGetValue<string>(out var other) && other.Length is > 0 and <= MaxGameIdLength && other != id) entry.SameAs = other;
                if (game["display"] is JsonObject display)
                {
                    int? Number(string name) => display[name] is JsonValue v && v.TryGetValue<int>(out var n) ? n : null;
                    var wish = new Platform.GameDisplay(Number("width"), Number("height"), Number("refreshHz"),
                        display["hdr"] is JsonValue h && h.TryGetValue<bool>(out var hdr) ? hdr : null);
                    if (wish is { Empty: false, Valid: true }) entry.Display = wish;
                }
                if (!entry.Empty) _games[id] = entry;
            }
        }
        // A file that can't be read is treated as empty. It is only replaced when the user decides something again.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { _games.Clear(); }
    }

    private static bool Flag(JsonObject game, string name) => game[name] is JsonValue value && value.TryGetValue<bool>(out var on) && on;

    public GameChoice For(string gameId)
    {
        lock (_gate) return _games.TryGetValue(gameId, out var game) ? new([.. game.Collections], game.KeepShell, game.SameAs, game.Separate, game.Preferred, game.Display, game.Hidden) : GameChoice.None;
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
            var game = _games.GetValueOrDefault(gameId) ?? new Entry();
            if (member)
            {
                // A name that differs only in upper and lower case is the collection that is already there.
                var existing = Collections.FirstOrDefault(c => string.Equals(c, clean, StringComparison.OrdinalIgnoreCase));
                if (existing is null && Collections.Count >= MaxCollections) return false;
                game.Collections.Add(existing ?? clean);
            }
            else game.Collections.Remove(clean);
            Put(gameId, game);
            return Save();
        }
    }

    /// <param name="on">Null leaves it to the game's store again.</param>
    public bool SetKeepShell(string gameId, bool? on) => Change(gameId, game => game.KeepShell = on);

    /// <param name="hidden">True hides the game, false shows it whatever its store says, null leaves it to the store again.</param>
    public bool SetHidden(string gameId, bool? hidden) => Change(gameId, game => game.Hidden = hidden);

    /// <param name="display">Null, or a wish with nothing in it, leaves the display alone for this game again.</param>
    public bool SetDisplay(string gameId, Platform.GameDisplay? display)
    {
        if (display is { Valid: false }) return false;
        return Change(gameId, game => game.Display = display is { Empty: false } ? display : null);
    }

    /// <summary>Says which other entry this one is the same game as, or (with null) takes that back.</summary>
    public bool SetSameAs(string gameId, string? other)
    {
        if (other is not null && (other.Length is 0 or > MaxGameIdLength || other == gameId)) return false;
        return Change(gameId, game => { game.SameAs = other; if (other is not null) game.Separate = false; });
    }

    /// <summary>Keeps this entry apart from the games its title would put it with, or (with false) lets the title decide again.</summary>
    public bool SetSeparate(string gameId, bool on)
    {
        if (gameId.Length is 0 or > MaxGameIdLength) return false;
        lock (_gate)
        {
            var game = _games.GetValueOrDefault(gameId) ?? new Entry();
            game.Separate = on;
            if (on)
            {
                game.SameAs = null;
                // What was joined to this entry by hand is taken apart with it, or the join would hold it there.
                foreach (var (id, other) in _games.Where(g => g.Value.SameAs == gameId).ToList())
                {
                    other.SameAs = null;
                    Put(id, other);
                }
            }
            Put(gameId, game);
            return Save();
        }
    }

    /// <summary>Makes this copy the one that is shown, and no other of <paramref name="copies"/>.</summary>
    public bool SetPreferred(string gameId, IEnumerable<string> copies)
    {
        if (gameId.Length is 0 or > MaxGameIdLength) return false;
        lock (_gate)
        {
            foreach (var copy in copies.Append(gameId).Where(c => c.Length is > 0 and <= MaxGameIdLength).Distinct(StringComparer.Ordinal).ToList())
            {
                var game = _games.GetValueOrDefault(copy) ?? new Entry();
                game.Preferred = copy == gameId;
                Put(copy, game);
            }
            return Save();
        }
    }

    /// <summary>Forgets everything about a game that no longer exists, such as one the user took off their own list.</summary>
    public bool Forget(string gameId)
    {
        lock (_gate)
        {
            var changed = _games.Remove(gameId);
            foreach (var game in _games.Values.Where(g => g.SameAs == gameId).ToList()) { game.SameAs = null; changed = true; }
            foreach (var empty in _games.Where(g => g.Value.Empty).Select(g => g.Key).ToList()) _games.Remove(empty);
            return !changed || Save();
        }
    }

    private bool Change(string gameId, Action<Entry> change)
    {
        if (gameId.Length is 0 or > MaxGameIdLength) return false;
        lock (_gate)
        {
            var game = _games.GetValueOrDefault(gameId) ?? new Entry();
            change(game);
            Put(gameId, game);
            return Save();
        }
    }

    private void Put(string gameId, Entry game)
    {
        if (game.Empty) _games.Remove(gameId);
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
            if (game.KeepShell is { } keepShell) o["keepShell"] = keepShell;
            if (game.Hidden is { } hidden) o["hidden"] = hidden;
            if (game.SameAs is not null) o["sameAs"] = game.SameAs;
            if (game.Separate) o["separate"] = true;
            if (game.Preferred) o["preferred"] = true;
            if (game.Display is { } display)
            {
                var d = new JsonObject();
                if (display.Width is { } width) d["width"] = width;
                if (display.Height is { } height) d["height"] = height;
                if (display.RefreshHz is { } hz) d["refreshHz"] = hz;
                if (display.Hdr is { } hdr) d["hdr"] = hdr;
                o["display"] = d;
            }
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
