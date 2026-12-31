using System.Globalization;

namespace App.Ui.Logic;

public enum SettingKind { Choice, Action, Info }

/// <param name="Id">ui.* for the UI's own settings, host.* for the Host's flags, button.* for controller buttons, and names of actions.</param>
/// <param name="Value">The current value in words, at the right end of the row.</param>
/// <param name="About">What it does, for the text under the list.</param>
/// <param name="Next">For a choice: the raw value that pressing the row changes it to.</param>
public sealed record SettingItem(string Id, string Title, string Value, string About, SettingKind Kind, string? Next = null);

public sealed record SettingsGroup(string Id, string Title, IReadOnlyList<SettingItem> Items);

/// <param name="Problem">Why account data is missing, as the Host names it.</param>
/// <param name="Games">How many games of this store the library has.</param>
/// <param name="Features">What the store can do, as the Host names it.</param>
public sealed record StoreState(string Id, bool ClientInstalled, bool SignedIn, string? Problem, int Games = 0, IReadOnlyCollection<string>? Features = null)
{
    public bool Can(string feature) => Features?.Contains(feature) == true;
}

/// <summary>Everything the settings screen shows, gathered from the UI's own file, the Host and the stores.</summary>
/// <param name="Host">The Host's flags by name, with the values it takes. Null where the Host offers none.</param>
/// <param name="UpdateChoice">ask, on or off; null where this copy cannot update itself.</param>
/// <param name="Programs">The Host can list the Start menu's programs, to add one as a game.</param>
/// <param name="Pictures">How many of the user's own pictures were found for the background.</param>
/// <param name="Music">How many pieces of the user's own music were found.</param>
/// <param name="DataFolder">Where the folders for both are, to say so.</param>
public sealed record SettingsState(UiSettings Ui, IReadOnlyDictionary<string, (string Value, IReadOnlyList<string> Allowed)>? Host, IReadOnlyList<StoreState> Stores,
    string? UpdateChoice, string Version, string? UpdateAvailable, bool UpdateReady, bool CanExport, string Product, bool Programs = false, bool Interrupters = false,
    int Pictures = 0, int Music = 0, string DataFolder = "", bool HiddenGames = false);

/// <summary>The settings screen's content. Pure, so every row and every step through its values is tested.</summary>
public static class SettingsModel
{
    private static readonly float[] TextScales = [1f, 1.15f, 1.3f, 1.5f];
    private static readonly string[] Scales = ["auto", "1", "1.15", "1.3"];
    private static readonly float[] Volumes = [0f, 0.25f, 0.5f, 0.7f, 1f];
    private const string NextStart = " Holds from the next start.";

