namespace App.Ui.Logic;

/// <summary>What the home row needs to know about a game.</summary>
public sealed record HomeGame(string Id, string Title, bool Installed, int PlaytimeMinutes, DateTimeOffset? LastPlayed);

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

    /// <summary>One line under the title: how long the game was played, and when last.</summary>
    public static string Describe(HomeGame game, DateTimeOffset now)
    {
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

    private static string Ago(TimeSpan span) => span.TotalDays switch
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
