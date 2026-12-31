namespace App.Ui.Logic;

/// <summary>What the home row needs to know about a game.</summary>
/// <param name="State">ready, updateWaiting, working, paused, needsRepair, uninstalling or notInstalled, as the Host says it.</param>
/// <param name="Progress">0 to 1 while the store downloads or installs, when it is known.</param>
/// <param name="Copies">Every store's copy of the game when several stores have it, a line each: store, id, 1 or 0 for installed, state. Empty otherwise.</param>
/// <param name="HiddenBy">Empty for a game that is shown. "user" for one the user hid here, otherwise the store whose own program hides it.</param>
public sealed record HomeGame(string Id, string Title, bool Installed, int PlaytimeMinutes, DateTimeOffset? LastPlayed,
    string State = "ready", double? Progress = null, string Store = "", bool Owned = false, long SizeBytes = 0, string Collections = "", bool KeepShell = false,
    string Copies = "", GameWish? Display = null, string HiddenBy = "")
{
    /// <summary>Hidden games are only known here between the right PIN and the next lock, and are shown only under their own filter.</summary>
    public bool Hidden => HiddenBy.Length > 0;

    /// <summary>The copies as text, for <see cref="Copies"/>.</summary>
    public static string CopiesText(IEnumerable<GameCopy> copies) => string.Join('\n', copies.Select(c => $"{c.Store}\t{c.Id}\t{(c.Installed ? 1 : 0)}\t{c.State}"));

    /// <summary>Every store's copy of this game. Empty for a game that only one store has.</summary>
    public IReadOnlyList<GameCopy> CopyList =>
        Copies.Length == 0 ? [] : [.. Copies.Split('\n').Select(line => line.Split('\t')).Where(p => p.Length == 4).Select(p => new GameCopy(p[1], p[0], p[2] == "1", p[3]))];

    /// <summary>True for the entry's own id and for the id of any of its copies.</summary>
    public bool Is(string id) => Id == id || (Copies.Length > 0 && CopyList.Any(c => c.Id == id));

    /// <summary>The stores that have this game, the shown one first.</summary>
    public IReadOnlyList<string> Stores => Copies.Length == 0 ? [Store] : [Store, .. CopyList.Select(c => c.Store).Where(s => s != Store)];

    /// <summary>The collections the user put it in. Kept as one text, a line each, so that two games with the same facts compare as equal.</summary>
    public string[] InCollections => Collections.Length == 0 ? [] : Collections.Split('\n');
    public bool In(string collection) => Collections.Length > 0 && InCollections.Contains(collection, StringComparer.OrdinalIgnoreCase);
}

/// <summary>What a game asks of the display while it runs. Null parts are left as they are.</summary>
public sealed record GameWish(int? Width = null, int? Height = null, int? RefreshHz = null, bool? Hdr = null)
{
    public bool Empty => Width is null && Height is null && RefreshHz is null && Hdr is null;
}

/// <summary>What the main display lists, and how it is set now.</summary>
/// <param name="Hdr">Null for a display without HDR.</param>
public sealed record DisplayFacts(IReadOnlyList<(int Width, int Height, int RefreshHz)> Modes, int Width, int Height, int RefreshHz, bool? Hdr);

/// <summary>One store's copy of a game.</summary>
public sealed record GameCopy(string Id, string Store, bool Installed, string State);

public static class HomeRow
{
    /// <summary>
    /// The games on the home row: installed ones, the most recently played first, then the ones never played by
    /// name. A fixed order, so the row looks the same on every start until the user plays something.
    /// </summary>
    public static IReadOnlyList<HomeGame> Pick(IEnumerable<HomeGame> library, int count) =>
    [
        .. library.Where(g => g.Installed)
            .OrderByDescending(g => g.LastPlayed ?? DateTimeOffset.MinValue)
            .ThenBy(g => g.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(g => g.Id, StringComparer.Ordinal)
            .Take(count),
    ];

    /// <summary>What to say on a home row without games.</summary>
    /// <param name="steamInstalled">Whether Steam is on this PC, or nothing when the Host has no Steam at all.</param>
    public static string WhyEmpty(bool? steamInstalled, bool canDemo)
    {
        var why = steamInstalled switch
        {
            true => "No game is installed on this PC yet. Install one with Steam or another store and it shows up here by itself. Any other program can be added under Settings, Stores and accounts.",
            false => "No games were found on this PC. Games installed with Steam, GOG, Epic, the Xbox app, EA, Ubisoft Connect or Battle.net show up here by themselves. Any other program can be added under Settings, Stores and accounts.",
            null => "No games were found.",
        };
        return canDemo ? why + " Until then, the demo shows how this feels, with made-up games. Nothing real is started in it." : why;
    }

    /// <summary>True when both rows show the same games in the same order, whatever else changed about them.</summary>
    public static bool SameGames(IReadOnlyList<HomeGame> a, IReadOnlyList<HomeGame> b)
    {
        if (a.Count != b.Count) return false;
        for (var i = 0; i < a.Count; i++) if (a[i].Id != b[i].Id) return false;
        return true;
    }

    /// <summary>A game can be started unless its store is busy with its files right now.</summary>
    public static bool CanStart(HomeGame game) => game.State is not ("working" or "paused" or "uninstalling" or "notInstalled");

    /// <summary>What the store is doing with the game's files, or nothing when the game is simply ready. Progress is approximate.</summary>
    public static string? Status(HomeGame game)
    {
        var percent = game.Progress is { } p ? $"  ·  about {Math.Clamp((int)Math.Round(p * 100), 0, 100)} %" : "";
        return game.State switch
        {
            "working" => "Downloading" + percent,
            "paused" => "Download paused" + percent,
            "updateWaiting" => "An update is waiting. It installs before the game starts.",
            "needsRepair" => "Some files are missing. The store repairs them before the game starts.",
            "uninstalling" => "Being removed",
            "notInstalled" => "Not installed",
            _ => null,
        };
    }

    /// <summary>One line under the title: what the store is doing with the game, or how long it was played, and when last.</summary>
    public static string Describe(HomeGame game, DateTimeOffset now)
    {
        if (Status(game) is { } status) return status;
        if (game.PlaytimeMinutes <= 0 && game.LastPlayed is null) return "Not played yet";
        var played = game.PlaytimeMinutes switch
        {
            <= 0 => null,
            < 60 => $"{game.PlaytimeMinutes} min played",
            < 600 => $"{game.PlaytimeMinutes / 60.0:0.#} h played",
            _ => $"{game.PlaytimeMinutes / 60} h played",
        };
        var last = game.LastPlayed is { } at ? "Last played " + Ago(now - at) : null;
        return played is null ? last! : last is null ? played : $"{played}  ·  {last}";
    }

    public static string Ago(TimeSpan span) => span.TotalDays switch
    {
        < 0 => "today",
        < 1 when span.TotalHours < 1 => "just now",
        < 1 => "today",
        < 2 => "yesterday",
        < 14 => $"{(int)span.TotalDays} days ago",
        < 60 => $"{(int)(span.TotalDays / 7)} weeks ago",
        < 730 => $"{(int)(span.TotalDays / 30)} months ago",
        _ => $"{(int)(span.TotalDays / 365)} years ago",
    };
}