    public static IReadOnlyList<SettingsGroup> Build(SettingsState state)
    {
        var ui = state.Ui;
        var groups = new List<SettingsGroup>
        {
            new("display", "Display and sound",
            [
                Choice("ui.textScale", "Text size", TextName(ui.TextScale), "Makes all text larger, for a screen that is far away or eyes that like it bigger.",
                    Step(TextScales, ui.TextScale).ToString(CultureInfo.InvariantCulture)),
                Choice("ui.scale", "Size of everything", ui.Scale switch { "auto" => "Automatic", "1" => "Normal", "1.15" => "Large", "1.3" => "Handheld", var other => other },
                    "How large covers, lists and text are drawn together. Automatic picks the handheld size on small screens.", Step(Scales, ui.Scale)),
                Choice("ui.reducedMotion", "Reduced motion", OnOff(ui.ReducedMotion), "Movement becomes short fades. For anyone whom large motion on a big screen makes unwell.", Flip(ui.ReducedMotion)),
                Choice("ui.volume", "Sounds of the interface", ui.UiVolume <= 0 ? "Off" : $"{MathF.Round(ui.UiVolume * 100):0} %", "How loud this program's own sounds are. Games are not affected.",
                    Step(Volumes, ui.UiVolume).ToString(CultureInfo.InvariantCulture)),
                Choice("ui.haptics", "Vibration", OnOff(ui.Haptics), "A light tap in the controller when the focus moves, and a firmer one where it cannot.", Flip(ui.Haptics)),
            ]),
            new("look", "Look and atmosphere", Look(state)),
        };

        var buttons = ButtonMap.Parse(ui.Buttons);
        var controller = new List<SettingItem>();
        foreach (var (action, title) in ButtonMap.Actions)
            controller.Add(new("button." + action, title, ButtonMap.NameOf(buttons[action]), "Press to choose another controller button for this. A button that is already in use swaps places with it.", SettingKind.Action));
        controller.Add(new("buttons.reset", "Use the usual buttons again", "", "Puts every button back: A confirms, B goes back, the shoulder buttons change the section.", SettingKind.Action));
        Host(controller, state, "input.menuHoldMs", "Quick menu by holding Back and Start", HoldName, "How long both buttons are held before the quick menu opens over a running game.");
        Host(controller, state, "input.guideMenu", "Quick menu on the Guide button", OnOffName, "The button in the middle of the controller opens and closes the quick menu, also over a game. Windows' Game Bar and Steam may answer the same button; their own settings decide that.");
        Host(controller, state, "input.exitHoldMs", "Leave to the desktop by holding longer", HoldName, "Holding Back and Start this long ends the session from anywhere, even if this program has frozen. Ctrl+Alt+Backspace does the same from a keyboard.");
        Host(controller, state, "input.pointerAuto", "Controller as a mouse on launchers", OnOffName, "When a game's launcher or a dialog is in front, the left stick moves the pointer and A clicks.");
        Host(controller, state, "input.reportedPads", "Controllers that are not Xbox-style", OnOffName, "Lets controllers that Windows does not present as Xbox controllers hold Back and Start, too.");
        groups.Add(new("controller", "Controller", controller));

        var focus = new List<SettingItem>();
        Host(focus, state, "focus.guard", "Keep the game in front", OnOffName, "Windows that push themselves in front of a running game are sent behind it. Nothing is closed, and each one is listed in the quick menu.");
        Host(focus, state, "input.blockKeys", "Block the Windows key and Alt+Tab", OnOffName, "Stops the two keys that most often throw a game out of full screen, for as long as the session lasts.");
        Host(focus, state, "launch.surfaceWindows", "Bring launchers to the front", OnOffName, "A launcher or dialog that keeps waiting while a game starts is shown, so a start can never hang behind the splash.");
        if (state.Interrupters)
        {
            focus.Add(new("focus.interrupters", "Programs that may interrupt", "",
                $"Lists the overlays, chat programs and Windows features on this PC that draw over games or pop up during them, and says where each one is turned off. {state.Product} changes none of their settings and closes none of them; what still pops up during a game is sent behind it.",
                SettingKind.Action));
        }
        if (focus.Count > 0) groups.Add(new("focus", "Focus and interruptions", focus));

        var stores = new List<SettingItem>();
        if (state.Stores.FirstOrDefault(s => s.Id == "steam") is { } steam)
        {
            var status = !steam.ClientInstalled ? "Steam was not found on this PC" : steam.SignedIn ? steam.Problem is null ? "Connected" : "Connected, with a problem" : "Not connected";
            stores.Add(new("steam.status", "Steam account", status,
                steam.SignedIn ? Texts.Problem(steam.Problem, "steam", "your whole library") ?? "Games you own but have not installed, playtime, achievements and friends come from your Steam account."
                    : "Installed games work without this. With your own Steam Web API key, games you own but have not installed, achievements and friends show up as well.", SettingKind.Info));
            stores.Add(new("steam.key", steam.SignedIn ? "Enter another Steam Web API key" : "Enter your Steam Web API key", "",
                "The key is 32 letters and digits from steamcommunity.com/dev/apikey, made for your own account. It is kept encrypted on this PC, used only to ask Steam about your account, and never sent anywhere else. Copying it on the desktop first and choosing Paste on the keyboard saves typing.",
                SettingKind.Action));
            if (steam.SignedIn) stores.Add(new("steam.signOut", "Forget the key", "", "Removes the key from this PC. Installed games keep working.", SettingKind.Action));
        }
        Host(stores, state, "steam.startSilently", "Start Steam in the background", OnOffName, "Starts Steam without its window when a session begins, so that its games are ready.");
        Host(stores, state, "steam.artDownload", "Fetch missing covers", OnOffName, "Covers that Steam has not put on this PC, and your friends' pictures, are fetched from Steam's public image servers. Nothing about you is sent.");

        // The other stores need nothing entered here. Each row says what was found and what more there could be.
        var missing = new List<string>();
        foreach (var store in state.Stores.Where(s => s.Id is not ("steam" or "sim" or "manual")))
        {
            // The Xbox app is part of Windows, so only its games say whether it is in use.
            var here = store.Games > 0 || (store.ClientInstalled && store.Id != "xbox");
            if (!here) { missing.Add(Texts.StoreLabel(store.Id)); continue; }
            stores.Add(new("store." + store.Id, Texts.StoreLabel(store.Id), Texts.Games(store.Games), AboutStore(store), SettingKind.Info));
        }
        if (state.Stores.Any(s => s.Id == "gog" && (s.Games > 0 || s.ClientInstalled)))
            Host(stores, state, "gog.launch", "Start GOG games", v => v == "galaxy" ? "Through GOG Galaxy" : "Directly",
                "Directly starts the game's own program, with no launcher in between. Through GOG Galaxy keeps cloud saves and Galaxy's own playtime going.");
        if (state.Stores.Any(s => s.Id is "gog" or "epic" && s.Games > 0))
            Host(stores, state, "stores.artDownload", "Fetch covers for GOG and Epic games", OnOffName, "Covers are fetched from the addresses that GOG's and Epic's own files on this PC name. Nothing about you is sent.");
        if (missing.Count > 0)
            stores.Add(new("stores.missing", "Not found on this PC", string.Join(", ", missing), "Games of these stores show up by themselves once the store's program and a game are installed.", SettingKind.Info));
        if (state.Programs && state.Stores.FirstOrDefault(s => s.Can("userList")) is { } own)
        {
            stores.Add(new("programs.add", "Add a program from this PC", own.Games == 0 ? "" : Texts.Games(own.Games) + " added",
                $"Lists the programs in the Start menu. The one you choose becomes a game in the library and starts like any other. Emulators and the folders of their games are set up in the file manual.json in {state.Product}'s data folder.",
                SettingKind.Action));
        }
        if (state.HiddenGames)
        {
            stores.Add(new("hidden.pin", "PIN for hidden games", "",
                $"Chooses the PIN of 4 or 6 digits that the menu asks for under Hidden games, or another one. A game is hidden on its page, under Collections and settings; games hidden in Steam are hidden here too. A forgotten PIN is reset by deleting the file hidden-pin.json in {state.Product}'s data folder.",
                SettingKind.Action));
        }
        if (stores.Count > 0) groups.Add(new("stores", "Stores and accounts", stores));

        var performance = new List<SettingItem>();
        Host(performance, state, "perf.frameRate", "Frame rate in the quick menu", v => v == "off" ? "Off" : "On", $"Shows the running game's frames per second in the quick menu. This needs Intel's PresentMon, which {state.Product} does not bring along: put its program into the tools folder of {state.Product}'s data. Without it the row stays away.");
        Host(performance, state, "perf.processorLimit", "Processor limit in the quick menu", OnOffName, "For handhelds and laptops on battery. The quick menu gets a row that holds the processor to 90 down to 50 percent of its speed for the session, which saves power and heat and costs frames. It works through a copy of your power plan; your own plans are not changed, and the plan from before is back when you leave. Only outside safe mode.");
        if (performance.Count > 0) groups.Add(new("performance", "Performance", performance));

        var safety = new List<SettingItem>
        {
            new("safety.exit", "Always back to the desktop", "", "Ctrl+Alt+Backspace, or holding Back and Start, ends the session from anywhere. If the screen ever stays empty: Ctrl+Shift+Esc, Run new task, explorer.exe.", SettingKind.Info),
        };
        Host(safety, state, "session.safeMode", "Safe mode", OnOffName, $"In safe mode a session leaves Explorer and every system setting alone, and only shows {state.Product} over the desktop. Switched off, Explorer is closed for the session and put back when you leave.");
        Host(safety, state, "explorer.closeMethod", "Outside safe mode", v => v == "hide" ? "Only hide the taskbar" : "Close Explorer", "Closing Explorer keeps its windows and notifications out of the way. Hiding the taskbar changes less, and is the gentler choice if something misbehaves.");
        Host(safety, state, "session.strictDesktop", "Strict mode (experimental)", OnOffName, $"Runs the session on a separate Windows desktop, where no window from your normal desktop can appear at all. Steam is restarted there for the session. Windows apps from the Xbox store can't run in it, and some overlays and anti-cheat programs may not either. Only outside safe mode. If it can't start, the session runs the normal way.");
        groups.Add(new("safety", "Safety and recovery", safety));

        var about = new List<SettingItem>();
        if (state.UpdateChoice is { } choice)
        {
            about.Add(Choice("updates.auto", "Look for new versions", choice == "on" ? "On" : "Off",
                $"Asks github.com for a newer version each time {state.Product} starts and installs it after you leave. Nothing about you or this PC is sent.", choice == "on" ? "off" : "on"));
        }
        about.Add(new("about.version", "This version", state.Version, state.UpdateReady && state.UpdateAvailable is { } ready ? $"Version {ready} is ready and installs itself when you leave."
            : state.UpdateAvailable is { } found ? $"Version {found} was found and is being fetched." : "", SettingKind.Info));
        if (state.CanExport)
        {
            about.Add(new("diag.preview", "See what a diagnostics file contains", "", "Lists every part of the file and its size, before anything is written. Names of users and all keys are removed from it.", SettingKind.Action));
            about.Add(new("diag.write", "Write a diagnostics file", "", "Puts one zip file with logs, settings and facts about this PC into the data folder. It stays on this PC until you send it to someone yourself.", SettingKind.Action));
        }
        about.Add(new("setup.again", "Show the first-time setup again", "", "Walks through the introduction once more.", SettingKind.Action));
        groups.Add(new("about", "Updates and diagnostics", about));
        return groups;
    }

