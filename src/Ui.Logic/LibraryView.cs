using System.Globalization;

namespace App.Ui.Logic;

public enum LibrarySort { Name, Recent, Playtime }

/// <param name="Id">all, installed, notInstalled, c:NAME for a collection, hidden.</param>
public sealed record LibraryFilter(string Id, string Label, int Count);

/// <summary>What the library screen shows: which games, in which order, and where a jump lands.</summary>
public static class LibraryView
{
    public const string All = "all", Installed = "installed", NotInstalled = "notInstalled", Favorites = "Favorites";
    /// <summary>The filter that shows the hidden games, and nothing else does. It is offered only while they are unlocked.</summary>
    public const string Hidden = "hidden";
    /// <summary>What a collection's filter id starts with. The rest is the collection's name.</summary>
    public const string CollectionPrefix = "c:";

    /// <summary>Every collection that has a game in it: Favorites first, the others by name.</summary>
    public static IReadOnlyList<string> Collections(IEnumerable<HomeGame> games) =>
        [.. games.Where(g => !g.Hidden).SelectMany(g => g.InCollections).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n == Favorites ? 0 : 1).ThenBy(Fold, StringComparer.Ordinal)];

    /// <summary>The filters worth offering for these games, each with how many games it would show.</summary>
    public static IReadOnlyList<LibraryFilter> Filters(IReadOnlyCollection<HomeGame> all)
    {
        // Hidden games count under their own filter only.
        var hidden = all.Count(g => g.Hidden);
        IReadOnlyCollection<HomeGame> games = hidden == 0 ? all : [.. all.Where(g => !g.Hidden)];
        var installed = games.Count(g => g.Installed);
        var filters = new List<LibraryFilter> { new(All, "All", games.Count), new(Installed, "Installed", installed) };
        if (installed < games.Count) filters.Add(new(NotInstalled, "Not installed", games.Count - installed));
        foreach (var collection in Collections(games)) filters.Add(new(CollectionPrefix + collection, collection, games.Count(g => g.In(collection))));
        if (hidden > 0) filters.Add(new(Hidden, "Hidden", hidden));
        return filters;
    }

    /// <param name="search">Words that must all be part of the title. Case and accents make no difference.</param>
    public static IReadOnlyList<HomeGame> Pick(IEnumerable<HomeGame> games, string filter, LibrarySort sort, string? search = null)
    {
        var terms = Fold(search ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var picked = games.Where(g => g.Hidden == (filter == Hidden)).Where(g => filter switch
        {
            Installed => g.Installed,
            NotInstalled => !g.Installed,
            _ when filter.StartsWith(CollectionPrefix, StringComparison.Ordinal) => g.In(filter[CollectionPrefix.Length..]),
            _ => true,
        }).Select(g => (Game: g, Name: Fold(g.Title))).Where(g => terms.All(t => g.Name.Contains(t, StringComparison.Ordinal)));
        var ordered = sort switch
        {
            LibrarySort.Recent => picked.OrderByDescending(g => g.Game.LastPlayed ?? DateTimeOffset.MinValue).ThenBy(g => g.Name, StringComparer.Ordinal),
            LibrarySort.Playtime => picked.OrderByDescending(g => g.Game.PlaytimeMinutes).ThenBy(g => g.Name, StringComparer.Ordinal),
            _ => picked.OrderBy(g => g.Name, StringComparer.Ordinal),
        };
        return [.. ordered.ThenBy(g => g.Game.Id, StringComparer.Ordinal).Select(g => g.Game)];
    }

    private const string Accented = "àáâãäåāăąçćĉċčďđèéêëēĕėęěĝğġģĥħìíîïĩīĭįıĵķĺļľŀłñńņňòóôõöøōŏőŕŗřśŝşšţťŧùúûüũūŭůűųŵýÿŷźżž";
    private const string Plain = "aaaaaaaaacccccddeeeeeeeeegggghhiiiiiiiiijklllllnnnnooooooooorrrsssstttuuuuuuuuuuwyyyzzz";

    /// <summary>
    /// A title as it is compared: lower case, and accented Latin letters as their plain ones. Done by hand because
    /// the program runs without the system's language tables, so that it behaves the same on every PC.
    /// </summary>
    public static string Fold(string text)
    {
        var lower = text.ToLowerInvariant();
        var changed = false;
        foreach (var c in lower) if (c >= '\u00C0') { changed = true; break; }
        if (!changed) return lower;
        var folded = new System.Text.StringBuilder(lower.Length + 2);
        foreach (var c in lower)
        {
            var at = c < '\u00C0' ? -1 : Accented.IndexOf(c);
            if (at >= 0) folded.Append(Plain[at]);
            else if (c == 'ß') folded.Append("ss");
            else if (c == 'æ') folded.Append("ae");
            else if (c == 'œ') folded.Append("oe");
            else folded.Append(c);
        }
        return folded.ToString();
    }

    public static string NameOf(LibrarySort sort) => sort switch
    {
        LibrarySort.Recent => "Last played",
        LibrarySort.Playtime => "Time played",
        _ => "Name",
    };

    public static LibrarySort Next(LibrarySort sort) => (LibrarySort)(((int)sort + 1) % 3);

    /// <summary>The letter a title is filed under. Everything that starts with no letter shares one place.</summary>
    public static char Letter(string title)
    {
        foreach (var c in Fold(title))
        {
            if (char.IsLetter(c)) return char.ToUpperInvariant(c);
            if (char.IsDigit(c)) return '#';
        }
        return '#';
    }

    /// <summary>
    /// In a list sorted by name: forward to the first game of the next letter, back to the first game of this
    /// letter, or of the one before when already there.
    /// </summary>
    /// <returns>The index to focus, which is the old one when there is nowhere to go.</returns>
    public static int Jump(IReadOnlyList<HomeGame> shown, int focus, int direction)
    {
        if (shown.Count == 0 || focus < 0 || focus >= shown.Count) return focus;
        var letter = Letter(shown[focus].Title);
        if (direction > 0)
        {
            for (var i = focus + 1; i < shown.Count; i++) if (Letter(shown[i].Title) != letter) return i;
            return focus;
        }
        var start = focus;
        while (start > 0 && Letter(shown[start - 1].Title) == letter) start--;
        if (start < focus || start == 0) return start;
        var before = Letter(shown[start - 1].Title);
        start--;
        while (start > 0 && Letter(shown[start - 1].Title) == before) start--;
        return start;
    }
}

