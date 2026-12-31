using System.Text.Json;
using System.Text.Json.Nodes;

namespace App.Core.Config;

public sealed record FlagDefinition(string Name, string Default, string Description, params string[] Allowed);

/// <summary>
/// Every risky or uncertain behavior is switchable here without rebuilding.
/// Values are strings in config.json under "flags"; invalid values fall back to the default.
/// </summary>
public sealed class FeatureFlags
{
    public static readonly FlagDefinition ExitDetection = new("focus.exitDetection", "auto",
        "How a game's end is detected. auto combines processes and Steam's RunningAppID.", "auto", "process", "steam");
    public static readonly FlagDefinition ExitGraceMs = new("focus.exitGraceMs", "2000",
        "Wait after the last game process ends, because some games restart themselves.");
    public static readonly FlagDefinition SteamStaleMs = new("focus.steamStaleMs", "10000",
        "Stop trusting RunningAppID this long after the last matching process ended.");
    public static readonly FlagDefinition LaunchTimeoutMs = new("launch.timeoutMs", "45000",
        "Time without a game window before the user is offered choices.");
    public static readonly FlagDefinition RefocusLimit = new("focus.refocusLimit", "4",
        "Refocus attempts per window inside the refocus period before giving up and asking the user.");
    public static readonly FlagDefinition RefocusPeriodMs = new("focus.refocusPeriodMs", "5000",
        "Rolling period for focus.refocusLimit.");
    public static readonly FlagDefinition TakeMethods = new("focus.takeMethods", "direct,uiaccess,input,attach",
        "Ordered list of ways to take focus. Remove an entry to disable it.");
    public static readonly FlagDefinition GuardEnabled = new("focus.guard", "on",
        "Correct focus steals during a session.", "on", "off");
    public static readonly FlagDefinition BlockKeys = new("input.blockKeys", "on",
        "Block the Windows key and Alt+Tab during a session.", "on", "off");
    public static readonly FlagDefinition AdoptFullscreen = new("focus.adoptFullscreen", "on",
        "While a game starts or runs, treat a fullscreen window of a newly started program that no rule knows as the game.", "on", "off");
    public static readonly FlagDefinition FocusPollMs = new("focus.pollMs", "500",
        "How often the foreground window is re-checked while a game runs, in case an event was missed. 0 turns this off.");
    public static readonly FlagDefinition PadCombo = new("input.combo", "back+start",
        "Controller buttons that open the quick menu when held, and exit to the desktop when held longer.");
    public static readonly FlagDefinition MenuHoldMs = new("input.menuHoldMs", "600",
        "How long the combination is held before the quick menu opens. 0 turns this off.");
    public static readonly FlagDefinition GuideMenu = new("input.guideMenu", "on",
        "A controller's Guide button (the one in the middle) opens and closes the quick menu over a game, where the button reaches this program.", "on", "off");
    public static readonly FlagDefinition ExitHoldMs = new("input.exitHoldMs", "3000",
        "How long the combination is held before the session exits to the desktop. 0 turns this off.");
    public static readonly FlagDefinition ExitShortcut = new("input.exitShortcut", "ctrl+alt+backspace",
        "Keyboard shortcut that exits to the desktop from anywhere.");
    public static readonly FlagDefinition ExplorerClose = new("explorer.closeMethod", "auto",
        "auto tries Restart Manager, then taskkill. hide only hides the taskbar.", "auto", "restart-manager", "taskkill", "hide");

    public static readonly FlagDefinition ExplorerRecloseLimit = new("explorer.recloseLimit", "3",
        "How often Explorer is closed again when it returns during a session. After that only the taskbar is hidden.");
    public static readonly FlagDefinition HeartbeatTimeoutMs = new("watchdog.heartbeatTimeoutMs", "20000",
        "The Watchdog restores the desktop when the Host is silent for this long. 0 turns this off.");
    public static readonly FlagDefinition SafeMode = new("session.safeMode", "off",
        "Never close Explorer or change system settings. Same as starting with --safe-mode.", "on", "off");

    public static readonly FlagDefinition StrictDesktop = new("session.strictDesktop", "off",
        "Experimental. Runs the session on a Windows desktop of its own, where windows from the normal desktop can't appear. " +
        "Packaged apps and some overlays and anti-cheat programs don't work there.", "on", "off");

