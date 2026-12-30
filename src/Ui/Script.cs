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
    private bool _accept, _cancel, _menu;
    private readonly bool _fast;
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(150);

    public Script(Main main, string name, string? shots)
    {
        (_main, _shots) = (main, shots);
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
            default: GD.PrintErr($"Unknown script '{name}'. Known: tour, launcher, scroll, idle, updates, empty, preview, pad."); break;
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
            if (expected()) { GD.Print($"pad: {what}: yes"); return; }
            GD.PrintErr($"pad: {what}: NO, in stage {_main.Stage}");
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
        Press(JoyButton.Start, "opens the quick menu again", () => _main.Stage == Stage.QuickMenu);
        Pause(0.6);
        Press(JoyButton.DpadDown, "moves in the quick menu", () => true);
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
        Do(() => _vertical = 1);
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
            if (_accept || _cancel || _menu) break;
        }
        if (_real) _main.ReadRealInput((float)Math.Min(delta, 0.1));
        else _main.Act((float)Math.Min(delta, 0.1), _main.Stage, _direction, _vertical, _accept, _cancel, menu: _menu);
        (_accept, _cancel, _menu) = (false, false, false);
    }
}