public sealed record GameAction(string Id, string Label);

/// <summary>What can be done with a game right now. Only what its store really offers is listed.</summary>
public static class GameActions
{
    public const string Start = "start", Install = "install", Downloads = "downloads", Achievements = "achievements",
        StorePage = "storePage", Hub = "hub", Remove = "remove", Options = "options", Copies = "copies", Forget = "forget";

    /// <param name="storeFeatures">What the game's store can do, as the Host names it: install, achievements and so on.</param>
    /// <param name="choices">The Host keeps collections and a game's own settings.</param>
    public static IReadOnlyList<GameAction> For(HomeGame game, IReadOnlyCollection<string> storeFeatures, bool choices = false)
    {
        var store = Texts.StoreName(game.Store);
        var actions = new List<GameAction>();
        var canInstall = storeFeatures.Contains("install");
        // Only Steam installs and removes on request. The others show the game in their own program, where the user does it.
        var with = game.Store is "steam" or "sim" ? "" : $" with {Texts.ClientName(game.Store)}";
        if (game.Installed && HomeRow.CanStart(game)) actions.Add(new(Start, game.State == "updateWaiting" ? "Update and start" : "Start"));
        else if (game.State is "working" or "paused") { if (game.Store == "steam") actions.Add(new(Downloads, $"Show the download in {store}")); }
        else if (!game.Installed && canInstall && game.State != "uninstalling") actions.Add(new(Install, "Install" + with));
        if (game.Copies.Length > 0) actions.Add(new(Copies, $"Store  ·  {Texts.StoreLabel(game.Store)}"));
        if (storeFeatures.Contains("achievements")) actions.Add(new(Achievements, "Achievements"));
        if (game.Store == "steam")
        {
            actions.Add(new(StorePage, $"Store page in {store}"));
            actions.Add(new(Hub, $"Community hub in {store}"));
        }
        if (choices) actions.Add(new(Options, game.In(LibraryView.Favorites) ? "Collections and settings  ·  Favorite" : "Collections and settings"));
        if (game.Installed && canInstall && game.State != "uninstalling") actions.Add(new(Remove, "Remove from this PC" + with));
        if (storeFeatures.Contains("userList")) actions.Add(new(Forget, "Take off my list"));
        return actions;
    }

    /// <summary>The rows of the store picker: every copy, and what choosing it means.</summary>
    public static IReadOnlyList<(GameCopy Copy, string Label, string Value)> CopyRows(HomeGame game) =>
        [.. game.CopyList.Select(c => (c, Texts.StoreLabel(c.Store), (c.Id == game.Id ? "Shown  ·  " : "") + (c.Installed ? "Installed" : "Not installed")))];
}