    private static readonly float[] AmbienceVolumes = [0.2f, 0.4f, 0.6f, 0.8f, 1f];

    /// <summary>The rows that give the home screen its mood. All of them act at once, so each can be tried by pressing through it.</summary>
    private static List<SettingItem> Look(SettingsState state)
    {
        var ui = state.Ui;
        // A choice whose files are gone still shows under its own name, and the next press leaves it.
        bool Backdrop(string id) => id != Atmosphere.Pictures || state.Pictures > 0;
        bool Ambience(string id) => id != Atmosphere.Music || state.Music > 0;
        var pictures = Path.Combine(state.DataFolder, MediaFiles.PictureFolder);
        var music = Path.Combine(state.DataFolder, MediaFiles.MusicFolder);
        var silent = ui.Ambience == Atmosphere.Off;
        return
        [
            Choice("ui.backdrop", "Background", Atmosphere.Label(Atmosphere.Backdrops, ui.Backdrop)
                    + (ui.Backdrop == Atmosphere.Pictures && state.Pictures == 0 ? " (none found)" : ""),
                "What moves behind the home screen. With reduced motion it stands still.", Atmosphere.Next(Atmosphere.Backdrops, ui.Backdrop, Backdrop)),
            Choice("ui.colors", "Colors", Atmosphere.Label(Atmosphere.Colors, ui.Colors),
                "The background can take its colors from the cover of the game in focus, or keep one set of colors everywhere.", Atmosphere.Next(Atmosphere.Colors, ui.Colors)),
            Choice("ui.backdropLevel", "Background strength", Atmosphere.Label(Atmosphere.Levels, ui.BackdropLevel),
                "Calm keeps the background nearly dark. Vivid lets its colors and movement carry the screen.", Atmosphere.Next(Atmosphere.Levels, ui.BackdropLevel)),
            new("media.pictures", "Your own pictures", state.Pictures == 0 ? "None found" : state.Pictures == 1 ? "1 picture" : $"{state.Pictures} pictures",
                $"Pictures (PNG, JPEG or WebP) in the folder {pictures} can be the background. Several take turns, a minute each. Once there are some, Background offers them.",
                SettingKind.Info),
            Choice("ui.ambience", "Ambient sound", Atmosphere.Label(Atmosphere.Ambiences, ui.Ambience)
                    + (ui.Ambience == Atmosphere.Music && state.Music == 0 ? " (none found)" : ""),
                "A quiet sound at home and in the menus. It fades away when a game starts and is silent for as long as one runs.", Atmosphere.Next(Atmosphere.Ambiences, ui.Ambience, Ambience)),
            Choice("ui.ambienceVolume", "Ambient volume", silent ? "Off" : $"{MathF.Round(ui.AmbienceVolume * 100):0} %",
                "How loud the ambient sound is, apart from the sounds of the interface.", Step(AmbienceVolumes, ui.AmbienceVolume).ToString(CultureInfo.InvariantCulture)),
            new("media.music", "Your own music", state.Music == 0 ? "None found" : state.Music == 1 ? "1 piece" : $"{state.Music} pieces",
                $"Music (OGG, MP3 or WAV) in the folder {music} can be the ambient sound, one piece after another in an order of chance. Once there is some, Ambient sound offers it.",
                SettingKind.Info),
            Choice("ui.soundSet", "Sound style", Atmosphere.Label(Atmosphere.SoundSets, ui.SoundSet),
                "How the interface's own sounds are made: soft tones, struck glass, or the square waves of an old sound chip.", Atmosphere.Next(Atmosphere.SoundSets, ui.SoundSet)),
        ];
    }

