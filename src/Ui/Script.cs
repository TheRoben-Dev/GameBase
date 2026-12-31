using App.Protocol;
using App.Ui.Logic;
using Godot;

namespace App.Ui;

/// <summary>
/// Drives the UI by itself and saves pictures along the way: `--script tour --shots FOLDER`. This is how the UI is
/// checked without a person at the controls, on any system that can open a window.
/// </summary>
public sealed class Script
{
    private readonly Main _main;
    private readonly string? _shots;
    private readonly Queue<(Func<bool> When, Action Do)> _steps = new();
    private double _wait;
    private int _direction, _vertical;
    private bool _accept, _cancel, _menu, _x, _y;
    private int _section, _page;
    private string? _typed;
    private readonly bool _fast;
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(285);

    private readonly string _name;

    public Script(Main main, string name, string? shots)
    {
        (_main, _shots, _name) = (main, shots, name);
        _fast = Engine.GetFramesPerSecond() >= 0 && OS.GetCmdlineArgs().Contains("--fixed-fps");
        if (_fast) RenderingServer.RenderLoopEnabled = false;
        if (shots is not null) Directory.CreateDirectory(shots);
        switch (name)
        {
            case "tour": Tour(); break;
            case "launcher": Launcher(); break;
            case "scroll": Scroll(); break;
            case "idle": Idle(); break;
            case "updates": Updates(); break;
            case "empty": Empty(); break;
            case "preview": Preview(); break;
            case "pad": Pad(); break;
            case "screens": Screens(); break;
            case "setup": Setup(); break;
            case "perf": Perf(); break;
            case "stores": Stores(); break;
            case "typing": Typing(); break;
            case "look": Look(); break;
            case "hidden": HiddenGames(); break;
            default: GD.PrintErr($"Unknown script '{name}'. Known: tour, launcher, scroll, idle, updates, empty, preview, pad, screens, setup, stores, typing, look, hidden, perf."); break;
        }
    }

    private void When(Func<bool> condition, Action action) => _steps.Enqueue((condition, action));
    private void Pause(double seconds) => _steps.Enqueue((() => true, () => _wait = seconds));
    private void Do(Action action) => _steps.Enqueue((() => true, action));

    // A machine without a graphics card draws every frame in software, which takes far longer than the frame
    // should last. So nothing is drawn while the script waits, and drawing is switched on for a few frames before
    // each picture. This needs --fixed-fps 60, which makes every frame one sixtieth of a second of UI time whether
    // it was drawn or not. Remove it if the UI ever gets effects that only advance on drawn frames.
    private void Shot(string name)
    {
        Do(() => RenderingServer.RenderLoopEnabled = true);
        Pause(4 / 60.0);
        Do(() =>
        {
            if (_shots is not null) _main.SaveShot(Path.Combine(_shots, name + ".png"));
            GD.Print($"shot {name}: stage {_main.Stage}, {_main.Stats}");
            RenderingServer.RenderLoopEnabled = !_fast;
        });
    }

    // ----- a run with real button presses -----

    private bool _real, _relayed;
    private const int PadDevice = 7;

    /// <summary>A press and release as the engine gets them from a controller, so the whole path from button to action is used.</summary>
    private void Press(JoyButton button, string then, Func<bool> expected)
    {
        Do(() => Input.ParseInputEvent(new InputEventJoypadButton { Device = PadDevice, ButtonIndex = button, Pressed = true }));
        Pause(0.1);
        Do(() => Input.ParseInputEvent(new InputEventJoypadButton { Device = PadDevice, ButtonIndex = button, Pressed = false }));
        Expect($"{button} {then}", expected);
    }

    /// <summary>Waits a few seconds of UI time for what should follow, and ends the run as failed if it does not.</summary>
    /// <param name="realSeconds">Wait this long by the wall clock instead. The Host counts real time, while a scripted run's frames can pass faster.</param>
    private void Expect(string what, Func<bool> expected, double realSeconds = 0)
    {
        var left = 0.0;
        var until = TimeSpan.Zero;
        Do(() => (left, until) = (8, _clock.Elapsed + TimeSpan.FromSeconds(realSeconds)));
        When(() => expected() || (realSeconds > 0 ? _clock.Elapsed > until : (left -= 1 / 60.0) < 0), () =>
        {
            if (expected()) { GD.Print($"{_name}: {what}: yes"); return; }
            GD.PrintErr($"{_name}: {what}: NO, in stage {_main.Stage}");
            _steps.Clear();
            _main.GiveUp();
        });
    }

    /// <summary>
    /// Goes through the home row, a launch, the quick menu and the way out using only controller buttons, sent the
    /// way the engine receives them from a real controller.
    /// </summary>
    private void Pad()
    {
        _real = true;
        When(HomeReady, () => { });
        Pause(1.0);
        var first = "";
        Do(() => first = _main.Shelf.Focused?.Id ?? "");
        Press(JoyButton.DpadRight, "moves along the row", () => _main.Shelf.Focused?.Id is { } id && id != first);
        Expect("the hints name controller buttons", () => _main.LastWasPad);
        Press(JoyButton.B, "asks about leaving", () => _main.ConfirmingLeave);
        Shot("01-leave-question-by-B");
        Press(JoyButton.B, "stays", () => !_main.ConfirmingLeave && _main.Stage == Stage.Home);
        // Steam, while it runs, turns controller buttons into keys as well and sends them to whatever is in front.
        // Seen on a real PC with version 1.0.0: Select arrived as the Tab key too, and Tab opens the menu here.
        Pause(0.5);
        Echoed(JoyButton.Back, Key.Tab, keyFirst: true);
        Never("Back with its echo as the Tab key opens nothing", () => _main.HomeMenuOpen || _main.ConfirmingLeave, 0.8);
        Echoed(JoyButton.Start, Key.Escape, keyFirst: false);
        Expect("Start opens the menu", () => _main.HomeMenuOpen);
        Never("and its echo as the Escape key does not close it again", () => !_main.HomeMenuOpen, 0.8);
        Expect("the hints still name controller buttons", () => _main.LastWasPad);
        Press(JoyButton.B, "closes the menu", () => !_main.HomeMenuOpen);
        Never("and asks nothing about leaving", () => _main.ConfirmingLeave, 0.6);
        Press(JoyButton.Guide, "the Guide button opens the menu from home", () => _main.HomeMenuOpen);
        // Let go for a moment, as a thumb does: a release and a press in one frame are no new press.
        Pause(0.3);
        Press(JoyButton.Guide, "and closes it", () => !_main.HomeMenuOpen);
        Pause(0.5);
        // A key that a person pressed is still a key.
        KeyTap(Key.Tab);
        Expect("the Tab key alone opens the menu", () => _main.HomeMenuOpen);
        Pause(0.3);
        KeyTap(Key.Escape);
        Expect("the Escape key alone closes it", () => !_main.HomeMenuOpen);
        Pause(0.5);
        Press(JoyButton.A, "starts the game", () => _main.Stage is Stage.Launching or Stage.InGame);
        When(() => _main.Stage == Stage.InGame, () => { });
        Pause(1.0);
        Press(JoyButton.Start, "opens the quick menu", () => _main.Stage == Stage.QuickMenu);
        Pause(0.6);
        Shot("02-quick-menu-by-Start");
        Press(JoyButton.B, "closes the quick menu", () => _main.Stage == Stage.InGame);
        Pause(0.4);
        // Held Back+Start is the Host's business: this program only passes on what the controller does. Here the
        // Start press opens the quick menu at once, as before. Only the Host's answer to the hold can close it again.
        Do(() =>
        {
            if (_main.Pads is not { } pads) { GD.Print("pad: this host takes no controller reports, so the held combination is not tried"); return; }
            (pads.Pretend, _relayed) = (PadDevice, true);
            foreach (var button in new[] { JoyButton.Back, JoyButton.Start })
                Input.ParseInputEvent(new InputEventJoypadButton { Device = PadDevice, ButtonIndex = button, Pressed = true });
        });
        Expect("Start opens the quick menu while Back is held too", () => !_relayed || _main.Stage == Stage.QuickMenu);
        Expect("held Back+Start reaches the Host, which closes the quick menu again", () => !_relayed || _main.Stage == Stage.InGame, realSeconds: 2.5);
        Do(() =>
        {
            foreach (var button in new[] { JoyButton.Back, JoyButton.Start })
                Input.ParseInputEvent(new InputEventJoypadButton { Device = PadDevice, ButtonIndex = button, Pressed = false });
        });
        Pause(0.6);
        // Over a game the Guide button is the Host's: it hears of it through the controller reports.
        void Guide(string then, Func<bool> expected)
        {
            Do(() => Input.ParseInputEvent(new InputEventJoypadButton { Device = PadDevice, ButtonIndex = JoyButton.Guide, Pressed = true }));
            Pause(0.1);
            Do(() => Input.ParseInputEvent(new InputEventJoypadButton { Device = PadDevice, ButtonIndex = JoyButton.Guide, Pressed = false }));
            Expect(then, () => !_relayed || expected(), realSeconds: 3);
            Pause(0.6);
        }
        Guide("the Guide button reaches the Host, which opens the quick menu over the game", () => _main.Stage == Stage.QuickMenu);
        Guide("and closes it again", () => _main.Stage == Stage.InGame);
        Press(JoyButton.Start, "opens the quick menu again", () => _main.Stage == Stage.QuickMenu);
        Pause(0.6);
        Press(JoyButton.DpadRight, "moves along the quick menu's bar", () => _main.Quick.FocusedTile?.Id != "game");
        Press(JoyButton.DpadLeft, "and back to the game's tile", () => _main.Quick.FocusedTile?.Id == "game");
        Press(JoyButton.A, "opens the tile's panel", () => _main.Quick.Page == "game" && _main.Quick.Focused?.Id == "back");
        Press(JoyButton.B, "B closes the panel, not the menu", () => _main.Quick.OnBar && _main.Stage == Stage.QuickMenu);
        Press(JoyButton.DpadUp, "up opens it too", () => _main.Quick.Page == "game");
        Press(JoyButton.DpadDown, "moves in the panel", () => _main.Quick.Focused?.Id == "close");
        Press(JoyButton.A, "closes the game", () => _main.Stage == Stage.Home);
        Pause(1.5);
        Press(JoyButton.B, "asks about leaving", () => _main.ConfirmingLeave);
        Do(() =>
        {
            GD.Print("pad: all buttons did their job");
            // For a caller that cannot read what this program prints.
            if (_shots is not null) File.WriteAllText(Path.Combine(_shots, "pad-passed.txt"), "all buttons did their job\n");
        });
        Press(JoyButton.A, "leaves", () => true);
    }