/// <param name="Id">c:NAME for a collection, new for the row that makes one, keepShell for the game's own setting, separate and sameAs for corrections.</param>
public sealed record GameOption(string Id, string Label, string Value, string About);

/// <summary>The rows of a game's "collections and settings".</summary>
public static class GameOptions
{
    public const string Hide = "hidden";
    public const string New = "new", KeepShell = "keepShell", Separate = "separate", SameAs = "sameAs", Resolution = "resolution", Refresh = "refresh", Hdr = "hdr";
    public const string AsItIs = "As it is";

    /// <param name="matching">The Host puts the same game from several stores together and takes corrections.</param>
    /// <param name="display">What the main display can do, where the Host sets it per game; null leaves those rows out.</param>
    /// <param name="hiding">The Host keeps hidden games behind a PIN.</param>
    public static IReadOnlyList<GameOption> For(HomeGame game, IReadOnlyList<string> collections, bool matching = false, DisplayFacts? display = null, bool hiding = false)
    {
        var rows = new List<GameOption>();
        // Favorites is always offered, also before any game is in it.
        foreach (var name in collections.Prepend(LibraryView.Favorites).Distinct(StringComparer.OrdinalIgnoreCase))
            rows.Add(new(LibraryView.CollectionPrefix + name, name, game.In(name) ? "In it" : "", game.In(name) ? "Takes the game out of this collection." : "Puts the game into this collection. Collections are filters in the library."));
        rows.Add(new(New, "New collection", "", "Names a new collection and puts this game into it. A collection lasts for as long as a game is in it."));
        if (game.Installed)
            rows.Add(new(KeepShell, "Keep the Windows shell running", game.KeepShell ? "On" : "Off",
                "For a game or launcher that does not start, or shows no window, while Explorer is closed. The taskbar stays hidden. It is on from the start for games of the Xbox app, which need the shell. It has no effect in safe mode, where Explorer runs anyway."));
        if (game.Installed && display is not null)
        {
            const string restored = " The display is put back when the game ends. It is left alone in safe mode.";
            var wish = game.Display ?? new();
            rows.Add(new(Resolution, "Resolution while it runs", wish.Width is { } w && wish.Height is { } h ? Size(w, h) : AsItIs,
                "Sets the display to this size before the game starts, for a game that runs better or looks right only at one size. The screen goes black for a moment when it changes." + restored));
            rows.Add(new(Refresh, "Refresh rate while it runs", wish.RefreshHz is { } hz ? Rate(hz) : AsItIs,
                "Sets how often the display draws while this game runs." + restored));
            if (display.Hdr is not null)
                rows.Add(new(Hdr, "HDR while it runs", wish.Hdr switch { true => "On", false => "Off", _ => AsItIs },
                    "Turns Windows HDR on or off for this game." + restored));
        }
        if (hiding)
        {
            const string where = "Hidden games are in the menu under Hidden games, behind your PIN.";
            rows.Add(!game.Hidden
                ? new(Hide, "Hide this game", "", "Takes the game out of the library, the home row and the search. " + where)
                : new(Hide, "Show this game again", game.HiddenBy == "user" ? "Hidden" : $"Hidden in {Texts.StoreName(game.HiddenBy)}",
                    game.HiddenBy == "user" ? "Puts the game back into the library." : $"Puts the game back into the library here. In {Texts.StoreName(game.HiddenBy)} itself it stays hidden."));
        }
        if (matching)
        {
            if (game.Copies.Length > 0)
                rows.Add(new(Separate, "Not the same game", "", $"Takes the {Texts.StoreLabel(game.Store)} copy out of this entry and lists it as a game of its own. For two different games that were put together because their names are alike."));
            rows.Add(new(SameAs, "Same game as another entry", "", "Joins this entry with another store's entry for the same game, when their names differ too much to be matched by themselves."));
        }
        return rows;
    }

    public static string Size(int width, int height) => $"{width} × {height}";
    public static string Rate(int hz) => $"{hz} Hz";

    /// <summary>The sizes to pick from, the largest first. The first choice, null, leaves the size as it is.</summary>
    public static IReadOnlyList<(int Width, int Height)?> Sizes(DisplayFacts display) =>
        [null, .. display.Modes.Select(m => (m.Width, m.Height)).Distinct().OrderByDescending(m => (long)m.Width * m.Height).ThenByDescending(m => m.Width).Select(m => ((int, int)?)m)];