    private static string AboutStore(StoreState store) => store.Id switch
    {
        "gog" => "Installed GOG games are found by themselves and start without GOG Galaxy. "
            + (!store.ClientInstalled ? "With GOG Galaxy installed and signed in, games you own but have not installed show up as well."
                : Texts.Problem(store.Problem, "gog", "games you own but have not installed") ?? "Games you own but have not installed, and the time played, are read from GOG Galaxy on this PC."),
        "epic" => "Installed Epic games are found by themselves and start through the Epic Games Launcher. "
            + (!store.Can("ownedGames") ? "With the free program Legendary installed and signed in, games you own but have not installed show up as well."
                : Texts.Problem(store.Problem, "epic", "games you own but have not installed") ?? "Games you own but have not installed are listed by Legendary."),
        "xbox" => "Games installed with the Xbox app, Game Pass included. They need the Windows shell, so Explorer keeps running while one of them plays, with the taskbar hidden.",
        "ea" => "Installed EA games are found by themselves. Each starts with its own program and hands over to the EA app, which has to be signed in.",
        "ubisoft" => "Installed Ubisoft games are found by themselves and start through Ubisoft Connect, which has to be signed in.",
        "battlenet" => "Installed Blizzard games are found by themselves and start through Battle.net, which has to be signed in.",
        _ => "Installed games of this store are found by themselves.",
    };