    /// <summary>A controller button and the key another program made of it, down together and up together.</summary>
    private void Echoed(JoyButton button, Key key, bool keyFirst)
    {
        void Both(bool pressed)
        {
            var events = new InputEvent[] { new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = pressed }, new InputEventJoypadButton { Device = PadDevice, ButtonIndex = button, Pressed = pressed } };
            foreach (var e in keyFirst ? events : events.Reverse()) Input.ParseInputEvent(e);
        }
        Do(() => Both(true));
        Pause(0.1);
        Do(() => Both(false));
    }

    private void KeyTap(Key key)
    {
        Do(() => Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true }));
        Pause(0.1);
        Do(() => Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = false }));
    }

    /// <summary>Watches for a while that something does not happen, and ends the run as failed if it does.</summary>
    private void Never(string what, Func<bool> happened, double seconds)
    {
        var (left, seen) = (0.0, false);
        Do(() => (left, seen) = (seconds, false));
        When(() => (seen |= happened()) || (left -= 1 / 60.0) < 0, () =>
        {
            if (!seen) { GD.Print($"{_name}: {what}: yes"); return; }
            GD.PrintErr($"{_name}: {what}: NO, in stage {_main.Stage}");
            _steps.Clear();
            _main.GiveUp();
        });
    }

    private void Tap(Action press, double then = 0.35)
    {
        Do(press);
        Pause(then);
    }

    private void Hold(Action press, Action release, double seconds, double then = 0.5)
    {
        Do(press);
        Pause(seconds);
        Do(release);
        Pause(then);
    }

    /// <summary>
    /// Walks through every section against the simulator: a game's page and its achievements, the library with
    /// its filters, sorting, letters and search, an installation, friends and downloads. Each step is checked.
    /// </summary>
    private void Screens()
    {
        var pages = _main.Pages;
        When(HomeReady, () => { });
        Pause(1.2);
        Tap(() => _y = true, 0.9);
        Expect("Y opens the focused game's page", () => pages.GameOpen && pages.Game.GameId == _main.Shelf.Focused?.Id);
        Shot("01-game-page-from-home");
        Expect("an installed game can be started and removed", () => pages.Game.Offered.Select(a => a.Id).SequenceEqual(new[] { GameActions.Start, GameActions.Achievements, GameActions.Options, GameActions.Remove }));
        Tap(() => _vertical = 1, 0.05);
        Tap(() => _vertical = 0, 0.2);
        Tap(() => _accept = true);
        Expect("the achievements arrive", () => pages.Game.InAchievements && pages.Game.AchievementCount >= 0);
        Pause(0.6);
        Shot("02-achievements");
        Tap(() => _cancel = true);
        Expect("back leaves the achievements first", () => pages.GameOpen && !pages.Game.InAchievements);

        // Collections and the game's own settings: a favorite, a collection with a name of its own, and the shell.
        Tap(() => _vertical = 1, 0.05);
        Tap(() => _vertical = 0, 0.2);
        Tap(() => _accept = true, 0.5);
        Expect("collections and settings open, with Favorites offered", () => pages.Game.InOptions && pages.Game.FocusedOption?.Id == "c:Favorites");
        Tap(() => _accept = true, 0.3);
        Expect("the game becomes a favorite, as the Host stores it", () => pages.Game.Options.FirstOrDefault()?.Value == "In it", realSeconds: 5);
        Tap(() => _vertical = 1, 0.05);
        Tap(() => _vertical = 0, 0.2);
        Expect("a new collection can be made", () => pages.Game.FocusedOption?.Id == GameOptions.New);
        Tap(() => _accept = true, 0.6);
        Expect("its name is written on the keyboard", () => pages.Typing);
        Tap(() => _typed = "Co-op nights", 0.3);
        Tap(() => _menu = true, 0.6);
        Expect("the game is in the new collection", () => !pages.Typing && pages.Game.Options.Any(o => o is { Id: "c:Co-op nights", Value: "In it" }), realSeconds: 5);
        Do(() => _vertical = 1);
        When(() => pages.Game.FocusedOption?.Id == GameOptions.KeepShell, () => _vertical = 0);
        Pause(0.3);
        Tap(() => _accept = true, 0.3);
        Expect("the game's own setting is stored", () => pages.Game.FocusedOption is { Id: GameOptions.KeepShell, Value: "On" }, realSeconds: 5);
        Pause(0.3);
        Shot("02b-collections-and-settings");
        Expect("the display can be set for this game alone", () => pages.Game.Options.Any(o => o is { Id: GameOptions.Resolution, Value: GameOptions.AsItIs }), realSeconds: 5);
        Tap(() => _vertical = 1, 0.05);
        Tap(() => _vertical = 0, 0.2);
        Expect("the next row is its resolution", () => pages.Game.FocusedOption?.Id == GameOptions.Resolution);
        Tap(() => _accept = true, 0.4);
        Expect("which opens the sizes this display lists, largest first", () => pages.Game.InPicking && pages.Game.Picks is [GameOptions.AsItIs, "3840 × 2160", "2560 × 1440", ..]);
        Tap(() => _vertical = 1, 0.05);
        Tap(() => _vertical = 0, 0.2);
        Tap(() => _vertical = 1, 0.05);
        Tap(() => _vertical = 0, 0.3);
        Shot("02c-resolution-for-this-game");
        Tap(() => _accept = true, 0.3);
        Expect("the size is stored, and the list is back on the row it was opened from",
            () => pages.Game.InOptions && pages.Game.FocusedOption is { Id: GameOptions.Resolution, Value: "2560 × 1440" }, realSeconds: 5);
        Tap(() => _vertical = 1, 0.05);
        Tap(() => _vertical = 0, 0.2);
        Tap(() => _accept = true, 0.4);
        Expect("the rates are those of that size", () => pages.Game.InPicking && pages.Game.Picks is [GameOptions.AsItIs, "144 Hz", "120 Hz", "60 Hz"]);
        Tap(() => _cancel = true, 0.4);
        Expect("back leaves the rate as it is", () => pages.Game.InOptions && pages.Game.FocusedOption is { Id: GameOptions.Refresh, Value: GameOptions.AsItIs });
        Tap(() => _cancel = true, 0.5);
        Expect("back returns to the game's actions", () => pages.GameOpen && !pages.Game.InOptions && pages.Game.Offered.Any(a => a.Id == GameActions.Options && a.Label.Contains("Favorite")));
        Tap(() => _cancel = true, 0.9);
        Expect("and then the page", () => pages.AtHome);

        Tap(() => _section = 1, 0.15);
        Shot("03-to-the-library-midway");
        Pause(1.0);
        Expect("the next section is the library, with every game", () => pages.Section == Section.Library && pages.Library.Count == 246);
        Expect("the collections are filters there", () => pages.Library.Filters.Count(f => f is { Id: "c:Favorites" or "c:Co-op nights", Count: 1 }) == 2);
        Shot("04-library");
        Hold(() => _vertical = 1, () => _vertical = 0, 1.2, 0.7);
        Shot("05-library-further-down");
        var before = "";
        Do(() => before = pages.Library.Focused?.Title ?? "");
        Tap(() => _page = 1, 0.25);
        Expect("the trigger jumps to the next letter", () => pages.Library.Focused is { } g && before.Length > 0 && LibraryView.Letter(g.Title) != LibraryView.Letter(before));
        Shot("06-letter-jump");
        Tap(() => _x = true, 0.7);
        Shot("07-sorted-by-last-played");
        Tap(() => _x = true);
        Tap(() => _x = true);
        Tap(() => _y = true, 0.5);
        Expect("Y opens the keyboard", () => pages.Typing);
        Tap(() => _typed = "iron", 0.4);
        Shot("08-keyboard");
        Tap(() => _menu = true, 0.8);
        Expect("the search shows only matching games", () => !pages.Typing && pages.Library.Search == "iron" && pages.Library.Count is > 0 and < 40);
        Shot("09-search-result");
        Tap(() => _cancel = true, 0.5);
        Expect("back clears the search", () => pages.Library.Search == "" && pages.Library.Count == 246 && pages.Section == Section.Library);

        // Up to the filters, across to the games that are not installed, and into the first of them.
        Do(() => _vertical = -1);
        When(() => pages.Library.OnFilters, () => _vertical = 0);
        Pause(0.3);
        Tap(() => _direction = 1, 0.05);
        Tap(() => _direction = 0, 0.3);
        Tap(() => _direction = 1, 0.05);
        Tap(() => _direction = 0, 0.6);
        Expect("the filter shows what is not installed", () => pages.Library.Filter == LibraryView.NotInstalled && pages.Library.Count is > 0 and < 240);
        Shot("10-not-installed");
        Tap(() => _vertical = 1, 0.05);
        Tap(() => _vertical = 0, 0.3);
        var wanted = "";
        Do(() => wanted = pages.Library.Focused?.Id ?? "");
        Tap(() => _accept = true, 0.9);
        Expect("a game that is not installed offers to install", () => pages.GameOpen && pages.Game.Offered.FirstOrDefault()?.Id == GameActions.Install);
        Shot("11-game-page-not-installed");
        Tap(() => _accept = true);
        Expect("installing begins, as the store reports it", () => pages.Game.Offered.All(a => a.Id != GameActions.Install), realSeconds: 12);
        Pause(0.5);
        Shot("12-installing");
        Tap(() => _cancel = true, 0.9);

        Tap(() => _section = 1, 1.0);
        Expect("friends come next", () => pages.Section == Section.Friends && pages.Screen(Section.Friends) is FriendsScreen { Answered: true, Rows: 10 });
        Shot("13-friends");
        Expect("the friend at the top plays a game of this library", () => pages.Screen(Section.Friends) is FriendsScreen { FocusRow: 0, FocusedGame: not null });
        Tap(() => _y = true, 0.9);
        Expect("that game's page opens from the friend", () => pages.GameOpen && pages.Game.GameId == ((FriendsScreen)pages.Screen(Section.Friends)!).FocusedGame);
        Tap(() => _cancel = true, 0.9);
        Expect("and closes back to the friends", () => !pages.GameOpen && pages.Section == Section.Friends);
        Tap(() => _section = 1, 1.0);
        Expect("downloads show the game that is installing", () => pages.Section == Section.Downloads && pages.Screen(Section.Downloads) is DownloadsScreen { Rows: 1 });
        Shot("14-downloads");
        Tap(() => _accept = true, 0.9);
        Expect("a download opens its game's page", () => pages.GameOpen && pages.Game.GameId == wanted);
        Tap(() => _cancel = true, 0.6);

        // Settings: the UI's own act at once, the Host's are stored by the Host, and a controller button gets another job.
        var settings = pages.Settings;
        void Down(int times) { for (var i = 0; i < times; i++) { Tap(() => _vertical = 1, 0.05); Tap(() => _vertical = 0, 0.2); } }
        void Group(int index)
        {
            Tap(() => _cancel = true, 0.4);
            Down(index);
            Tap(() => _accept = true, 0.5);
        }
        string Value(string id) => settings.Shown.SelectMany(g => g.Items).FirstOrDefault(i => i.Id == id)?.Value ?? "";
        Tap(() => _section = 1, 1.0);
        Expect("settings come last", () => pages.Section == Section.Settings && settings.Shown.Count >= 4);
        Expect("the Host's settings arrive", () => Value("host.focus.guard") == "On");
        Shot("15-settings");
        Tap(() => _accept = true, 0.5);
        Expect("a group opens", () => settings.InItems && settings.Focused?.Id == "ui.textScale");
        Tap(() => _accept = true, 0.6);
        Expect("the text grows at once", () => _main.UiSettingsNow.TextScale > 1.1f && Styles.TextScale > 1.1f);
        Shot("16-settings-larger-text");
        for (var i = 0; i < 3; i++) Tap(() => _accept = true, 0.3);
        Expect("and comes back to normal after the last size", () => _main.UiSettingsNow.TextScale == 1f);
        Expect("the settings file is written", () => File.Exists(_main.SettingsFile) && UiSettings.Load(_main.SettingsFile) == _main.UiSettingsNow);

        // Look and atmosphere: every row acts at once, so pressing through one is trying each choice.
        Group(1);
        Expect("the look of the home screen comes second", () => settings.Focused?.Id == "ui.backdrop" && settings.Focused.Value == "Soft light");
        Tap(() => _accept = true, 0.6);
        Expect("another background shows at once", () => _main.UiSettingsNow.Backdrop == "aurora" && _main.Backdrop.Style == 1);
        Shot("16a-settings-look");
        for (var i = 0; i < 5; i++) Tap(() => _accept = true, 0.3);
        Expect("without pictures of one's own the round ends at the soft light again", () => _main.UiSettingsNow.Backdrop == "glow" && _main.Backdrop.Style == 0);
        Down(4);
        Expect("the ambient sound has its row", () => settings.Focused?.Id == "ui.ambience" && settings.Focused.Value == "Drift");
        Tap(() => _accept = true, 0.3);
        Expect("and steps to the next sound", () => _main.UiSettingsNow.Ambience == "deep");
        for (var i = 0; i < 4; i++) Tap(() => _accept = true, 0.3);
        Expect("without music of one's own the round goes through Off and comes back", () => _main.UiSettingsNow.Ambience == "drift");
        Down(3);
        Expect("the style of the sounds comes last", () => settings.Focused?.Id == "ui.soundSet");
        Tap(() => _accept = true, 0.4);
        Expect("the sounds are made anew in the other style", () => _main.SoundSet == "glass");
        for (var i = 0; i < 2; i++) Tap(() => _accept = true, 0.3);
        Expect("and the soft ones come back", () => _main.SoundSet == "soft" && UiSettings.Load(_main.SettingsFile) == _main.UiSettingsNow);

        Group(1);
        Expect("the controller's buttons are listed", () => settings.Focused?.Id == "button.accept" && settings.Focused.Value == "A");
        Tap(() => _accept = true, 0.5);
        Expect("the next button pressed is taken as the choice", () => settings.Capturing);
        Shot("17-settings-choosing-a-button");
        Do(() => settings.Captured((int)JoyButton.DpadUp));
        Expect("a direction is refused", () => settings.Capturing && _main.Toasted.Length > 0);
        Do(() => settings.Captured((int)JoyButton.B));
        Expect("B now confirms and A goes back", () => !settings.Capturing && Value("button.accept") == "B" && Value("button.cancel") == "A"
            && new Controls.Names(true) is { A: "B", B: "A" });
        Down(7);
        Tap(() => _accept = true, 0.5);
        Expect("the usual buttons come back", () => _main.UiSettingsNow.Buttons == "" && Value("button.accept") == "A");

        Group(1);
        Expect("the focus group is open", () => settings.Focused?.Id == "host.focus.guard");
        Tap(() => _accept = true, 0.3);
        Expect("the Host stores a changed setting", () => Value("host.focus.guard") == "Off", realSeconds: 5);
        Shot("18-settings-focus");
        Tap(() => _accept = true, 0.3);
        Expect("and stores it again when it is changed back", () => Value("host.focus.guard") == "On", realSeconds: 5);
        Do(() => _vertical = 1);
        When(() => settings.Focused?.Id == "focus.interrupters", () => _vertical = 0);
        Pause(0.3);
        Tap(() => _accept = true, 0.5);
        Expect("the programs that may interrupt are listed: what is part of Windows, and what runs now", () => settings.Interrupters is { Count: 3 } list
            && list.Any(i => i is { Id: "discord", Running: true, CanOpen: false }) && settings.FocusedInterrupter is { Id: "windows-notifications", CanOpen: true }, realSeconds: 8);
        Shot("18b-settings-interrupters");
        Tap(() => _accept = true, 0.5);
        Expect("its place in Windows' settings opens in front, and the controller is its mouse", () => _main.Toasted.Contains("settings are opening") && _main.Session?.Notices.Contains("pointer") == true, realSeconds: 8);
        Do(() => _main.Link.Send(new SimControl(null, "menu")));
        Expect("the menu button comes back to this screen", () => _main.Session?.Notices.Contains("pointer") != true, realSeconds: 8);
        Pause(0.5);
        Tap(() => _cancel = true, 0.4);
        Expect("back returns to the rows", () => settings.Interrupters is null && settings.InItems);

        // The last group: what a diagnostics file would contain, and the first-time setup once more.
        Tap(() => _cancel = true, 0.4);
        Do(() => _vertical = 1);
        Pause(1.6);
        Tap(() => _vertical = 0, 0.3);
        Tap(() => _accept = true, 0.5);
        Do(() => _vertical = 1);
        When(() => settings.Focused?.Id == "diag.preview" || settings.Focused?.Id == "setup.again", () => _vertical = 0);
        Pause(0.3);
        Expect("the diagnostics row is reached", () => settings.Focused?.Id == "diag.preview");
        Tap(() => _accept = true, 0.3);
        Expect("the parts of a diagnostics file are listed", () => settings.Previewing > 0, realSeconds: 8);
        Pause(0.4);
        Shot("19-settings-diagnostics");
        Tap(() => _cancel = true, 0.5);
        Expect("back returns to the rows", () => settings.Previewing == 0 && settings.InItems);
        Do(() => _vertical = 1);
        When(() => settings.Focused?.Id == "setup.again", () => _vertical = 0);
        Pause(0.3);
        Tap(() => _accept = true, 0.8);
        Expect("the setup can be seen again", () => pages.SetupOpen && pages.Setup.Current?.Id == "welcome");
        Shot("20-setup-again");
        Tap(() => _cancel = true, 0.3);
        Expect("back does not leave the setup", () => pages.SetupOpen);
        for (var i = 0; i < 6; i++)
            Do(() => { if (pages.SetupOpen) { _accept = true; _wait = 0.5; } });
        Expect("its last step closes it and is remembered", () => !pages.SetupOpen && _main.SetupRemembered && !UiSettings.Load(_main.SettingsFile).SetupDone);
        Tap(() => _cancel = true, 0.4);
        Tap(() => _cancel = true, 1.0);
        Expect("back leads home", () => pages.AtHome);
        Shot("21-home-again");

        // The menu from the home screen: a bar of tiles, each with its panel.
        var quick = _main.Quick;
        string Row(string id) => quick.Items.FirstOrDefault(i => i.Id == id)?.Value ?? "none";
        string Tile(string id) => quick.Tiles.FirstOrDefault(t => t.Id == id)?.Value ?? "none";
        void Along(string id)
        {
            Do(() => _direction = quick.Tiles.ToList().FindIndex(t => t.Id == id) < quick.Tile ? -1 : 1);
            When(() => quick.FocusedTile?.Id == id, () => _direction = 0);
            Pause(0.3);
        }
        Tap(() => _menu = true, 0.8);
        Expect("the menu opens from home on its bar and knows the volume", () => _main.HomeMenuOpen && quick.OnBar && Tile("sound") == "60 %" && quick.FocusedTile?.Id == "sound", realSeconds: 5);
        Expect("it has no game tile without a game, and one for the hidden games", () => quick.Tiles.All(t => t.Id is not ("game" or "windows")) && quick.Tiles.Any(t => t.Id == "hidden") && Tile("network") == "Connected");
        Expect("this PC's screen, radios and power plans are offered", () => Tile("screen") == "60 %" && quick.Tiles.Any(t => t is { Id: "network", Opens: true }) && Tile("performance") == "Balanced", realSeconds: 5);
        Shot("22-menu-from-home");
        Tap(() => _accept = true, 0.5);
        Expect("the sound tile opens its panel", () => quick.Page == "sound" && quick.Focused?.Id == "volume");
        Tap(() => _direction = 1, 0.05);
        Tap(() => _direction = 0, 0.4);
        Expect("right makes it louder, and the Host confirms it", () => Row("volume") == "65 %" && _main.SystemNow?.Volume is > 0.64 and < 0.66, realSeconds: 5);
        Shot("22a-menu-sound");
        Tap(() => _direction = -1, 0.05);
        Tap(() => _direction = 0, 0.4);
        Expect("left makes it quieter again", () => Row("volume") == "60 %", realSeconds: 5);
        Tap(() => _cancel = true, 0.4);
        Expect("back closes the panel and the menu stays, on the same tile", () => quick.OnBar && quick.FocusedTile?.Id == "sound" && _main.HomeMenuOpen);
        Along("screen");
        Tap(() => _vertical = -1, 0.05);
        Tap(() => _vertical = 0, 0.4);
        Expect("up opens a tile's panel too", () => quick.Page == "screen" && quick.Focused?.Id == "brightness");
        Tap(() => _direction = 1, 0.05);
        Tap(() => _direction = 0, 0.4);
        Expect("right makes the screen brighter, and the Host confirms it", () => Row("brightness") == "70 %" && _main.SystemNow?.Brightness is > 0.69 and < 0.71, realSeconds: 5);
        Tap(() => _cancel = true, 0.4);
        Along("network");
        Tap(() => _accept = true, 0.5);
        Expect("the network tile opens the radios", () => quick.Page == "network" && quick.Items.Select(i => i.Id).SequenceEqual(["wifi", "bluetooth", "online"]) && Row("wifi") == "On");
        Tap(() => _accept = true, 0.5);
        Expect("Wi-Fi goes off at once, and the PC is offline", () => Row("wifi") == "Off" && _main.SystemNow?.Wifi == false, realSeconds: 5);
        Tap(() => _accept = true, 0.5);
        Expect("and on again", () => Row("wifi") == "On" && _main.SystemNow?.Wifi == true, realSeconds: 5);
        Down(1);
        Tap(() => _accept = true, 0.5);
        Expect("Bluetooth asks before it goes off, with no in front", () => quick.Page == "bluetoothOff" && quick.Focused?.Id == "no" && quick.Note is not null);
        Shot("22b-menu-bluetooth-question");
        Tap(() => _accept = true, 0.4);
        Expect("no leaves it on", () => quick.Page == "network" && quick.Focused?.Id == "bluetooth" && Row("bluetooth") == "On" && _main.SystemNow?.Bluetooth == true);
        Tap(() => _cancel = true, 0.4);
        Expect("back goes to the bar, on the tile it came from", () => quick.OnBar && quick.FocusedTile?.Id == "network");
        Along("performance");
        Tap(() => _accept = true, 0.5);
        Expect("the processor limit is a row of the performance panel, and off", () => quick.Page == "performance" && quick.Focused?.Id == "limit" && Row("limit") == "Off");
        Tap(() => _direction = -1, 0.05);
        Tap(() => _direction = 0, 0.4);
        Tap(() => _direction = -1, 0.05);
        Tap(() => _direction = 0, 0.4);
        Expect("left twice limits the processor to 80 %, the Host confirms it, and the plan is still named as the user's", () => Row("limit") == "80 %" && _main.SystemNow?.ProcessorLimit == 80 && Row("plans") == "Balanced", realSeconds: 5);
        Shot("22d-menu-processor-limit");
        Tap(() => _direction = 1, 0.05);
        Tap(() => _direction = 0, 0.4);
        Tap(() => _direction = 1, 0.05);
        Tap(() => _direction = 0, 0.4);
        Expect("right twice takes the limit away", () => Row("limit") == "Off" && _main.SystemNow?.ProcessorLimit == 100, realSeconds: 5);
        Down(1);
        Tap(() => _accept = true, 0.5);
        Expect("the power plans open on the one in use", () => quick.Page == "plans" && quick.Focused is { Label: "Balanced", Value: "In use" } && quick.Items.Count == 3);
        Down(1);
        Tap(() => _accept = true, 0.5);
        Expect("another plan is taken by the Host", () => quick.Items.Any(i => i is { Label: "High performance", Value: "In use" }), realSeconds: 5);
        Shot("22c-menu-power-plans");
        Tap(() => _cancel = true, 0.4);
        Expect("and the panel names it", () => quick.Page == "performance" && Row("plans") == "High performance");
        Tap(() => _cancel = true, 0.4);
        Expect("as does the tile", () => quick.OnBar && Tile("performance") == "High performance");
        Along("power");
        Expect("the way to the desktop is a tile of its own, next to power", () => quick.Tiles[quick.Tile - 1] is { Id: "leave", Acts: true });
        Tap(() => _accept = true, 0.5);
        Expect("power opens its panel", () => quick.Page == "power" && quick.Items.Select(i => i.Id).SequenceEqual(["sleep", "restart", "shutDown"]));
        Down(2);
        Tap(() => _accept = true, 0.5);
        Expect("shutting down asks first, with no in front", () => quick.Page == "shutDown" && quick.Focused?.Id == "no" && quick.Question is not null);
        Shot("23-menu-shut-down-question");
        Tap(() => _accept = true, 0.4);
        Expect("no goes back to the power panel", () => quick.Page == "power" && quick.Focused?.Id == "shutDown");
        Tap(() => _cancel = true, 0.4);
        Expect("back goes to the bar", () => quick.OnBar && quick.FocusedTile?.Id == "power" && _main.HomeMenuOpen);
        Tap(() => _cancel = true, 0.6);
        Expect("and then closes the menu", () => !_main.HomeMenuOpen && pages.AtHome);
        Do(() =>
        {
            GD.Print("screens: every step did its job");
            if (_shots is not null) File.WriteAllText(Path.Combine(_shots, "screens-passed.txt"), "every step did its job\n");
        });
        Tap(() => _cancel = true, 0.6);
        Do(() => _accept = true);
    }

    /// <summary>
    /// One game in several stores against the simulator: the store picker, taking a match apart and joining it
    /// again, a program from the Start menu as a game, and what Settings says about each store. Each step is checked.
    /// </summary>
    private void Stores()
    {
        var pages = _main.Pages;
        var game = pages.Game;
        var settings = pages.Settings;
        int Entries() => _main.Context.Games.Count;
        void Down(int times) { for (var i = 0; i < times; i++) { Tap(() => _vertical = 1, 0.05); Tap(() => _vertical = 0, 0.2); } }
        void ToAction(string id)
        {
            Do(() => _vertical = game.Offered.TakeWhile(a => a.Id != id).Count() > game.Focus ? 1 : 0);
            When(() => game.Focus < game.Offered.Count && game.Offered[game.Focus].Id == id, () => _vertical = 0);
            Pause(0.3);
        }
        void ToOption(string id)
        {
            Do(() => _vertical = 1);
            When(() => game.FocusedOption?.Id == id, () => _vertical = 0);
            Pause(0.3);
        }

        When(HomeReady, () => { });
        Pause(1.0);
        Do(() => pages.OpenSection(Section.Library));
        Pause(1.0);
        Expect("the library has one entry per game, whatever stores have it", () => pages.Library.Count == 246 && Entries() == 246);
        var shared = "";
        Do(() => shared = _main.Context.Games.FirstOrDefault(g => g.Is("sim:5002"))?.Id ?? "");
        Do(() => pages.OpenGame(shared));
        Pause(0.9);
        Expect("a game that three stores have shows the installed copy of the best known store", () => pages.GameOpen && game.GameId == "gog:7001"
            && game.Offered.Select(a => a.Id).SequenceEqual(new[] { GameActions.Start, GameActions.Copies, GameActions.Options }));
        Shot("01-game-in-three-stores");
        ToAction(GameActions.Copies);
        Tap(() => _accept = true, 0.5);
        Expect("the store picker lists every copy", () => game.InCopies && GameActions.CopyRows(_main.Context.Game("gog:7001")!).Count == 3);
        Shot("02-store-picker");
        Down(2);
        Tap(() => _accept = true, 0.4);
        Expect("the chosen copy is the one shown, as the Host stores it", () => !game.InCopies && game.GameId == "sim:5002" && game.Offered.Any(a => a.Id == GameActions.Achievements), realSeconds: 5);
        Pause(0.5);
        Shot("03-other-copy-shown");

        // A wrong match is taken apart, and joined again by hand.
        ToAction(GameActions.Options);
        Tap(() => _accept = true, 0.5);
        Expect("corrections are among the game's settings", () => game.InOptions && game.Options.Select(o => o.Id).TakeLast(2).SequenceEqual(new[] { GameOptions.Separate, GameOptions.SameAs }));
        ToOption(GameOptions.Separate);
        Shot("04-corrections");
        Tap(() => _accept = true, 0.4);
        Expect("the copy becomes a game of its own", () => !game.InOptions && game.GameId == "sim:5002" && game.Offered.All(a => a.Id != GameActions.Copies) && Entries() == 247, realSeconds: 5);
        ToAction(GameActions.Options);
        Tap(() => _accept = true, 0.5);
        ToOption(GameOptions.SameAs);
        Tap(() => _accept = true, 0.5);
        Expect("the entry with the same name in the other stores is offered first", () => game.InMatching && game.Candidates.FirstOrDefault()?.Is("gog:7001") == true);
        Shot("05-same-game-as");
        Tap(() => _accept = true, 0.4);
        Expect("the two are one entry again", () => !game.InMatching && game.Offered.Any(a => a.Id == GameActions.Copies) && Entries() == 246, realSeconds: 5);
        Tap(() => _cancel = true, 0.9);

        // A game of the Xbox app keeps the shell by itself, and says so.
        Do(() => pages.OpenGame("xbox:7201"));
        Pause(0.9);
        Expect("a store that only starts what is installed offers no more than that", () => pages.GameOpen && game.Offered.Select(a => a.Id).SequenceEqual(new[] { GameActions.Start, GameActions.Options }));
        Tap(() => _vertical = 1, 0.05);
        Tap(() => _vertical = 0, 0.2);
        Tap(() => _accept = true, 0.5);
        Expect("an Xbox game keeps the shell without being told to", () => game.Options.Any(o => o is { Id: GameOptions.KeepShell, Value: "On" }));
        Shot("06-xbox-keeps-the-shell");
        Tap(() => _cancel = true, 0.4);
        Tap(() => _cancel = true, 0.9);

        // What the user added themselves can be taken off the list again.
        Do(() => pages.OpenGame("manual:8001"));
        Pause(0.9);
        Expect("a program the user added can be started and taken off the list", () => pages.GameOpen && game.Offered.Select(a => a.Id).SequenceEqual(new[] { GameActions.Start, GameActions.Options, GameActions.Forget }));
        ToAction(GameActions.Forget);
        Tap(() => _accept = true, 0.5);
        Expect("taking it off asks first, with keeping it in front", () => game.Forgetting && game.Focus == 0);
        Shot("07-take-off-my-list");
        Down(1);
        Tap(() => _accept = true, 0.4);
        Expect("it leaves the library and the page closes", () => !pages.GameOpen && Entries() == 245, realSeconds: 12);

        // Settings: a row for every store that was found, and the Start menu's programs to add one.
        Do(() => pages.OpenSection(Section.Settings));
        Pause(1.0);
        Do(() => _vertical = 1);
        When(() => settings.Shown.Count > 0 && settings.Shown[Math.Min(settings.GroupFocus, settings.Shown.Count - 1)].Id == "stores", () => _vertical = 0);
        Pause(0.3);
        Tap(() => _accept = true, 0.5);
        Expect("every store with games has a row", () => settings.InItems && new[] { "store.gog", "store.epic", "store.xbox", "store.battlenet", "programs.add" }
            .All(id => settings.Shown.SelectMany(g => g.Items).Any(i => i.Id == id)));
        Shot("08-settings-stores");
        Do(() => _vertical = 1);
        When(() => settings.Focused?.Id == "programs.add", () => _vertical = 0);
        Pause(0.3);
        Shot("09-settings-add-a-program");
        Tap(() => _accept = true, 0.3);
        Expect("the Start menu's programs are listed", () => settings.Programs == 10 && settings.FocusedProgram is { Name: "Brightside Notes", Added: false }, realSeconds: 8);
        Pause(0.4);
        Shot("10-programs");
        Tap(() => _accept = true, 0.3);
        Expect("the chosen one is in the library", () => settings.FocusedProgram is { Added: true } && _main.Context.Game("manual:8002") is { Title: "Brightside Notes", Installed: true }, realSeconds: 12);
        Tap(() => _accept = true, 0.3);
        Expect("and is not added twice", () => Entries() == 246 && _main.Toasted.Contains("already"));
        Tap(() => _cancel = true, 0.5);
        Expect("back returns to the rows", () => settings.Programs == 0 && settings.InItems);
        Tap(() => _cancel = true, 0.4);
        Tap(() => _cancel = true, 1.0);
        Expect("back leads home", () => pages.AtHome);
        Do(() =>
        {
            GD.Print("stores: every step did its job");
            if (_shots is not null) File.WriteAllText(Path.Combine(_shots, "stores-passed.txt"), "every step did its job\n");
        });
        Tap(() => _cancel = true, 0.6);
        Do(() => _accept = true);
    }

    /// <summary>
    /// A first start: the setup comes by itself, asks about updates and Steam where there is something to ask, and
    /// is not shown a second time. Run with --sim-update and --sim-steam to see every step.
    /// </summary>
    private void Setup()
    {
        var pages = _main.Pages;
        var setup = pages.Setup;
        When(HomeReady, () => { });
        Expect("a first start opens the setup", () => pages.SetupOpen && setup.Current?.Id == "welcome");
        Pause(0.6);
        Shot("01-welcome");
        Tap(() => _accept = true, 0.6);
        Expect("then how to get back to the desktop", () => setup.Current?.Id == "desktop");
        Shot("02-desktop");
        Tap(() => _cancel = true, 0.5);
        Expect("back goes one step back", () => setup.Current?.Id == "welcome");
        Tap(() => _accept = true, 0.5);
        Tap(() => _accept = true, 0.6);
        var sessionAsked = false;
        Do(() =>
        {
            if (setup.Current?.Id != "session") { GD.Print("setup: the choice between the full session and safe mode is not open here, so it is not asked"); return; }
            sessionAsked = true;
            RenderingServer.RenderLoopEnabled = true;
        });
        Pause(4 / 60.0);
        Do(() =>
        {
            if (!sessionAsked) return;
            if (_shots is not null) _main.SaveShot(Path.Combine(_shots, "02b-session.png"));
            RenderingServer.RenderLoopEnabled = !_fast;
            _vertical = 1;
        });
        Pause(0.1);
        Do(() => _vertical = 0);
        Pause(0.3);
        Expect("safe mode can be chosen as well", () => !sessionAsked || setup.Option == 1);
        Do(() => { if (sessionAsked) _vertical = -1; });
        Pause(0.1);
        Do(() => _vertical = 0);
        Pause(0.3);
        Do(() => { if (sessionAsked) _accept = true; });
        Expect("the answer about the session reaches the Host and is said to hold from the next start",
            () => !sessionAsked || (setup.Current?.Id != "session" && !_main.SessionUndecided && _main.Toasted.Contains("next start")), realSeconds: 5);
        Pause(0.5);
        Do(() =>
        {
            if (setup.Current?.Id != "updates") { GD.Print("setup: this host cannot update itself, so the question is not asked"); return; }
            RenderingServer.RenderLoopEnabled = true;
        });
        Pause(4 / 60.0);
        Do(() =>
        {
            if (setup.Current?.Id != "updates") return;
            if (_shots is not null) _main.SaveShot(Path.Combine(_shots, "03-updates.png"));
            RenderingServer.RenderLoopEnabled = !_fast;
            _vertical = 1;
        });
        Pause(0.1);
        Do(() => _vertical = 0);
        Pause(0.3);
        Expect("the second answer can be chosen", () => setup.Current?.Id != "updates" || setup.Option == 1);
        Do(() => { if (setup.Current?.Id == "updates") _accept = true; });
        Expect("the answer about updates reaches the Host", () => setup.Current?.Id != "updates" && _main.Updates is not { Choice: "ask" }, realSeconds: 5);
        Pause(0.5);
        Do(() =>
        {
            if (setup.Current?.Id != "steam") { GD.Print("setup: no Steam here, or already connected, so the question is not asked"); return; }
            RenderingServer.RenderLoopEnabled = true;
        });
        Pause(4 / 60.0);
        Do(() =>
        {
            if (setup.Current?.Id != "steam") return;
            if (_shots is not null) _main.SaveShot(Path.Combine(_shots, "04-steam.png"));
            RenderingServer.RenderLoopEnabled = !_fast;
            _accept = true;
        });
        Pause(0.8);
        Expect("the key is written on the keyboard", () => setup.Current?.Id != "steam" || pages.Typing);
        // Not a key: too short. The store refuses it by its shape, without asking anyone.
        Do(() => { if (pages.Typing) _typed = "abc123"; });
        Pause(0.4);
        Do(() => { if (pages.Typing) _menu = true; });
        Expect("what is no key is refused in words", () => setup.Current?.Id != "steam" || (!pages.Typing && _main.Toasted.Contains("32")), realSeconds: 6);
        Pause(0.4);
        Do(() => { if (setup.Current?.Id == "steam") _vertical = 1; });
        Pause(0.1);
        Do(() => _vertical = 0);
        Pause(0.3);
        Do(() => { if (setup.Current?.Id == "steam") _accept = true; });
        Pause(0.6);
        Expect("the last step is reached", () => setup.Current?.Id == "done");
        Shot("05-done");
        Tap(() => _accept = true, 1.0);
        Expect("the setup closes and is remembered", () => !pages.SetupOpen && pages.AtHome && _main.SetupRemembered);
        Shot("06-home");
        Do(() =>
        {
            GD.Print("setup: every step did its job");
            if (_shots is not null) File.WriteAllText(Path.Combine(_shots, "setup-passed.txt"), "every step did its job\n");
        });
        Tap(() => _cancel = true, 0.6);
        Do(() => _accept = true);
    }

    /// <summary>
    /// The performance pass as a script: the heaviest things the UI does, each measured by the time the UI's own code
    /// took per frame and by what it allocated. What the graphics card then needs to draw the frame is not measured
    /// here. Frames are counted against a quarter of a 240 Hz frame. The run fails when a part averages more than a
    /// millisecond or when one frame in a hundred takes longer than a whole 120 Hz frame: wide limits, meant to catch
    /// a mistake on a slow shared test machine, not to describe a gaming PC.
    /// </summary>
    private void Perf()
    {
        const double BudgetMs = 1000.0 / 240 / 4, AverageLimitMs = 1.0, RareLimitMs = 1000.0 / 120;
        var work = new List<double>();
        var name = "";
        long allocated = 0;
        var worstOverall = 0.0;
        var over = new List<string>();
        var slowParts = new Dictionary<string, (int Frames, double Ms)>();
        var partBytes = new Dictionary<string, long>();
        _main.PartAllocated = (part, bytes) => { if (name.Length > 0) partBytes[part] = partBytes.GetValueOrDefault(part) + bytes; };
        long mainAllocated = 0;
        _main.FrameMeasured = (ms, marks) =>
        {
            if (name.Length == 0) return;
            work.Add(ms);
            if (ms <= BudgetMs) return;
            // Which part of the frame the time went to, for the frames over the budget.
            foreach (var (part, took) in marks)
                if (took > 0.25) slowParts[part] = slowParts.TryGetValue(part, out var sum) ? (sum.Frames + 1, sum.Ms + took) : (1, took);
        };
        void End()
        {
            if (name.Length == 0 || work.Count == 0) return;
            work.Sort();
            var (worst, p99, average) = (work[^1], work[Math.Min(work.Count - 1, (int)(work.Count * 0.99))], work.Average());
            var perFrame = (GC.GetTotalAllocatedBytes() - allocated) / (double)work.Count / 1024;
            var onMain = (GC.GetAllocatedBytesForCurrentThread() - mainAllocated) / (double)work.Count / 1024;
            var overBudget = work.Count(ms => ms > BudgetMs);
            GD.Print(FormattableString.Invariant($"perf: {name}: {work.Count} frames, own work average {average:0.000} ms, 99th percentile {p99:0.00} ms, worst {worst:0.00} ms, {overBudget} frames over {BudgetMs:0.00} ms; allocated per frame {onMain:0.0} KB on the UI thread, {perFrame:0.0} KB in all"));
            if (slowParts.Count > 0)
                GD.Print("perf:   where the slower frames spent it: " + string.Join(", ", slowParts.OrderByDescending(p => p.Value.Ms).Select(p => FormattableString.Invariant($"{p.Key} {p.Value.Ms:0.0} ms in {p.Value.Frames} frames"))));
            GD.Print("perf:   allocated on the UI thread per frame, by part: " + string.Join(", ", partBytes.OrderByDescending(p => p.Value).Select(p => FormattableString.Invariant($"{p.Key} {p.Value / (double)work.Count / 1024:0.00} KB"))));
            slowParts.Clear();
            partBytes.Clear();
            worstOverall = Math.Max(worstOverall, p99);
            if (average > AverageLimitMs || p99 > RareLimitMs) over.Add(name);
            (name, allocated) = ("", 0);
            work.Clear();
        }
        void Phase(string title) => Do(() => { End(); (name, allocated, mainAllocated) = (title, GC.GetTotalAllocatedBytes(), GC.GetAllocatedBytesForCurrentThread()); });
        var pages = _main.Pages;

        When(() => _main.Stage == Stage.Home && _main.Shelf.Count > 0, () => { });
        Phase("home, fast scrolling with a cold picture cache");
        Do(() => _direction = 1);
        Pause(3.0);
        Do(() => _direction = -1);
        Pause(3.0);
        Do(() => _direction = 0);
        Pause(1.0);
        Phase("library, opening it and scrolling the whole grid with a cold picture cache");
        Tap(() => _section = 1, 0.6);
        Do(() => _vertical = 1);
        Pause(5.0);
        Do(() => _vertical = -1);
        Pause(3.0);
        Do(() => _vertical = 0);
        Pause(0.8);
        Phase("moving through all sections and back");
        for (var i = 0; i < 4; i++) Tap(() => _section = 1, 0.35);
        for (var i = 0; i < 5; i++) Tap(() => _section = -1, 0.35);
        Phase("a game's page, opened and closed");
        When(() => pages.AtHome, () => { });
        Tap(() => _y = true, 0.9);
        Tap(() => _cancel = true, 0.7);
        Phase("the launch transition, the quick menu over a game, and the return");
        Do(() => _accept = true);
        When(() => _main.Stage == Stage.InGame, () => { });
        Pause(1.0);
        Do(() => _menu = true);
        When(() => _main.Stage == Stage.QuickMenu, () => { });
        Pause(0.7);
        Tap(() => _accept = true, 0.4);
        Tap(() => _vertical = 1, 0.05);
        Tap(() => _vertical = 0, 0.5);
        Do(() => _accept = true);
        When(() => _main.Stage == Stage.Home, () => { });
        Pause(1.6);
        Do(() =>
        {
            End();
            (_main.FrameMeasured, _main.PartAllocated) = (null, null);
            var verdict = over.Count == 0
                ? FormattableString.Invariant($"perf: every part averaged under {AverageLimitMs:0.0} ms of own work per frame and stayed under {RareLimitMs:0.0} ms in 99 of 100 frames (highest: {worstOverall:0.00} ms)")
                : FormattableString.Invariant($"perf: OVER the limits ({AverageLimitMs:0.0} ms on average, {RareLimitMs:0.0} ms in 99 of 100 frames): {string.Join("; ", over)}");
            GD.Print(verdict);
            if (_shots is not null) File.WriteAllText(Path.Combine(_shots, over.Count == 0 ? "perf-passed.txt" : "perf-over.txt"), verdict + "\n");
        });
        Tap(() => _cancel = true, 0.6);
        Do(() => _accept = true);
    }

    private bool HomeReady() => _main.Stage == Stage.Home && _main.Shelf.Count > 0 && _main.Art.Pending == 0;

    private void Tour()
    {
        When(HomeReady, () => { });
        Pause(1.6);
        Shot("01-home");
        Do(() => _direction = 1);
        Pause(0.05);
        Do(() => _direction = 0);
        Shot("02-move-begins");
        Pause(0.7);
        Shot("03-moved");
        Do(() => _direction = 1);
        Pause(0.9);
        Shot("04-fast-scroll");
        Pause(1.6);
        Do(() => _direction = 0);
        Shot("05-end-of-row");
        Do(() => _direction = -1);
        Pause(0.75);
        Do(() => _direction = 0);
        Pause(1.0);
        Shot("06-settled");
        Do(() => _accept = true);
        Pause(0.10);
        Shot("07-launch-begins");
        Pause(0.12);
        Shot("08-launch-midway");
        Pause(0.25);
        Shot("09-launch-late");
        When(() => _main.Stage == Stage.InGame, () => { });
        Pause(1.0);
        Shot("10-splash-in-game");
        Do(() => _menu = true);
        When(() => _main.Stage == Stage.QuickMenu, () => { });
        Pause(0.7);
        Shot("11-quick-menu");
        Do(() => _accept = true);
        Pause(0.5);
        Shot("11b-quick-menu-panel");
        Do(() => _vertical = 1);
        Pause(0.05);
        Do(() => _vertical = 0);
        Pause(0.5);
        Shot("12-quick-menu-second");
        Do(() => _accept = true);
        When(() => _main.Stage == Stage.Home, () => { });
        Pause(0.16);
        Shot("13-return-midway");
        Pause(1.4);
        Shot("14-home-again");
        Do(() => _cancel = true);
        Pause(0.6);
        Shot("15-leave-question");
        Do(() => _accept = true);
    }

    /// <summary>
    /// The home screen's mood: every background, a theme's colors, the user's own pictures taking turns, and the
    /// ambient sound, which has to be on the air at home, gone under a game and back afterwards.
    /// </summary>
    private void Look()
    {
        var start = new UiSettings();
        void Set(Func<UiSettings, UiSettings> change) => Do(() => _main.Context.ChangeSettings(change(_main.UiSettingsNow)));
        When(HomeReady, () => { });
        Do(() => start = _main.UiSettingsNow);
        Pause(1.0);
        Expect("the ambient sound is on the air at home", () => _main.Ambience.Playing == "drift" && _main.Ambience.Level > 0.1f, realSeconds: 20);
        foreach (var (id, label) in Atmosphere.Backdrops)
        {
            if (id == Atmosphere.Pictures) continue;
            Set(ui => ui with { Backdrop = id });
            Pause(1.5);
            Expect($"the background is {label}", () => _main.Backdrop.Style == Atmosphere.StyleOf(id));
            Shot($"0{Atmosphere.StyleOf(id) + 1}-{id}");
        }
        Set(ui => ui with { Backdrop = "aurora", Colors = "ember", BackdropLevel = "vivid" });
        Pause(2.5);
        Shot("07-aurora-ember-vivid");
        Set(ui => ui with { Backdrop = "stars", Colors = "forest", BackdropLevel = "calm" });
        Pause(2.5);
        Shot("08-stars-forest-calm");

        // The user's own files: two pictures and a second of sound, put where the settings say to put them.
        Do(() =>
        {
            var data = Path.GetDirectoryName(_main.SettingsFile)!;
            foreach (var (name, hue) in new[] { ("a-dawn.png", 0.07f), ("b-dusk.png", 0.62f) })
            {
                var image = Image.CreateEmpty(640, 360, false, Image.Format.Rgb8);
                for (var y = 0; y < 360; y++)
                    for (var x = 0; x < 640; x++)
                        image.SetPixel(x, y, Color.FromHsv(hue + x / 6400f, 0.75f, 0.25f + 0.6f * (1 - y / 360f)));
                Directory.CreateDirectory(Path.Combine(data, MediaFiles.PictureFolder));
                image.SavePng(Path.Combine(data, MediaFiles.PictureFolder, name));
            }
            var samples = SoundSynth.Render(UiSound.Launch);
            var wav = new AudioStreamWav { Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = SoundSynth.SampleRate, Data = System.Runtime.InteropServices.MemoryMarshal.AsBytes(samples.AsSpan()).ToArray() };
            Directory.CreateDirectory(Path.Combine(data, MediaFiles.MusicFolder));
            wav.SaveToWav(Path.Combine(data, MediaFiles.MusicFolder, "piece.wav"));
            _main.Context.RescanMedia();
        });
        Expect("pictures and music put into their folders are found", () => _main.Media is { Pictures.Count: 2, Music.Count: 1 }, realSeconds: 10);
        Set(ui => ui with { Backdrop = Atmosphere.Pictures, Colors = Atmosphere.GameColors, BackdropLevel = "normal", Ambience = Atmosphere.Music });
        Expect("the first picture becomes the background", () => _main.Backdrop.Style == 6 && _main.Backdrop.ShownPicture?.EndsWith("a-dawn.png") == true, realSeconds: 10);
        Pause(1.0);
        Shot("09-own-picture");
        Expect("the user's music is on the air", () => _main.Ambience.Playing == Atmosphere.Music, realSeconds: 20);
        Expect("a piece that ended is followed by the next", () => _main.Ambience.Playing == Atmosphere.Off, realSeconds: 20);
        Expect("which here is the same one again", () => _main.Ambience.Playing == Atmosphere.Music, realSeconds: 20);

        // Under a game there is no sound of ours at all.
        Set(ui => ui with { Ambience = "tide", Backdrop = "waves" });
        Expect("another sound takes over", () => _main.Ambience.Playing == "tide" && _main.Ambience.Level > 0.1f, realSeconds: 20);
        Do(() => _accept = true);
        When(() => _main.Stage == Stage.InGame, () => { });
        Expect("the ambient sound is gone while a game runs", () => _main.Ambience.Playing == Atmosphere.Off && _main.Ambience.Level < 0.01f, realSeconds: 10);
        Do(() => _menu = true);
        When(() => _main.Stage == Stage.QuickMenu, () => { });
        Pause(0.7);
        Expect("and stays away under the quick menu, where the game is still heard", () => _main.Ambience.Playing == Atmosphere.Off);
        Tap(() => _accept = true, 0.4);
        Down();
        Do(() => _accept = true);
        When(() => _main.Stage == Stage.Home, () => { });
        Expect("back at home it returns", () => _main.Ambience.Playing == "tide" && _main.Ambience.Level > 0.1f, realSeconds: 20);
        Pause(1.0);
        Shot("10-waves-home-again");
        // The next run starts as this one did.
        Do(() => _main.Context.ChangeSettings(start));
        Do(() =>
        {
            GD.Print("look: every step did its job");
            if (_shots is not null) File.WriteAllText(Path.Combine(_shots, "look-passed.txt"), "every step did its job\n");
        });
        Pause(0.3);
        Do(() => _cancel = true);
        Pause(0.6);
        Do(() => _accept = true);

        void Down()
        {
            Do(() => _vertical = 1);
            Pause(0.05);
            Do(() => _vertical = 0);
            Pause(0.5);
        }
    }

    /// <summary>For a host started with --sim-update: the question, a yes, and the note that a version is ready.</summary>
    private void Updates()
    {
        When(HomeReady, () => { });
        Pause(1.2);
        Shot("01-update-question");
        Do(() => _accept = true);
        Pause(0.8);
        Shot("02-answered");
        When(() => _main.Updates?.Ready == true, () => { });
        Pause(0.8);
        Shot("03-update-ready");
        Pause(0.5);
        Do(() => _cancel = true);
        Pause(0.6);
        Do(() => _accept = true);
    }

    /// <summary>For a host started with --sim-empty: the screen without games, and the way into the demo.</summary>
    private void Empty()
    {
        When(() => _main.Stage == Stage.Home, () => { });
        Pause(1.5);
        Shot("01-no-games");
        Do(() => _accept = true);
        Pause(0.4);
        Shot("02-opening-demo");
    }

    /// <summary>
    /// For an installed copy on a real PC, as the installation test runs it: look at the first screen, answer the
    /// update question as told (--answer-updates yes, otherwise no), wait for a version to be ready if told
    /// (--wait-update), and leave.
    /// </summary>
    private void Preview()
    {
        var yes = UiEnvironment.Option(_main.Args, "--answer-updates") == "yes";
        When(() => _main.Stage == Stage.Home && _main.LibraryLoaded, () => { });
        Pause(1.5);
        Shot("01-first-screen");
        Do(() =>
        {
            GD.Print($"preview: games {_main.Shelf.Count}, asking about updates {_main.AskingUpdates}, updates {_main.Updates?.Choice ?? "not offered"}");
            if (_main.AskingUpdates) (_accept, _cancel) = (yes, !yes);
        });
        Pause(1.0);
        Shot("02-after-the-question");
        if (_main.Args.Contains("--wait-update"))
        {
            When(() => _main.Updates is { Ready: true } or { Problem: not null },
                () => GD.Print($"preview: version {_main.Updates?.Available ?? "none"}, ready {_main.Updates?.Ready}, problem {_main.Updates?.Problem ?? "none"}"));
            Pause(1.0);
            Shot("03-update-ready");
        }
        Do(() => _cancel = true);
        Pause(0.6);
        Shot("04-leave-question");
        Do(() => _accept = true);
    }

    private void Launcher()
    {
        When(HomeReady, () => _main.Link.Send(new SimControl("launcher-click")));
        Pause(0.8);
        Do(() => _accept = true);
        Pause(2.0);
        Shot("01-starting");
        Pause(2.6);
        Shot("02-launcher-waits");
        When(() => _main.Stage == Stage.InGame, () => { });
        Pause(1.0);
        Shot("03-in-game");
        Do(() => _menu = true);
        When(() => _main.Stage == Stage.QuickMenu, () => { });
        // The game's tile, its panel, and there the second row.
        When(() => _main.Quick.FocusedTile?.Id == "game", () => _accept = true);
        When(() => _main.Quick.Page == "game", () => _vertical = 1);
        Pause(0.05);
        Do(() => _vertical = 0);
        Pause(0.3);
        Do(() => _accept = true);
        When(() => _main.Stage == Stage.Home, () => { });
        Pause(1.2);
        Do(() => _cancel = true);
        Pause(0.3);
        Do(() => _accept = true);
    }

    /// <summary>
    /// A launcher asks for a name before the game starts. The controller's keyboard button brings our keyboard up
    /// over the launch, two letters are written, the text is hidden and shown, and the launcher gets it and goes on.
    /// </summary>
    private void Typing()
    {
        var keys = _main.AskKeys;
        bool Pointer() => _main.Session?.Notices.Contains("pointer") == true;
        When(HomeReady, () => _main.Link.Send(new SimControl("launcher-sign-in")));
        Pause(0.8);
        Do(() => _accept = true);
        Expect("the launcher's window comes forward and the controller becomes its mouse", () => _main.Stage == Stage.Launching && Pointer(), realSeconds: 30);
        Shot("01-launcher-waits-for-a-name");
        Do(() => _main.Link.Send(new SimControl(null, "type")));
        Expect("the keyboard button brings our keyboard up, named after the window", () => _main.AskingText && keys.Title.Contains("Sign in") && !Pointer(), realSeconds: 10);
        Pause(0.6);
        Tap(() => _accept = true);
        Tap(() => _direction = 1, 0.05);
        Tap(() => _direction = 0, 0.25);
        Tap(() => _accept = true);
        Expect("two letters are written with the controller", () => keys.Written == "qw");
        Shot("02-keyboard-over-the-launch");
        Tap(() => _section = -1, 0.4);
        Expect("the bumper hides what is written", () => keys.TextHidden);
        Tap(() => _section = -1, 0.4);
        Expect("and shows it again", () => !keys.TextHidden);
        Tap(() => _menu = true, 0.5);
        Expect("done closes the keyboard", () => !_main.AskingText, realSeconds: 10);
        Expect("the launcher got its name and starts the game", () => _main.Stage == Stage.InGame, realSeconds: 30);
        Expect("nothing was said about text that did not arrive", () => !_main.Toasted.Contains("could not be written"));
        Pause(1.0);
        Do(() =>
        {
            GD.Print("typing: every step did its job");
            if (_shots is not null) File.WriteAllText(Path.Combine(_shots, "typing-passed.txt"), "every step did its job\n");
        });
        // Out the way the launcher script goes: close the game from the menu, then leave.
        Do(() => _menu = true);
        When(() => _main.Stage == Stage.QuickMenu, () => { });
        // The game's tile, its panel, and there the second row.
        When(() => _main.Quick.FocusedTile?.Id == "game", () => _accept = true);
        When(() => _main.Quick.Page == "game", () => _vertical = 1);
        Pause(0.05);
        Do(() => _vertical = 0);
        Pause(0.3);
        Do(() => _accept = true);
        When(() => _main.Stage == Stage.Home, () => { });
        Pause(1.2);
        Do(() => _cancel = true);
        Pause(0.3);
        Do(() => _accept = true);
    }

    /// <summary>Hides a game on its page, chooses the PIN from the menu, finds the game behind it, is refused with a wrong PIN, and shows the game again.</summary>
    private void HiddenGames()
    {
        var pages = _main.Pages;
        var id = "";
        bool Known() => _main.Context.Games.Any(g => g.Id == id);
        void ToOptionsRow()
        {
            Do(() => _vertical = 1);
            When(() => pages.Game.Offered.ElementAtOrDefault(pages.Game.Focus)?.Id == GameActions.Options, () => _vertical = 0);
            Pause(0.3);
            Tap(() => _accept = true, 0.5);
            Expect("collections and settings open", () => pages.Game.InOptions);
            Do(() => _vertical = 1);
            When(() => pages.Game.FocusedOption?.Id == GameOptions.Hide, () => _vertical = 0);
            Pause(0.3);
        }
        void MenuRow()
        {
            Tap(() => _menu = true, 0.6);
            Expect("the menu offers the hidden games", () => _main.HomeMenuOpen && _main.Quick.OnBar && _main.Quick.Tiles.Any(t => t is { Id: "hidden", Acts: true }));
            Do(() => _direction = 1);
            When(() => _main.Quick.FocusedTile?.Id == "hidden", () => _direction = 0);
            Pause(0.3);
        }
        void Write(string pin, string title)
        {
            Expect($"the keyboard asks: {title}", () => pages.Typing && pages.Keys.Title.Contains(title, StringComparison.OrdinalIgnoreCase), realSeconds: 6);
            Tap(() => _typed = pin, 0.3);
            Tap(() => _menu = true, 0.7);
        }
        bool InHiddenView() => pages.Section == Section.Library && pages.Library.Filter == LibraryView.Hidden && pages.Library.Count == 1 && pages.Library.Focused?.Id == id;

        When(HomeReady, () => id = _main.Shelf.Focused?.Id ?? "");
        Pause(0.5);
        Tap(() => _y = true, 0.8);
        Expect("Y opens the focused game's page", () => pages.GameOpen && pages.Game.GameId == id && id.Length > 0);
        ToOptionsRow();
        Expect("the page offers to hide the game", () => pages.Game.FocusedOption is { Label: "Hide this game" });
        Shot("01-hide-this-game");
        Tap(() => _accept = true, 0.6);
        Expect("the game leaves the library and the home row, and its page closes", () => !pages.GameOpen && !Known() && _main.Shelf.Focused?.Id != id && _main.Toasted.Contains("is hidden"), realSeconds: 6);
        Pause(0.6);
        Shot("02-gone-from-home");

        MenuRow();
        Shot("03-menu-row");
        Tap(() => _accept = true, 0.6);
        Write("4821", "choose a PIN");
        Write("4821", "once more");
        Expect("the right PIN opens the library on the hidden games", InHiddenView, realSeconds: 8);
        Pause(0.6);
        Shot("04-hidden-games");
        Tap(() => _cancel = true, 0.8);
        Expect("leaving the library locks them again", () => pages.AtHome && !Known() && !_main.HiddenGames.Unlocked, realSeconds: 6);

        MenuRow();
        Tap(() => _accept = true, 0.6);
        Write("0000", "PIN for hidden games");
        Expect("a wrong PIN is refused in words and shows nothing", () => !pages.Typing && pages.AtHome && !Known() && _main.Toasted.Contains("not the PIN"), realSeconds: 6);
        MenuRow();
        Tap(() => _accept = true, 0.6);
        Write("4821", "PIN for hidden games");
        Expect("the right one opens them again", InHiddenView, realSeconds: 8);
        Tap(() => _accept = true, 0.9);
        Expect("the hidden game's page opens from there", () => pages.GameOpen && pages.Game.GameId == id);
        ToOptionsRow();
        Expect("the page says it is hidden and offers to show it again", () => pages.Game.FocusedOption is { Label: "Show this game again", Value: "Hidden" });
        Shot("05-show-again");
        Tap(() => _accept = true, 0.6);
        Expect("the game is back in the library", () => _main.Context.Game(id) is { Hidden: false } && _main.Toasted.Contains("back in the library"), realSeconds: 6);
        Do(() =>
        {
            GD.Print("hidden: every step did its job");
            if (_shots is not null) File.WriteAllText(Path.Combine(_shots, "hidden-passed.txt"), "every step did its job\n");
        });
        for (var i = 0; i < 5; i++)
        {
            Do(() => { if (!pages.AtHome) _cancel = true; });
            Pause(0.6);
        }
        Expect("back leads home", () => pages.AtHome);
        Do(() => _cancel = true);
        Pause(0.3);
        Do(() => _accept = true);
    }

    /// <summary>Runs along the whole row and back as fast as a held direction goes, starting with nothing in memory.</summary>
    private void Scroll()
    {
        When(() => _main.Stage == Stage.Home && _main.Shelf.Count > 0, () => _direction = 1);
        Pause(3.0);
        Do(() => _direction = -1);
        Pause(3.0);
        Do(() => _direction = 0);
        Pause(1.0);
        Shot("scroll-done");
        Do(() => _cancel = true);
        Pause(0.3);
        Do(() => _accept = true);
    }

    /// <summary>
    /// Measures what the UI costs while a game has the screen. Run with --real-idle and without --fixed-fps, so that
    /// the UI behaves and is timed as it would behind a real game.
    /// </summary>
    private void Idle()
    {
        var process = System.Diagnostics.Process.GetCurrentProcess();
        var cpu = TimeSpan.Zero;
        var clock = new System.Diagnostics.Stopwatch();
        Dictionary<string, long>? threads = null;
        When(HomeReady, () => { });
        Pause(1.0);
        Do(() => _accept = true);
        When(() => _main.Stage == Stage.InGame, () => { });
        Pause(3.0);
        Do(() =>
        {
            process.Refresh();
            cpu = process.TotalProcessorTime;
            clock.Restart();
            threads = Threads();
            GD.Print($"idle check begins: rendering {(RenderingServer.RenderLoopEnabled ? "ON" : "off")}, images in memory {_main.Art.UsedBytes / 1048576.0:0.0} MB");
        });
        Pause(6.0);
        Do(() =>
        {
            process.Refresh();
            var used = (process.TotalProcessorTime - cpu).TotalMilliseconds;
            GD.Print(FormattableString.Invariant($"idle check: {used:0} ms of processor time in {clock.ElapsedMilliseconds} ms, {used / clock.ElapsedMilliseconds * 100:0.00}% of one core"));
            if (threads is not null) GD.Print("  by thread: " + string.Join(", ", (Threads() ?? []).Select(t => (t.Key, Ticks: t.Value - threads.GetValueOrDefault(t.Key))).Where(t => t.Ticks > 0).OrderByDescending(t => t.Ticks).Take(8).Select(t => $"{t.Key} {t.Ticks * 10} ms")));
            _main.Link.Send(new CloseGame(false));
        });
        When(() => _main.Stage == Stage.Home, () => { });
        Pause(0.1);
        Do(() => GD.Print($"back home: rendering {(RenderingServer.RenderLoopEnabled ? "on" : "OFF")}"));
        Pause(1.5);
        Shot("idle-home-again");
        Do(() => _cancel = true);
        Pause(0.3);
        Do(() => _accept = true);
    }

    /// <summary>Processor time per thread, where the system offers it (Linux). It says who is busy when the UI should be asleep.</summary>
    private static Dictionary<string, long>? Threads()
    {
        if (!Directory.Exists("/proc/self/task")) return null;
        var result = new Dictionary<string, long>();
        foreach (var task in Directory.GetDirectories("/proc/self/task"))
        {
            try
            {
                var stat = File.ReadAllText(Path.Combine(task, "stat"));
                var fields = stat[(stat.LastIndexOf(')') + 2)..].Split(' ');
                result[$"{File.ReadAllText(Path.Combine(task, "comm")).Trim()}#{Path.GetFileName(task)}"] = long.Parse(fields[11]) + long.Parse(fields[12]);
            }
            catch (Exception e) when (e is IOException or FormatException or IndexOutOfRangeException) { }
        }
        return result;
    }

    public void Step(double delta)
    {
        // A step that never comes true must not leave a test waiting forever. This is real time, not UI time.
        if (_steps.Count > 0 && _clock.Elapsed > Patience)
        {
            GD.PrintErr($"The script gave up after {Patience.TotalSeconds:0} s with {_steps.Count} steps left, in stage {_main.Stage}.");
            _steps.Clear();
            _main.GiveUp();
            return;
        }
        _wait -= delta;
        while (_wait <= 0 && _steps.Count > 0 && _steps.Peek().When())
        {
            _steps.Dequeue().Do();
            if (_accept || _cancel || _menu || _x || _y || _section != 0 || _page != 0 || _typed is not null) break;
        }
        if (_real) _main.ReadRealInput((float)Math.Min(delta, 0.1));
        else _main.Act((float)Math.Min(delta, 0.1), _main.Stage, new Pressed(_direction, _vertical, _accept, _cancel, _x, _y, _menu, _section, _page, _typed));
        (_accept, _cancel, _menu, _x, _y, _section, _page, _typed) = (false, false, false, false, false, 0, 0, null);
    }
}