    /// <summary>The rates the display lists for the size the game will run at: the one it asks for, or the one that is set now.</summary>
    public static IReadOnlyList<int?> Rates(DisplayFacts display, GameWish? wish) =>
        [null, .. display.Modes.Where(m => (m.Width, m.Height) == (wish?.Width ?? display.Width, wish?.Height ?? display.Height)).Select(m => m.RefreshHz).Distinct().OrderByDescending(hz => hz).Select(hz => (int?)hz)];

    /// <summary>The wish with another size. A rate that the display does not list for that size is dropped with it.</summary>
    public static GameWish WithSize(GameWish? wish, (int Width, int Height)? size, DisplayFacts display)
    {
        var next = (wish ?? new()) with { Width = size?.Width, Height = size?.Height };
        return next.RefreshHz is { } hz && !Rates(display, next).Contains(hz) ? next with { RefreshHz = null } : next;
    }

    /// <summary>HDR goes round: as it is, on, off.</summary>
    public static GameWish WithNextHdr(GameWish? wish) => (wish ?? new()) with { Hdr = wish?.Hdr switch { null => true, true => false, false => null } };

    /// <summary>
    /// The entries this one could be the same game as: those of other stores whose title shares a word with it,
    /// the most alike first. A store has a game once, so entries that share a store with this one are left out.
    /// </summary>
    public static IReadOnlyList<HomeGame> SameAsCandidates(HomeGame game, IEnumerable<HomeGame> all, int most = 40)
    {
        var mine = game.Stores.ToHashSet(StringComparer.Ordinal);
        var words = Words(game.Title);
        return
        [
            .. all.Where(g => g.Id != game.Id && !g.Stores.Any(mine.Contains))
                .Select(g => (Game: g, Words: Words(g.Title)))
                .Select(g => (g.Game, Shared: g.Words.Count(words.Contains), Total: g.Words.Count))
                .Where(g => g.Shared > 0)
                // Most of both titles in common first: "Harbor" against "Harbor (2019)" before "Harbor Town Stories".
                .OrderByDescending(g => (double)g.Shared / Math.Max(1, Math.Max(g.Total, words.Count)))
                .ThenBy(g => LibraryView.Fold(g.Game.Title), StringComparer.Ordinal).ThenBy(g => g.Game.Id, StringComparer.Ordinal)
                .Take(most).Select(g => g.Game),
        ];
    }

    private static readonly HashSet<string> Small = new(StringComparer.Ordinal) { "the", "of", "and", "a", "an", "edition" };

    private static HashSet<string> Words(string title)
    {
        var words = new HashSet<string>(StringComparer.Ordinal);
        var word = new System.Text.StringBuilder();
        foreach (var c in LibraryView.Fold(title) + " ")
        {
            if (char.IsLetterOrDigit(c)) { word.Append(c); continue; }
            if (word.Length > 0 && !Small.Contains(word.ToString())) words.Add(word.ToString());
            word.Clear();
        }
        return words;
    }
}

/// <summary>Words for numbers and states that several screens show.</summary>
public static class Texts
{
    public static string StoreName(string id) => id switch
    {
        "steam" => "Steam",
        "gog" => "GOG",
        "epic" => "Epic Games",
        "xbox" => "Xbox",
        "ea" => "EA",
        "ubisoft" => "Ubisoft Connect",
        "battlenet" => "Battle.net",
        "manual" => "your own list",
        "sim" => "the simulator",
        "" => "its store",
        _ => id,
    };

    /// <summary>The store's name where it stands by itself, as a label.</summary>
    public static string StoreLabel(string id) => id switch
    {
        "sim" => "Simulator",
        "manual" => "Added by you",
        "" => "",
        _ => StoreName(id),
    };

    /// <summary>The store's own program on the PC, as it is named in a sentence.</summary>
    public static string ClientName(string id) => id switch
    {
        "gog" => "GOG Galaxy",
        "epic" => "the Epic Games Launcher",
        "xbox" => "the Xbox app",
        "ea" => "the EA app",
        _ => StoreName(id),
    };

    /// <summary>What to say after a store's program was asked to install or remove a game.</summary>
    public static string Asked(string store, bool install) => store switch
    {
        "steam" or "sim" => install ? $"{Capital(StoreName(store))} was asked to install it. It may ask you where to put it." : $"{Capital(StoreName(store))} was asked to remove it.",
        "epic" => $"The Epic Games Launcher shows your library. {(install ? "Install" : "Remove")} the game there.",
        _ => $"{Capital(ClientName(store))} shows the game. {(install ? "Install" : "Remove")} it there.",
    };