    /// <summary>The UI's own settings after a row was pressed. Null for rows that are not the UI's.</summary>
    public static UiSettings? Apply(UiSettings ui, SettingItem item) => item.Id switch
    {
        "ui.textScale" when float.TryParse(item.Next, NumberStyles.Float, CultureInfo.InvariantCulture, out var scale) => ui with { TextScale = scale },
        "ui.scale" when item.Next is not null => ui with { Scale = item.Next },
        "ui.reducedMotion" => ui with { ReducedMotion = item.Next == "on" },
        "ui.volume" when float.TryParse(item.Next, NumberStyles.Float, CultureInfo.InvariantCulture, out var volume) => ui with { UiVolume = volume },
        "ui.haptics" => ui with { Haptics = item.Next == "on" },
        "ui.backdrop" when item.Next is not null => ui with { Backdrop = item.Next },
        "ui.colors" when item.Next is not null => ui with { Colors = item.Next },
        "ui.backdropLevel" when item.Next is not null => ui with { BackdropLevel = item.Next },
        "ui.ambience" when item.Next is not null => ui with { Ambience = item.Next },
        // Choosing a volume is asking to hear it.
        "ui.ambienceVolume" when float.TryParse(item.Next, NumberStyles.Float, CultureInfo.InvariantCulture, out var ambience) =>
            ui with { AmbienceVolume = ambience, Ambience = ui.Ambience == Atmosphere.Off ? "drift" : ui.Ambience },
        "ui.soundSet" when item.Next is not null => ui with { SoundSet = item.Next },
        "buttons.reset" => ui with { Buttons = "" },
        _ => null,
    };

    /// <summary>The Host flag a row changes, and the value it gets. Null for rows that are not the Host's.</summary>
    public static (string Name, string Value)? HostChange(SettingItem item) =>
        item.Id.StartsWith("host.", StringComparison.Ordinal) && item is { Kind: SettingKind.Choice, Next: not null } ? (item.Id["host.".Length..], item.Next) : null;

    private static void Host(List<SettingItem> items, SettingsState state, string flag, string title, Func<string, string> name, string about)
    {
        if (state.Host is null || !state.Host.TryGetValue(flag, out var setting) || setting.Allowed.Count == 0) return;
        var at = setting.Allowed.ToList().IndexOf(setting.Value);
        items.Add(Choice("host." + flag, title, name(setting.Value), about + NextStart, setting.Allowed[(at + 1) % setting.Allowed.Count]));
    }

    private static SettingItem Choice(string id, string title, string value, string about, string next) => new(id, title, value, about, SettingKind.Choice, next);

    private static string OnOff(bool on) => on ? "On" : "Off";
    private static string Flip(bool on) => on ? "off" : "on";
    private static string OnOffName(string value) => value == "on" ? "On" : "Off";

    private static string HoldName(string milliseconds) =>
        !int.TryParse(milliseconds, out var ms) || ms <= 0 ? "Off" : string.Create(CultureInfo.InvariantCulture, $"{ms / 1000.0:0.#} s");

    private static string TextName(float scale) => scale switch { < 1.05f => "Normal", < 1.2f => "Large", < 1.4f => "Larger", _ => "Largest" };

    private static float Step(float[] steps, float current)
    {
        // The step after the one nearest to the current value, so that a value from the file that is none of them still moves on sensibly.
        var nearest = 0;
        for (var i = 1; i < steps.Length; i++) if (MathF.Abs(steps[i] - current) < MathF.Abs(steps[nearest] - current)) nearest = i;
        return steps[(nearest + 1) % steps.Length];
    }

    private static string Step(string[] steps, string current) => steps[(Math.Max(0, Array.IndexOf(steps, current)) + 1) % steps.Length];
}
