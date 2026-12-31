using System.Text.RegularExpressions;

namespace App.Core.Focus;

public enum InterrupterKind { Overlay, Chat, Sync, Windows }

/// <summary>
/// A program that is known to draw over games or to pop up during them, and where its own switch for that is.
/// </summary>
/// <param name="Process">Matches the names of its processes, without ".exe", whatever the case.</param>
/// <param name="Does">What it does during a game, in one sentence.</param>
/// <param name="TurnOff">Where the user turns that off, in the program's own words as far as they are known.</param>
/// <param name="SettingsUri">A documented ms-settings address that opens the place, for what is part of Windows. Nothing else is ever opened.</param>
/// <param name="PartOfWindows">Listed on every PC, running or not.</param>
public sealed record Interrupter(string Id, string Name, InterrupterKind Kind, string Process, string Does, string TurnOff,
    string? SettingsUri = null, bool PartOfWindows = false);

/// <summary>
/// The offer to turn off overlays and updaters. This program changes no other program's settings and ends no other
/// program: their settings are theirs and undocumented, and ending a chat program in a call or an updater at work
/// does harm. What it can do is say which of them are running on this PC and where each one's switch is, and open
/// that place where Windows documents an address for it. Whatever still pops up, the focus guard sends behind.
/// </summary>
public static class Interrupters
{
    public static IReadOnlyList<Interrupter> Known { get; } =
    [
        new("windows-notifications", "Windows notifications", InterrupterKind.Windows, "^$",
            "Banners from any program slide in over a game unless Windows holds them back.",
            "Windows Settings, System, Notifications: under \"Turn on do not disturb automatically\", tick \"When playing a game\" and \"When using an app in full-screen mode\".",
            "ms-settings:notifications", PartOfWindows: true),
        new("game-bar", "Xbox Game Bar", InterrupterKind.Windows, "^gamebar",
            "Opens over the game with Windows+G, and with the Xbox button of a controller.",
            "Windows Settings, Gaming, Game Bar: switch off opening Game Bar with the controller's button.",
            "ms-settings:gaming-gamebar", PartOfWindows: true),
        new("discord", "Discord", InterrupterKind.Overlay, "^discord",
            "Draws its overlay inside games and shows its own notifications over them.",
            "In Discord's settings, under Game Overlay, switch the in-game overlay off. Its notifications are under Notifications."),
        new("nvidia", "NVIDIA overlay", InterrupterKind.Overlay, "^nvidia (app|overlay|share)$|^nvcontainer$",
            "Draws its overlay inside games (Alt+Z) and announces recordings and driver updates.",
            "In the NVIDIA app: Settings, NVIDIA Overlay. In GeForce Experience: Settings, General, In-game overlay."),
        new("amd", "AMD Software overlay", InterrupterKind.Overlay, "^radeonsoftware$",
            "Draws its overlay inside games (Alt+R) and announces updates.",
            "In AMD Software: the gear, Preferences, In-Game Overlay."),
        new("rtss", "RivaTuner Statistics Server and MSI Afterburner", InterrupterKind.Overlay, "^rtss$|^msiafterburner$",
            "Draws its numbers inside games by running its own code in them, which some anti-cheat programs refuse.",
            "Close both from their icons next to the clock before a session, or switch \"Show On-Screen Display\" off in RivaTuner."),
        new("onedrive", "OneDrive", InterrupterKind.Sync, "^onedrive$",
            "Shows notices about syncing, storage and memories.",
            "Click its cloud icon next to the clock, the gear, \"Pause syncing\"; its notices are under Settings, Notifications."),
        new("chat", "Teams and Slack", InterrupterKind.Chat, "^(ms-)?teams$|^slack$",
            "Show calls and messages over whatever is on screen.",
            "Set your status to \"Do not disturb\" in the program, or let Windows hold all notifications back while you play (the first entry in this list)."),
    ];

    public static Interrupter? Find(string id) => Known.FirstOrDefault(k => k.Id == id);

    /// <summary>What is worth telling the user about on this PC: what is part of Windows, and what is running now.</summary>
    public static IReadOnlyList<(Interrupter Program, bool Running)> On(IEnumerable<string> processNames)
    {
        var names = processNames.Select(n => n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? n[..^4] : n).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var found = new List<(Interrupter, bool)>();
        foreach (var known in Known)
        {
            var running = names.Any(n => Regex.IsMatch(n, known.Process, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100)));
            if (running || known.PartOfWindows) found.Add((known, running));
        }
        return found;
    }
}