    public static readonly FlagDefinition SurfaceWindows = new("launch.surfaceWindows", "on",
        "While a game starts, bring a launcher or dialog to the front when it keeps waiting, so a launch can't get stuck behind the splash.", "on", "off");
    public static readonly FlagDefinition SurfaceAfterMs = new("launch.surfaceAfterMs", "3000",
        "How long such a window may wait behind the splash before it is brought to the front. Short-lived status windows are gone by then. 0 lets every window through at once.");
    public static readonly FlagDefinition PointerCombo = new("input.pointerCombo", "back+rightthumb",
        "Controller buttons that switch the controller-as-mouse mode on and off.");
    public static readonly FlagDefinition PointerMove = new("input.pointerMove", "cursor",
        "How the controller moves the pointer: 'cursor' sets its position, 'relative' sends mouse movement.", "cursor", "relative");
    public static readonly FlagDefinition PointerAuto = new("input.pointerAuto", "on",
        "Switch the controller-as-mouse mode on by itself while a launcher or dialog is in front.", "on", "off");

    public static readonly FlagDefinition UpdateCheck = new("update.check", "ask",
        "Look for a newer version when the program starts. 'ask' means the user has not chosen yet, and nothing is looked up.", "ask", "on", "off");

    public static readonly FlagDefinition UpdateSource = new("update.source", "",
        "Where new versions come from: the address of a GitHub repository, or a folder. Empty means the place this build was made for.");

    public static readonly FlagDefinition ReportedPads = new("input.reportedPads", "on",
        "on: controllers that are not XInput devices count for the held combination and the pointer, as the UI reports them. off: only XInput controllers do.", "on", "off");
    public static readonly FlagDefinition SteamLinkMethod = new("steam.linkMethod", "auto",
        "How steam:// addresses reach Steam: 'exe' starts steam.exe with the address, 'shell' asks Windows for the program registered for steam://, 'auto' tries exe, then shell.", "auto", "exe", "shell");
    public static readonly FlagDefinition SteamStartSilently = new("steam.startSilently", "on",
        "Start the Steam client without its window when a session begins and Steam is installed but not running.", "on", "off");
    public static readonly FlagDefinition SteamHiddenApps = new("steam.hiddenApps", "228980",
        "App ids that are installed through Steam but are not games, such as shared redistributables. Comma-separated.");
    public static readonly FlagDefinition SteamRespectHidden = new("steam.respectHidden", "on",
        "on: games hidden in the Steam client are hidden here too, and listed under Hidden games. off: Steam's hidden mark is not read.", "on", "off");
    public static readonly FlagDefinition StoresOff = new("stores.off", "",
        "Stores to leave out entirely, comma-separated: steam, gog, epic, manual, xbox, ea, ubisoft, battlenet.");
    public static readonly FlagDefinition StoreArtDownload = new("stores.artDownload", "on",
        "Fetch cover pictures for GOG and Epic games from the addresses those stores' own files name.", "on", "off");
    public static readonly FlagDefinition GogLaunch = new("gog.launch", "direct",
        "How an installed GOG game starts: 'direct' starts the game's own program, 'galaxy' asks GOG Galaxy to start it (for cloud saves and playtime in Galaxy).", "direct", "galaxy");
    public static readonly FlagDefinition EpicLegendaryPath = new("epic.legendaryPath", "",
        "The full path of legendary.exe, if it is not found by itself. Legendary lists the Epic games an account owns.");
    public static readonly FlagDefinition XboxFind = new("xbox.find", "auto",
        "How installed Xbox app games are found: 'registry' reads Windows' list of the user's packages, 'folders' looks into the XboxGames folder of each drive, 'auto' does both.", "auto", "registry", "folders");
    public static readonly FlagDefinition PlaytimeCount = new("playtime.count", "auto",
        "Whether this program measures how long a game ran: 'auto' does for every store except Steam, which counts by itself; 'all' also for Steam; 'off' never.", "auto", "all", "off");
    public static readonly FlagDefinition FrameRate = new("perf.frameRate", "auto",
        "Show the running game's frame rate in the quick menu, measured by PresentMon from outside the game: 'auto' does when PresentMon is found, 'off' never.", "auto", "off");
    public static readonly FlagDefinition PresentMonPath = new("perf.presentMonPath", "",
        "The full path of PresentMon's console program (PresentMon-2.x-x64.exe), if it is not in this program's own tools folder.");
    public static readonly FlagDefinition PresentMonOutput = new("perf.presentMonOutput", "stdout",
        "How PresentMon's lines are read: 'stdout' from what it writes to its output, 'file' from a file it writes into this program's cache folder.",
        "stdout", "file");
    public static readonly FlagDefinition ProcessorLimit = new("perf.processorLimit", "off",
        "Offer a processor limit in the quick menu, for handhelds and laptops on battery: the session runs on a copy of the power plan whose 'maximum processor state' is lowered, down to 50 %. The plan from before is back when the session ends.",
        "on", "off");
    public static readonly FlagDefinition QuickBrightness = new("quick.brightness", "auto",
        "How the quick menu sets the screen's brightness: 'auto' asks a built-in panel through WMI and, without one, the monitor over DDC/CI; 'wmi' or 'ddc' use only that; 'off' hides the row.",
        "auto", "wmi", "ddc", "off");
    public static readonly FlagDefinition QuickRadios = new("quick.radios", "on",
        "Offer Wi-Fi and Bluetooth switches in the quick menu.", "on", "off");
    public static readonly FlagDefinition SteamArtDownload = new("steam.artDownload", "on",
        "Fetch cover and background pictures from Steam's public image servers when Steam's own files don't have them, and friends' pictures.", "on", "off");
    public static readonly FlagDefinition SteamCallsPerDay = new("steam.callsPerDay", "10000",
        "Upper limit of Steam Web API calls per day with the user's key. Steam's terms allow 100,000.");

