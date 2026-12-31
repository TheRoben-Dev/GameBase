using System.Globalization;
using System.Net;
using System.Text.Json;
using App.Core.Diagnostics;
using App.Core.Stores;

namespace App.Stores.Steam;

/// <summary>What the Web API needs to answer for one account.</summary>
public sealed record SteamCredentials(string Key, ulong SteamId);

/// <summary>
/// Where credentials come from. For 1.0 that is the user's own Web API key; a web login can replace this
/// without touching anything else.
/// </summary>
public interface ISteamSignIn
{
    SteamCredentials? Current { get; }
}

/// <summary>
/// Counts calls per day (UTC) and refuses when the day's allowance is used up, so that a bug can never run a
/// user's key into the limit of Steam's terms (100,000 calls a day, https://steamcommunity.com/dev/apiterms).
/// </summary>
public sealed class SteamCallBudget(int perDay, TimeProvider time, Func<(string Day, int Count)?> load, Action<string, int> save)
{
    private readonly Lock _gate = new();
    private string? _day;
    private int _count;

    public int PerDay { get; } = Math.Clamp(perDay, 0, 90_000);

    public int UsedToday
    {
        get { lock (_gate) { Roll(); return _count; } }
    }

    public bool TryTake()
    {
        lock (_gate)
        {
            Roll();
            if (_count >= PerDay) return false;
            _count++;
            try { save(_day!, _count); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { }
            return true;
        }
    }

    private void Roll()
    {
        var today = time.GetUtcNow().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (_day is null)
        {
            (string Day, int Count)? stored = null;
            try { stored = load(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { }
            (_day, _count) = stored is { } s && s.Day == today ? (today, Math.Max(0, s.Count)) : (today, 0);
        }
        else if (_day != today)
        {
            (_day, _count) = (today, 0);
        }
    }
}

public sealed record SteamOwnedGame(uint AppId, string? Name, int PlaytimeMinutes, DateTimeOffset? LastPlayed);

/// <summary>
/// The Steam Web API calls this program makes, and nothing more. Every call returns an answer or a reason;
/// none throws for a network or server problem. The key travels in the address, as the API requires, so
/// addresses are never logged.
/// Methods: https://partner.steamgames.com/doc/webapi and https://developer.valvesoftware.com/wiki/Steam_Web_API
/// </summary>
public sealed class SteamWebApi(HttpClient http, ISteamSignIn signIn, SteamCallBudget budget, ILog log)
{
    public const string Host = "https://api.steampowered.com";

    public bool SignedIn => signIn.Current is not null;

    /// <summary>Checks a key by asking for the account's own public summary. Used when the user enters a key.</summary>
    public async Task<StoreAnswer<string>> CheckAsync(SteamCredentials credentials, CancellationToken ct)
    {
        var answer = await GetAsync("ISteamUser/GetPlayerSummaries/v2", credentials, $"steamids={credentials.SteamId}", ct).ConfigureAwait(false);
        if (!answer.Ok) return answer.Problem;
        using var json = answer.Value!;
        foreach (var player in Array(json.RootElement, "response", "players"))
            return Text(player, "personaname") ?? "";
        return StoreProblem.Failed;
    }

    public async Task<StoreAnswer<IReadOnlyList<SteamOwnedGame>>> GetOwnedGamesAsync(CancellationToken ct)
    {
        if (signIn.Current is not { } who) return StoreProblem.NotSignedIn;
        var answer = await GetAsync("IPlayerService/GetOwnedGames/v1", who,
            $"steamid={who.SteamId}&include_appinfo=1&include_played_free_games=1", ct).ConfigureAwait(false);
        if (!answer.Ok) return answer.Problem;
        using var json = answer.Value!;
        if (!json.RootElement.TryGetProperty("response", out var response) || response.ValueKind != JsonValueKind.Object) return StoreProblem.Failed;
        // With a key for another account and hidden game details, the answer is an empty object.
        if (!response.TryGetProperty("games", out _) && !response.TryGetProperty("game_count", out _)) return StoreProblem.Private;
        var games = new List<SteamOwnedGame>();
        foreach (var game in Array(json.RootElement, "response", "games"))
        {
            var id = Number(game, "appid") ?? 0;
            if (id is <= 0 or > uint.MaxValue) continue;
            games.Add(new((uint)id, Text(game, "name"), (int)Math.Clamp(Number(game, "playtime_forever") ?? 0, 0, int.MaxValue), Time(Number(game, "rtime_last_played"))));
        }
        return games;
    }

    /// <summary>The account's achievements for one game, with names, descriptions and icons from the game's schema.</summary>
    public async Task<StoreAnswer<IReadOnlyList<Achievement>>> GetAchievementsAsync(uint appId, string language, CancellationToken ct)
    {
        if (signIn.Current is not { } who) return StoreProblem.NotSignedIn;
        language = Language(language);
        var mine = await GetAsync("ISteamUserStats/GetPlayerAchievements/v1", who, $"steamid={who.SteamId}&appid={appId}&l={language}", ct, emptyOn400: true).ConfigureAwait(false);
        if (!mine.Ok) return mine.Problem;
        using var played = mine.Value!;
        var unlocked = new Dictionary<string, (bool Achieved, DateTimeOffset? At, string? Name, string? Description)>(StringComparer.Ordinal);
        foreach (var item in Array(played.RootElement, "playerstats", "achievements"))
            if (Text(item, "apiname") is { } api)
                unlocked[api] = (Number(item, "achieved") == 1, Time(Number(item, "unlocktime")), Text(item, "name"), Text(item, "description"));
        // A game without achievements answers with an error text and no list.
        if (unlocked.Count == 0) return new List<Achievement>();

        var result = new List<Achievement>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var schema = await GetAsync("ISteamUserStats/GetSchemaForGame/v2", who, $"appid={appId}&l={language}", ct, emptyOn400: true).ConfigureAwait(false);
        if (schema.Ok)
        {
            using var described = schema.Value!;
            foreach (var item in Array(described.RootElement, "game", "availableGameStats", "achievements"))
            {
                if (Text(item, "name") is not { } api || !unlocked.TryGetValue(api, out var state) || !seen.Add(api)) continue;
                var icon = Text(item, state.Achieved ? "icon" : "icongray");
                result.Add(new(api, Text(item, "displayName") ?? state.Name ?? api, Text(item, "description") ?? Blank(state.Description), state.Achieved, state.At,
                    icon is not null && icon.StartsWith("https://", StringComparison.Ordinal) ? icon : null, Number(item, "hidden") == 1));
            }
        }
        // Whatever the schema did not describe is still an achievement of this player.
        foreach (var (api, state) in unlocked)
            if (seen.Add(api)) result.Add(new(api, Blank(state.Name) ?? api, Blank(state.Description), state.Achieved, state.At, null, false));
        return result;
    }

    /// <summary>The account's friends with what they are doing right now.</summary>
    public async Task<StoreAnswer<IReadOnlyList<Friend>>> GetFriendsAsync(CancellationToken ct)
    {
        if (signIn.Current is not { } who) return StoreProblem.NotSignedIn;
        var list = await GetAsync("ISteamUser/GetFriendList/v1", who, $"steamid={who.SteamId}&relationship=friend", ct).ConfigureAwait(false);
        if (!list.Ok) return list.Problem;
        var ids = new List<ulong>();
        using (var json = list.Value!)
        {
            foreach (var friend in Array(json.RootElement, "friendslist", "friends"))
                if (ulong.TryParse(Text(friend, "steamid"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) && SteamFiles.IsPersonId(id)) ids.Add(id);
        }

        var friends = new List<Friend>();
        // GetPlayerSummaries takes up to 100 accounts per call.
        foreach (var batch in ids.Distinct().Chunk(100))
        {
            var summaries = await GetAsync("ISteamUser/GetPlayerSummaries/v2", who, "steamids=" + string.Join(',', batch), ct).ConfigureAwait(false);
            if (!summaries.Ok) return friends.Count > 0 ? friends : summaries.Problem;
            using var json = summaries.Value!;
            foreach (var player in Array(json.RootElement, "response", "players"))
            {
                if (Text(player, "steamid") is not { } id) continue;
                var avatar = Text(player, "avatarfull") ?? Text(player, "avatarmedium");
                var state = Number(player, "personastate") ?? 0;
                var status = state is >= 0 and <= 6 ? (FriendStatus)(int)state : FriendStatus.Offline;
                friends.Add(new("steam", id, Text(player, "personaname") ?? id, status, Blank(Text(player, "gameextrainfo")), Blank(Text(player, "gameid")),
                    avatar is not null && avatar.StartsWith("https://", StringComparison.Ordinal) ? avatar : null, Time(Number(player, "lastlogoff"))));
            }
        }
        return friends;
    }

    private async Task<StoreAnswer<JsonDocument>> GetAsync(string method, SteamCredentials who, string query, CancellationToken ct, bool emptyOn400 = false)
    {
        if (!budget.TryTake())
        {
            log.Warn("steam.api.daily-limit", ("method", method), ("perDay", budget.PerDay));
            return StoreProblem.DailyLimit;
        }
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{Host}/{method}/?key={Uri.EscapeDataString(who.Key)}&format=json&{query}");
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            var ms = (int)System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            var problem = response.StatusCode switch
            {
                HttpStatusCode.OK => StoreProblem.None,
                // Steam answers 401 for a friend list or library that is hidden from this key, and 403 for a key it does not accept.
                HttpStatusCode.Unauthorized => StoreProblem.Private,
                HttpStatusCode.Forbidden => StoreProblem.KeyRefused,
                HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable => StoreProblem.Busy,
                HttpStatusCode.BadRequest when emptyOn400 => StoreProblem.None,
                _ => StoreProblem.Failed,
            };
            log.Info("steam.api", ("method", method), ("status", (int)response.StatusCode), ("ms", ms));
            if (problem != StoreProblem.None) return problem;
            if (response.Content.Headers.ContentLength > MaxAnswer) return StoreProblem.Failed;
            await using var body = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            return await JsonDocument.ParseAsync(body, new JsonDocumentOptions { MaxDepth = 32 }, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException e)
        {
            // The exception text of an HTTP failure can contain the address, and with it the key.
            log.Warn("steam.api.unreachable", ("method", method), ("error", e.HttpRequestError.ToString()));
            return StoreProblem.Offline;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            log.Warn("steam.api.timeout", ("method", method));
            return StoreProblem.Offline;
        }
        catch (JsonException)
        {
            log.Warn("steam.api.unreadable", ("method", method));
            return StoreProblem.Failed;
        }
    }

    private const long MaxAnswer = 32 * 1024 * 1024;

    private static IEnumerable<JsonElement> Array(JsonElement root, params string[] path)
    {
        var node = root;
        foreach (var name in path)
            if (node.ValueKind != JsonValueKind.Object || !node.TryGetProperty(name, out node)) yield break;
        if (node.ValueKind != JsonValueKind.Array) yield break;
        foreach (var item in node.EnumerateArray())
            if (item.ValueKind == JsonValueKind.Object) yield return item;
    }

    private static string? Text(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static long? Number(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number) ? number : null;

    private static DateTimeOffset? Time(long? unixSeconds) =>
        unixSeconds is > 0 and < 253402300800 ? DateTimeOffset.FromUnixTimeSeconds(unixSeconds.Value) : null;

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;

    // Steam names languages in English words ("english", "german"). Anything else falls back to English.
    private static string Language(string language) =>
        language.Length is > 0 and <= 20 && language.All(c => c is >= 'a' and <= 'z') ? language : "english";
}