    public static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    /// <summary>The stores a game is in, as one line for its page.</summary>
    public static string Stores(HomeGame game)
    {
        var others = game.Stores.Skip(1).Select(StoreLabel).ToList();
        return others.Count == 0 ? StoreLabel(game.Store) : $"{StoreLabel(game.Store)}  ·  also in {string.Join(", ", others)}";
    }

    public static string Size(long bytes) => bytes switch
    {
        <= 0 => "",
        < 1L << 20 => "under 1 MB",
        < 1L << 30 => string.Create(CultureInfo.InvariantCulture, $"{bytes / (double)(1L << 20):0} MB"),
        _ => string.Create(CultureInfo.InvariantCulture, $"{bytes / (double)(1L << 30):0.#} GB"),
    };

    /// <summary>The size of a small file, such as a log.</summary>
    public static string FileSize(long bytes) => bytes switch
    {
        <= 0 => "empty",
        < 1024 => "under 1 KB",
        < 1L << 20 => string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024.0:0} KB"),
        _ => Size(bytes),
    };

    /// <summary>Why a store's account data is missing, in words that say what to do about it. Null when nothing is wrong.</summary>
    /// <param name="what">What is missing, such as "friends" or "achievements".</param>
    public static string? Problem(string? code, string store, string what) => code switch
    {
        null or "" => null,
        "notSignedIn" => store switch
        {
            "steam" => $"To see {what}, add your Steam Web API key under Settings, Stores and accounts.",
            "gog" => $"To see {what}, start GOG Galaxy on the desktop once and sign in.",
            "epic" => $"To see {what}, sign in to Legendary on the desktop once, with the command: legendary auth",
            _ => $"To see {what}, sign in to {StoreName(store)} under Settings, Stores and accounts.",
        },
        "keyRefused" => $"{StoreName(store)} no longer accepts the key. Enter it again under Settings, Stores and accounts.",
        "private" => $"{StoreName(store)} keeps this private for the account. Its profile's privacy settings decide that.",
        "offline" => $"No connection to {StoreName(store)} right now.",
        "busy" => $"{StoreName(store)} is not answering right now.",
        "dailyLimit" => $"Today's limit of questions to {StoreName(store)} is used up. It starts afresh tomorrow.",
        _ => $"{StoreName(store)} could not answer.",
    };

    /// <summary>Why a game was not started, by the Host's failure code.</summary>
    public static string LaunchRefused(string code) => code switch
    {
        "strict" => "Windows apps from the Xbox store can't run in strict mode.",
        _ => "The game could not be started.",
    };

    /// <summary>Why Steam did not take a key, by the Host's failure code.</summary>
    public static string SignInFailure(string code) => code switch
    {
        "keyRefused" => "Steam did not accept this key. It has 32 letters and digits.",
        "notSignedIn" => "No Steam account was found on this PC. Sign in to Steam once, then try again.",
        "private" => "Steam accepted the key, but the account's profile hides its games from it.",
        "notKept" => "Steam accepted the key, but this PC could not store it. It was not saved.",
        "offline" => "No connection to Steam. The key was not saved.",
        "busy" => "Steam is not answering right now. The key was not saved.",
        "dailyLimit" => "Today's limit of questions to Steam is used up. Try again tomorrow.",
        _ => "The key could not be checked. It was not saved.",
    };

    /// <summary>What a friend is doing, in one line.</summary>
    public static string Friend(string status, string? gameTitle, DateTimeOffset? lastSeen, DateTimeOffset now)
    {
        if (!string.IsNullOrWhiteSpace(gameTitle) && status != "offline") return $"Playing {gameTitle}";
        return status switch
        {
            "online" => "Online",
            "busy" => "Busy",
            "away" => "Away",
            "snooze" => "Away for a while",
            "lookingToTrade" => "Looking to trade",
            "lookingToPlay" => "Looking to play",
            _ => lastSeen is { } seen && seen > DateTimeOffset.UnixEpoch.AddYears(1) ? "Offline  ·  last seen " + HomeRow.Ago(now - seen) : "Offline",
        };
    }

    /// <summary>Friends in the order they matter: in a game first, then around, then away, and offline last. By name within each.</summary>
    public static int FriendRank(string status, string? gameTitle) => status switch
    {
        "offline" => 3,
        _ when !string.IsNullOrWhiteSpace(gameTitle) => 0,
        "online" or "lookingToPlay" or "lookingToTrade" => 1,
        _ => 2,
    };

    public static string Games(int count) => count switch { 0 => "No games", 1 => "1 game", _ => $"{count} games" };

    public static string Achievements(int unlocked, int total) => total == 0 ? "This game has no achievements." : $"{unlocked} of {total} unlocked";
}