    public static IReadOnlyList<FlagDefinition> All { get; } =
        [ExitDetection, ExitGraceMs, SteamStaleMs, LaunchTimeoutMs, RefocusLimit, RefocusPeriodMs,
         TakeMethods, GuardEnabled, BlockKeys, ExplorerClose, ExplorerRecloseLimit, HeartbeatTimeoutMs, SafeMode, StrictDesktop,
         AdoptFullscreen, FocusPollMs, PadCombo, MenuHoldMs, GuideMenu, ExitHoldMs, ExitShortcut,
         SurfaceWindows, SurfaceAfterMs, PointerCombo, PointerAuto, PointerMove, ReportedPads, UpdateCheck, UpdateSource,
         SteamLinkMethod, SteamStartSilently, SteamHiddenApps, SteamRespectHidden, SteamArtDownload, SteamCallsPerDay,
         StoresOff, StoreArtDownload, GogLaunch, EpicLegendaryPath, XboxFind, PlaytimeCount, QuickBrightness, QuickRadios, FrameRate, PresentMonPath, PresentMonOutput, ProcessorLimit];

    private readonly Dictionary<string, string> _values;

    public FeatureFlags(IReadOnlyDictionary<string, string>? values = null) =>
        _values = values is null ? [] : new(values, StringComparer.OrdinalIgnoreCase);

    public string Get(FlagDefinition flag)
    {
        if (!_values.TryGetValue(flag.Name, out var value)) return flag.Default;
        return flag.Allowed.Length > 0 && !flag.Allowed.Contains(value) ? flag.Default : value;
    }

    public bool IsOn(FlagDefinition flag) => Get(flag) == "on";

    /// <summary>True when config.json names the flag with a valid value, whatever that value is.</summary>
    public bool IsSet(FlagDefinition flag) =>
        _values.TryGetValue(flag.Name, out var value) && (flag.Allowed.Length == 0 || flag.Allowed.Contains(value));

    public int GetInt(FlagDefinition flag) =>
        int.TryParse(Get(flag), out var parsed) && parsed >= 0 ? parsed : int.Parse(flag.Default);

    public TimeSpan GetMs(FlagDefinition flag) => TimeSpan.FromMilliseconds(GetInt(flag));

    public string[] GetList(FlagDefinition flag) =>
        Get(flag).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>
    /// Writes one flag into config.json and leaves everything else in the file as it is, except comments, which
    /// JSON does not keep. A damaged file is replaced, because it was being ignored anyway.
    /// </summary>
    public static void Save(string path, FlagDefinition flag, string value)
    {
        if (flag.Allowed.Length > 0 && !flag.Allowed.Contains(value)) throw new ArgumentException($"'{value}' is not a value of {flag.Name}", nameof(value));
        JsonObject root;
        try
        {
            var options = new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
            root = File.Exists(path) && JsonNode.Parse(File.ReadAllText(path), documentOptions: options) is JsonObject existing ? existing : [];
        }
        catch (JsonException) { root = []; }
        if (root["flags"] is not JsonObject flags) root["flags"] = flags = [];
        foreach (var other in flags.Where(f => f.Key.Equals(flag.Name, StringComparison.OrdinalIgnoreCase)).Select(f => f.Key).ToList()) flags.Remove(other);
        flags[flag.Name] = value;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        // Written beside the file and moved over it, so a crash can't leave half a file.
        var temporary = path + ".new";
        File.WriteAllText(temporary, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temporary, path, overwrite: true);
    }

    /// <summary>Reads flags from config.json. A missing or damaged file yields defaults, never an exception.</summary>
    public static FeatureFlags Load(string path, Action<string>? warn = null)
    {
        try
        {
            if (!File.Exists(path)) return new();
            var options = new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
            var flags = (JsonNode.Parse(File.ReadAllText(path), documentOptions: options) as JsonObject)?["flags"] as JsonObject;
            var values = new Dictionary<string, string>();
            foreach (var (name, node) in flags ?? [])
            {
                if (!All.Any(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                    warn?.Invoke($"Unknown flag '{name}' ignored");
                else if (node is JsonValue)
                    values[name] = node.ToString();
            }
            return new(values);
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            warn?.Invoke($"Config could not be read, using defaults: {e.Message}");
            return new();
        }
    }
}
