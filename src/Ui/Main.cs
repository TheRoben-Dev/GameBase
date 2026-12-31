using System.Diagnostics;
using App.Protocol;
using App.Ui.Logic;
using Godot;

namespace App.Ui;

/// <summary>
/// The root of the UI. It owns no session logic: the Host says what state the session is in, and this class turns
/// that into what is on screen. Input is read once per frame and answered in the same frame.
/// </summary>
public partial class Main : Control
{
    private const int HomeGames = 20;

    private readonly StageMachine _stage = new();
    private readonly HostLink _link = new();
    private readonly NavRepeat _nav = new(), _menuNav = new(), _volumeNav = new();
    private SystemData? _system;
    private bool _canSystem, _strict, _homeMenu, _menuDirty = true;
    private double _systemAskedAt = -10;
    private readonly Dictionary<string, bool> _held = [];
    private readonly Dictionary<string, HomeGame> _library = [];
    private IReadOnlyList<string> _args = [];
    private UiSettings _settings = new();
    private string _settingsFile = "";
    private string[] _sectionNames = [];
    private SettingsData? _hostSettings;
    private bool _setupWanted, _setupSkipped, _setupForced, _simPlatform, _factsAsked, _onlyOpen;
    /// <summary>The demo keeps its own note of the setup, so that it never answers for the real first start.</summary>
    private bool SetupSeen => _settings.SetupDone || (_simPlatform && _settings.DemoSetupDone);
    public bool SessionUndecided => _hostSettings is { SessionUndecided: true };
    public bool SetupRemembered => UiSettings.Load(_settingsFile) is var saved && (_simPlatform ? saved.DemoSetupDone : saved.SetupDone);
    private Artwork _art = null!;
    private IReadOnlyList<HomeGame> _row = [];
    private Backdrop _backdrop = null!;
    private Shelf _shelf = null!;
    private Splash _splash = null!;
    private Hud _hud = null!;
    private QuickMenu _menu = null!;
    private Pages _pages = null!;
    private Keyboard _ask = null!;
    private Context _context = null!;
    private string _typed = "";
    private int _erase;
    private bool _wasTyping;
    private HiddenGames _hidden = null!;
    private Sounds _sounds = null!;
    private Ambience _ambience = null!;
    private MediaFiles _media = MediaFiles.None;
    private volatile MediaFiles? _scanned;
    private string _dataFolder = "";
    public Backdrop Backdrop => _backdrop;
    public Ambience Ambience => _ambience;
    public MediaFiles Media => _media;
    public string SoundSet => _sounds.Style;
    private FrameStats _stats = new(60);
    private Script? _script;
    private PadRelay? _pads;
    private bool? _steamHere;
    public PadRelay? Pads => _pads;
    private SessionChanged? _session;
    private string _product = "";
    private string? _pendingLaunch, _shownFocus;
    private double _pendingFor, _inStage, _clock;
    private bool _sim, _idle, _confirmLeave, _lastWasPad, _enterSent, _libraryAsked, _quitting, _noEnter;
    private bool _startupReported, _libraryLoaded, _askUpdates, _updatesAsked, _canDemo, _canUpdate, _demoAsked;
    private readonly PadEcho _echo = new();
    private readonly Dictionary<string, bool> _keyWas = [];
    private string _typedBefore = "";
    private int _eraseBefore;
    /// <summary>When the user asked for the desktop, on this UI's own clock. Null while nobody has.</summary>
    private double? _leaveAsked;
    private int _leaveSaid;
    private string? _updateNote;
    private UpdatesChanged? _updates;
    private int _padDevice = -1, _frames;

    private const double SlowFrameMs = 8;
    private const int StartupFrames = 45;
    private readonly List<(string Name, double Ms)> _marks = [];
    private long _markAt, _markBytes;

    private void Mark(string name)
    {
        var now = Stopwatch.GetTimestamp();
        _marks.Add((name, Stopwatch.GetElapsedTime(_markAt, now).TotalMilliseconds));
        _markAt = now;
        if (PartAllocated is not { } allocated) return;
        var bytes = GC.GetAllocatedBytesForCurrentThread();
        allocated(name, bytes - _markBytes);
        _markBytes = GC.GetAllocatedBytesForCurrentThread();
    }

    /// <summary>For the performance script: what each part of a frame allocated on the UI's thread, in bytes.</summary>
    public Action<string, long>? PartAllocated { get; set; }

    public Stage Stage => _stage.Stage;
    public Shelf Shelf => _shelf;
    public Pages Pages => _pages;
    public Artwork Art => _art;
    public FrameStats Stats => _stats;
    public bool Sim => _sim;
    public bool SplashSettled => _splash.Settled;
    public HostLink Link => _link;
    public UpdatesChanged? Updates => _updates;
    public IReadOnlyList<string> Args => _args;
    public bool LibraryLoaded => _libraryLoaded;
    public UiSettings UiSettingsNow => _settings;
    public QuickMenuModel Quick => _menu.Model;
    public bool HomeMenuOpen => _homeMenu;
    public SystemData? SystemNow => _system;
    public string SettingsFile => _settingsFile;
    public string Toasted => _hud.ToastText;
    public SessionChanged? Session => _session;
    public Context Context => _context;
    public bool AskingUpdates => _askUpdates;

    /// <summary>For a script that got stuck: leave the session if there is one, and end with an error code.</summary>
    public void GiveUp()
    {
        if (_session is { State: not "desktop" } && !_link.Lost) _link.Send(new ExitSession());
        SetIdle(false);
        _quitting = true;
        _link.Dispose();
        _backdrop.Finish();
        _art.Finish();
        GetTree().Quit(1);
    }

    public override void _Ready()
    {
        _args = OS.GetCmdlineUserArgs();
        _product = UiEnvironment.ProductOf(typeof(Main).Assembly);
        var data = UiEnvironment.Option(_args, "--data") ?? UiEnvironment.DataFolder(_product);
        _dataFolder = data;
        _settingsFile = Path.Combine(data, "ui.json");
        _settings = UiSettings.Load(_settingsFile);
        Controls.Install(_settings.Buttons);
        if (_args.Contains("--reduced-motion")) _settings = _settings with { ReducedMotion = true };
        if (UiEnvironment.Option(_args, "--text-scale") is { } textScale) _settings = UiSettings.Parse($$"""{ "textScale": {{textScale}} }""") with { ReducedMotion = _settings.ReducedMotion };
        _noEnter = _args.Contains("--no-enter");

        var window = GetWindow();
        if (UiEnvironment.Option(_args, "--windowed") is { } size || _args.Contains("--windowed"))
        {
            var parts = (UiEnvironment.Option(_args, "--windowed") ?? "1280x720").Split('x');
            window.Mode = Window.ModeEnum.Windowed;
            if (parts.Length == 2 && int.TryParse(parts[0], out var w) && int.TryParse(parts[1], out var h)) window.Size = new(w, h);
        }
        window.Title = _product;
        // Closing the window means leaving the session. The Host puts the desktop back, and then the UI ends.
        GetTree().AutoAcceptQuit = false;
        var screen = DisplayServer.WindowGetCurrentScreen();
        window.ContentScaleFactor = LayoutScale.For(DisplayServer.ScreenGetSize(screen).Y, DisplayServer.ScreenGetDpi(screen), _settings);
        var refresh = DisplayServer.ScreenGetRefreshRate(screen);
        _stats = new(refresh > 1 ? refresh : 60);

        Styles.Apply(_settings);
        // Images for about two screens of covers and a few large ones. More cores paint a cold row sooner.
        _art = new(budgetBytes: 256L << 20, workers: Math.Clamp(System.Environment.ProcessorCount / 2, 1, 4));
        AddChild(_backdrop = new());
        _backdrop.Apply(_settings, []);
        AddChild(_shelf = new(_art));
        _context = new()
        {
            Link = _link, Art = _art, Play = Play, ToastFor = (text, seconds) => _hud.Toast(text, seconds), Launch = Launch,
            Settings = () => _settings, ChangeSettings = ChangeSettings, Updates = () => _canUpdate ? _updates : null, Pad = () => _lastWasPad, Product = _product,
            ChooseUpdates = automatic =>
            {
                (_askUpdates, _updatesAsked) = (false, true);
                _link.Send(new ChooseUpdates(automatic), reply => { if (reply is UpdatesChanged updates) OnUpdates(updates); });
            },
            ChooseSession = full =>
            {
                _link.Send(new SetSetting("session.safeMode", full ? "off" : "on"), reply => { if (reply is SettingsData data) _hostSettings = data; },
                    _ => _hud.Toast("The choice could not be saved. Settings, Safety and recovery has it too.", 7));
                _hud.Toast(full ? "The full session begins with the next start." : "Safe mode it is. Settings, Safety and recovery changes that.", 6);
            },
            Media = () => _media, DataFolder = data, RescanMedia = ScanMedia,
            Tick = () => { Play(UiSound.Move); Rumble(0.12f, 0, 0.02f); _backdrop.Pulse(0.10f); },
            Bump = () => { Play(UiSound.Edge); Rumble(0, 0.35f, 0.06f); },
        };
        AddChild(_pages = new(_context, SetupState, () =>
        {
            _onlyOpen = false;
            ChangeSettings(_simPlatform ? _settings with { DemoSetupDone = true } : _settings with { SetupDone = true });
        }) { ZIndex = 1 });
        _hidden = new(_context, (title, start, done, secret, length) => _pages.Write(title, start, done, secret, length), () =>
        {
            _pages.OpenSection(Section.Library);
            _pages.Library.ShowHidden();
        });
        _context.ChangeHiddenPin = _hidden.ChangePin;
        _sectionNames = [.. _pages.Bar.Sections.Select(SectionBar.NameOf)];
        _pages.SetHomeCover(() => _shelf.Count > 0 ? (_shelf.FocusCenter, _shelf.FocusSize) : null);
        // The focused card is raised above its neighbours, so everything that covers the row is raised further.
        AddChild(_splash = new(_art) { ZIndex = 2 });
        AddChild(_hud = new() { ZIndex = 3 });
        AddChild(_menu = new() { ZIndex = 4 });
        // The keyboard for another program's window covers whatever is up: the splash, the menu, a page.
        AddChild(_ask = new(_context) { ZIndex = 5 });
        AddChild(_sounds = new() { Volume = _settings.UiVolume, Style = _settings.SoundSet });
        AddChild(_ambience = new());
        _ambience.Apply(_settings, []);
        ScanMedia();
        _hud.SetWordmark(_product);

        Godot.Input.JoyConnectionChanged += (device, connected) => { if (!connected) _echo.Gone((int)device); };
        _link.Ready += OnReady;
        _link.Message += OnMessage;
        _link.Gone += reason => Leave($"host gone: {reason}");
        var pipe = UiEnvironment.Option(_args, "--pipe") ?? UiEnvironment.DefaultPipe(_product);
        _link.Connect(pipe, DisplayServer.WindowGetNativeHandle(DisplayServer.HandleType.WindowHandle), TimeSpan.FromSeconds(15));

        if (UiEnvironment.Option(_args, "--script") is { } script)
        {
            _script = new(this, script, UiEnvironment.Option(_args, "--shots"));
            // A scripted run walks the screens themselves. Only the one that is about the setup sees it.
            (_setupForced, _setupSkipped) = (script == "setup", script != "setup");
        }
        GD.Print($"ui ready, protocol {ProtocolInfo.Version}");
    }

    private void OnReady(Welcome welcome)
    {
        // --real-idle is for tests: it makes the UI behave on the simulator as it does behind a real game.
        _sim = welcome.Platform == "simulator" && !_args.Contains("--real-idle");
        _simPlatform = welcome.Platform == "simulator";
        _setupWanted = _setupForced || (!_setupSkipped && !SetupSeen);
        if (_sim) _hud.SetWordmark($"{_product}  ·  simulator");
        (_canDemo, _canUpdate) = (welcome.Features.Contains("demo"), welcome.Features.Contains("updates"));
        if (welcome.Features.Contains("pads")) _pads = new();
        _canSystem = welcome.Features.Contains("system");
        _context.HostSettings = welcome.Features.Contains("settings");
        _context.Choices = welcome.Features.Contains("choices");
        _context.Matching = welcome.Features.Contains("copies");
        _context.GameDisplay = welcome.Features.Contains("gameDisplay");
        _context.Programs = welcome.Features.Contains("programs");
        _context.Interrupters = welcome.Features.Contains("interrupters");
        _context.Hiding = welcome.Features.Contains("hidden");
        _strict = welcome.Features.Contains("strict");
        if (_context.HostSettings) _link.Send(new GetSettings(), reply =>
        {
            if (reply is SettingsData data)
            {
                _hostSettings = data;
                // Whoever went through the setup before the question about the full session existed is asked that one thing.
                if (data.SessionUndecided && SetupSeen && !_setupSkipped && !_setupForced) (_onlyOpen, _setupWanted) = (true, true);
            }
            _factsAsked = true;
        }, _ => _factsAsked = true);
        else _factsAsked = true;
        RequestLibrary();
        if (_canUpdate) _link.Send(new GetUpdates(), reply => { if (reply is UpdatesChanged updates) OnUpdates(updates); }, _ => _canUpdate = false);
    }

    private SetupState SetupState()
    {
        var steam = _context.Stores.FirstOrDefault(s => s.Id == "steam");
        var hold = _hostSettings?.Settings.FirstOrDefault(s => s.Name == "input.exitHoldMs")?.Value;
        return new(_product, int.TryParse(hold, out var ms) ? ms : 0, _canUpdate && _updates is { Choice: "ask" }, steam is { ClientInstalled: true }, steam is { SignedIn: true },
            _session is { Guarded: false }, _hostSettings is { SessionUndecided: true }, _onlyOpen);
    }

    /// <summary>The UI's own settings changed: they act at once and are written to their file.</summary>
    private void ChangeSettings(UiSettings settings)
    {
        var before = _settings;
        _settings = settings;
        if (settings.Buttons != before.Buttons)
        {
            Controls.Install(settings.Buttons);
            // Whatever is held belongs to the old meaning of the buttons and starts nothing.
            foreach (var name in _held.Keys.ToList()) _held[name] = false;
        }
        if (settings.TextScale != before.TextScale) Styles.Apply(settings);
        if (settings.Scale != before.Scale)
        {
            var screen = DisplayServer.WindowGetCurrentScreen();
            GetWindow().ContentScaleFactor = LayoutScale.For(DisplayServer.ScreenGetSize(screen).Y, DisplayServer.ScreenGetDpi(screen), settings);
        }
        _sounds.Volume = settings.UiVolume;
        if (settings.UiVolume != before.UiVolume) Play(UiSound.Move);
        // A new style of sound is heard at once, with one of its longer sounds: that is how it is chosen.
        _sounds.Style = settings.SoundSet;
        if (settings.SoundSet != before.SoundSet) Play(UiSound.MenuOpen);
        _backdrop.Apply(settings, _media.Pictures);
        _ambience.Apply(settings, _media.Music);
        if (settings.Haptics && !before.Haptics) Rumble(0.3f, 0.3f, 0.12f);
        if (!settings.Save(_settingsFile)) _hud.Toast("The settings could not be written to this PC. They hold until you leave.", 7);
    }

    /// <summary>Looks into the folders for the user's own pictures and music, on another thread. The frame loop takes the answer.</summary>
    private void ScanMedia()
    {
        var folder = _dataFolder;
        Task.Run(() => _scanned = MediaFiles.Scan(folder));
    }

    private void RequestLibrary()
    {
        _libraryAsked = true;
        _link.Send(new GetLibrary(), reply =>
        {
            if (reply is LibraryData data) ApplyLibrary(data);
        });
    }

    // Called for the first answer and again whenever the Host found something new: a game, playtime, a picture.
    private void ApplyLibrary(LibraryData data)
    {
        _steamHere = data.Stores?.FirstOrDefault(s => s.Id == "steam")?.ClientInstalled;
        _library.Clear();
        foreach (var g in data.Games)
        {
            _library[g.Id] = new(g.Id, g.Title, g.Installed, g.PlaytimeMinutes, g.LastPlayed, g.State, g.Progress, g.Store, g.Owned, g.SizeBytes,
                g.Collections is { Count: > 0 } collections ? string.Join('\n', collections) : "", g.KeepShell,
                g.Copies is { Count: > 1 } copies ? HomeGame.CopiesText(copies.Select(c => new GameCopy(c.Id, c.Store, c.Installed, c.State))) : "",
                g.Display is { } d ? new GameWish(d.Width, d.Height, d.RefreshHz, d.Hdr) : null, g.HiddenBy ?? "");
            _art.SetFile(Artwork.CoverKey(g.Id), g.Cover);
            _art.SetFile(Artwork.HeroKey(g.Id), g.Hero);
        }
        _context.Games = [.. _library.Values];
        _context.Collections = LibraryView.Collections(_context.Games);
        _context.Stores = data.Stores ?? [];
        _context.LibraryVersion++;
        _pages.Bar.Offer(friends: _context.Stores.Any(s => s.Features.Contains("friends")), downloads: _context.Stores.Any(s => s.Features.Contains("install")));
        _sectionNames = [.. _pages.Bar.Sections.Select(SectionBar.NameOf)];
        // Hidden games never stand in the home row, also while they are unlocked.
        var row = HomeRow.Pick(_library.Values.Where(g => !g.Hidden), HomeGames);
        // The row is only rebuilt when it really differs. A picture that arrived changes nothing about it.
        if (!_libraryLoaded || !HomeRow.SameGames(row, _row)) _shelf.SetGames(row);
        // The same games with other numbers, such as a download that moved on: nothing on screen starts over.
        else if (!row.SequenceEqual(_row)) _shelf.Refresh(row);
        _row = row;
        if (!_libraryLoaded && _stage.Stage == Stage.Home) _shelf.Appear();
        _libraryLoaded = true;
    }

    private void OnUpdates(UpdatesChanged updates)
    {
        var before = _updates;
        _updates = updates;
        // Asked once, on the home screen, and never again after an answer.
        // On a first start the setup asks. The home screen asks only those who were never asked there.
        if (updates.Choice == "ask" && !_updatesAsked && (SetupSeen || _setupSkipped)) _askUpdates = true;
        if (updates.Ready && before?.Ready != true) _updateNote = $"Version {updates.Available} is ready. It installs itself when you leave.";
    }

    private void OnMessage(HostMessage message)
    {
        if (message is SessionChanged session) OnSession(session);
        else if (message is InputSignaled { Signal: "type" } type) AskText(type.Detail);
        // The menu button while that keyboard is up gives the writing up; the window it was for comes back.
        else if (message is InputSignaled { Signal: "menu" } && _ask.Showing) _ask.GiveUp();
        else if (message is UpdatesChanged updates) OnUpdates(updates);
        else if (message is LibraryData library) ApplyLibrary(library);
    }

    /// <summary>
    /// The Host put this window in front because the user asked, on a launcher or a dialog, for a keyboard. What is
    /// written goes back to the Host, which types it into that window. It is not kept here.
    /// </summary>
    private void AskText(string? window)
    {
        if (_ask.Showing) return;
        Play(UiSound.MenuOpen);
        var name = string.IsNullOrWhiteSpace(window) ? "the window in front" : window.Length > 40 ? window[..40].TrimEnd() + "…" : window;
        _ask.Begin($"Write for {name}", "", text => _link.Send(new TypeText(text)), maxLength: 256, canHide: true);
    }

    public bool AskingText => _ask.Showing;
    public Keyboard AskKeys => _ask;

    private void OnSession(SessionChanged session)
    {
        // A session that ends takes the question with it; there is no window left to write for.
        if (session.State is "desktop" or "exiting" && _ask.Showing) _ask.Show(false);
        var before = _session;
        _session = session;
        _menuDirty = true;
        // Without an error, an unguarded session is the safe mode: Explorer and the system's settings stay as they are.
        if (!_sim) _hud.SetWordmark(session is { Guarded: false, Error: null } && session.State != "desktop" ? $"{_product}  ·  safe mode"
            : _strict && session is { Guarded: true } ? $"{_product}  ·  strict mode" : _product);
        var change = _stage.Apply(session.State, session.GameId);
        if (change.Changed) _inStage = 0;
        switch (change.To)
        {
            case Stage.Home:
                if (change.From == Stage.Starting) _shelf.Appear();
                if (change.ReturnedHome)
                {
                    _pendingLaunch = null;
                    _splash.Return();
                    Play(UiSound.Return);
                    if (session.Error is "launch-failed") _hud.Toast("The game could not be started.");
                    else if (session.Error is "game-ended-early") _hud.Toast("The game closed right after it started.");
                }
                break;
            case Stage.Launching:
            case Stage.InGame:
            case Stage.QuickMenu:
                _pendingLaunch = null;
                _confirmLeave = false;
                if (change.GameId is { } id && (!_splash.Up || _splash.GameId != id))
                {
                    // The session got here without this UI's launch motion, for example after the UI was restarted.
                    if (change.From is Stage.Starting) _splash.Show(id, TitleOf(id));
                    else _splash.Begin(id, TitleOf(id));
                }
                if (change.Changed && change.To == Stage.QuickMenu) { OpenMenu(); Play(UiSound.MenuOpen); }
                if (change is { Changed: true, From: Stage.QuickMenu, To: Stage.InGame }) Play(UiSound.MenuClose);
                break;
            case Stage.Leaving:
                if (session.State == "desktop")
                {
                    // A scripted run also checks that nobody is left looking at a screen that says nothing.
                    var said = _leaveAsked is not null;
                    if (_script is not null) GD.Print($"leaving: it was said before the desktop came back: {(said ? "yes" : "NO")}");
                    Leave("session ended", _script is not null && !said ? 1 : 0);
                }
                else if (change.Changed)
                {
                    // Also when the Host's own inputs began it: the desktop takes a moment to come back.
                    _leaveAsked ??= _clock;
                    (_homeMenu, _confirmLeave) = (false, false);
                    _hud.Toast("Leaving to the desktop", 8);
                }
                break;
        }
        if (before?.Notices.Contains("launcher-window") != true && session.Notices.Contains("launcher-window")) Play(UiSound.MenuOpen);
        if (before?.Notices.Contains("display-not-set") != true && session.Notices.Contains("display-not-set"))
            _context.Toast("The display could not be set the way this game asks. It stays as it is.");
        if (before?.Notices.Contains("text-not-typed") != true && session.Notices.Contains("text-not-typed"))
            _context.Toast("The text could not be written into that window. Windows keeps a program's input away from windows that run as administrator.", 7);
    }

    private string TitleOf(string gameId) => _library.TryGetValue(gameId, out var game) ? game.Title : _context.Game(gameId)?.Title ?? "";

    private void Leave(string why, int code = 0)
    {
        if (_quitting) return;
        _quitting = true;
        SetIdle(false);
        GD.Print($"leaving: {why}; {_stats}");
        _link.Dispose();
        _backdrop.Finish();
        _art.Finish();
        GetTree().Quit(code);
    }

    public override void _Notification(int what)
    {
        if (what != NotificationWMCloseRequest) return;
        if (_session is { State: not "desktop" } && !_link.Lost) _link.Send(new ExitSession(), failed: _ => Leave("window closed"));
        else Leave("window closed");
    }

    public override void _Input(InputEvent e)
    {
        // Which device spoke last decides the button names in the hints, and which controller gets the haptics.
        if (e is InputEventJoypadButton moved) _echo.Button(e.Device, (int)moved.ButtonIndex, moved.Pressed, _clock);
        if (e is InputEventJoypadButton || e is InputEventJoypadMotion { AxisValue: > 0.5f or < -0.5f }) (_lastWasPad, _padDevice) = (true, e.Device);
        // A key that another program made out of a controller button is not a keyboard in use.
        else if (e is InputEventKey && !_echo.Covers(_clock)) _lastWasPad = false;
        // While something is being written, a real keyboard types. Ctrl+V brings what was copied.
        if (_pages.Capturing && e is InputEventJoypadButton { Pressed: true } button)
        {
            _pages.Settings.Captured((int)button.ButtonIndex);
            GetViewport().SetInputAsHandled();
            return;
        }
        if (!(_pages.Typing || _ask.Showing) || e is not InputEventKey { Pressed: true } key || _echo.Covers(_clock)) return;
        if (key.Keycode == Key.Backspace) _erase++;
        else if (key.Keycode == Key.V && (key.CtrlPressed || key.MetaPressed)) _typed += DisplayServer.ClipboardGet();
        else if (key.Unicode >= 32 && key.Unicode != 127 && !key.CtrlPressed && !key.MetaPressed) _typed += char.ConvertFromUtf32((int)key.Unicode);
    }

    public override void _Process(double delta)
    {
        var started = Stopwatch.GetTimestamp();
        _marks.Clear();
        _markAt = started;
        var dt = (float)Math.Min(delta, 0.1);
        _frames++;
        _clock += delta;
        _inStage += delta;
        _link.Pump();
        if (_quitting) return;
        if (_args.Contains("--quit") && _frames > 3) { Leave("asked to quit"); return; }

        _pads?.Step(_link, Time.GetTicksMsec());

        // The Host closes Explorer the moment a session begins, so it is only asked once our window is really showing.
        if (!_enterSent && !_noEnter && _frames > 2 && _libraryAsked && _session is { State: "desktop" })
        {
            _enterSent = true;
            _link.Send(new EnterSession(), failed: reason => Leave($"could not enter: {reason}"));
        }

        // The first frames open the window, make the letters and compile the shaders. They are reported by themselves,
        // so that what comes after describes the UI in use.
        if (!_startupReported && _frames >= StartupFrames && _session is not null)
        {
            _startupReported = true;
            ReportFrames("startup");
        }

        var stage = _stage.Stage;
        // The first start begins with the setup, once everything it asks about is known.
        if (_setupWanted && stage == Stage.Home && _libraryLoaded && _factsAsked && (!_canUpdate || _updates is not null) && _pages.AtHome && !_confirmLeave
            && _pendingLaunch is null && !_splash.Active)
        {
            _setupWanted = false;
            _pages.OpenSetup();
        }
        WatchLeaving(stage);
        if (_script is null) ReadInput(dt, stage);
        else
        {
            _script.Step(delta);
            // Saving a picture takes a second. That is the script's time, not the UI's.
            _markAt = started = Stopwatch.GetTimestamp();
        }

        if (_pendingLaunch is not null && (_pendingFor += delta) > 5)
        {
            // The Host accepted nothing in all that time. Put the home screen back and say so.
            _pendingLaunch = null;
            _splash.Return();
            _hud.Toast("The game could not be started.");
        }

        if (_scanned is { } found)
        {
            (_scanned, _media) = (null, found);
            _backdrop.Apply(_settings, found.Pictures);
            _ambience.Apply(_settings, found.Music);
            _context.MediaVersion++;
        }
        _ambience.Step(dt, Atmosphere.AmbienceWanted(stage, _pendingLaunch is not null));
        // While a real game has the screen, this window is behind it and draws nothing at all.
        SetIdle(stage == Stage.InGame && _inStage > 1.0 && _splash.Settled);
        if (_idle && !_sim) return;

        var view = GetViewportRect().Size;
        var pixelsPerUnit = view.Y > 0 ? GetWindow().Size.Y / view.Y : 1;
        _shelf.PixelsPerUnit = _splash.PixelsPerUnit = pixelsPerUnit;
        Mark("input");
        // The hidden games are in sight only in the library. Going anywhere else locks them again.
        if (_hidden.Unlocked && _pages.Section != Section.Library) _hidden.Lock();
        var homeSection = _pages.Section == Section.Home && !_pages.GameOpen;
        // What the open screen shows comes first. The home row's images wait their turn while it is not in front.
        _art.Pump(key => _splash.Wants(key) ? 0 : _pages.Priority(key) ?? (_shelf.Priority(key) is { } p ? homeSection ? p : p + 100 : null),
            key => _splash.Wants(key) || _pages.Priority(key) is not null || _shelf.InUse(key));
        Mark("art");

        var reduced = _settings.ReducedMotion;
        var launching = _pendingLaunch is not null || stage == Stage.Launching;
        var covered = _splash.Up;
        // The launch starts from the cover the user is looking at: the game page's, or the home row's.
        var fromPage = _pages.GameOpen;
        _shelf.HideFocused = (_splash.Active && !reduced && !fromPage) || _pages.HidesHomeCover;
        _pages.Game.HideCover = _splash.Active && !reduced && fromPage;
        _shelf.Away = reduced || fromPage ? 0 : _splash.Progress;
        _shelf.Shown = homeSection && !_pages.SetupOpen && !_homeMenu ? 1 : 0;
        _backdrop.Dim = stage == Stage.QuickMenu || _homeMenu ? 1 : _pages.Typing ? 0.8f : _pages.AtHome ? 0 : 0.5f;
        var colorsOf = _pages.GameOpen ? _pages.Game.GameId : _pages.Section == Section.Library ? _pages.Library.Focused?.Id ?? _shelf.Focused?.Id : _shelf.Focused?.Id;
        if (colorsOf is not null)
        {
            _shownFocus = colorsOf;
            // A real cover's colors, as soon as the cover was read; the painted cover's own until then.
            _backdrop.SetPalette(_art.PaletteOf(Artwork.CoverKey(colorsOf)) ?? CoverDesign.For(colorsOf).Palette);
        }
        UpdateText(stage, launching);
        // The home screen's text waits until the returning picture is nearly back in its card.
        _hud.HomeShown = !covered && _splash.Progress < 0.3f && stage is Stage.Home or Stage.Starting && (_shelf.Count > 0 || _libraryLoaded) ? 1 : 0;
        _hud.FocusShown = _pages.AtHome && !_homeMenu ? 1 : 0;
        if (_updateNote is not null && stage == Stage.Home && !covered && !_askUpdates)
        {
            _hud.Toast(_updateNote, 7);
            _updateNote = null;
        }
        _hud.SplashShown = covered && stage != Stage.QuickMenu ? 1 : 0;
        _hud.Busy = launching;
        if (stage != Stage.Home) _homeMenu = false;
        var menuOpen = stage == Stage.QuickMenu || _homeMenu;
        _menu.Open = menuOpen;
        if (menuOpen)
        {
            // The volume keys of a keyboard or a headset change it behind our back, so it is asked again now and then.
            if (_canSystem && _clock - _systemAskedAt > 1.5) AskSystem();
            if (_menuDirty)
            {
                _menuDirty = false;
                _menu.Model.Update(MenuState(stage == Stage.QuickMenu));
            }
            if (_homeMenu) _menu.SetContent(_product, _session is { Guarded: false } ? "Safe mode: the desktop is right behind this." : "");
        }

        Mark("text");
        _backdrop.Step(dt, reduced);
        Mark("backdrop");
        _shelf.Step(dt, view, reduced);
        Mark("shelf");
        _pages.Step(dt, view, reduced, shown: !covered || !_splash.Settled);
        _ask.StepShown(dt, reduced);
        if (_ask.Visible) _ask.Step(dt, view, reduced);
        // Its hints must stay readable above its shade.
        _hud.ZIndex = _ask.Visible ? 6 : 3;
        Mark("pages");
        if (fromPage) _splash.Step(dt, view, _pages.Game.CoverCenter, _pages.Game.CoverSize, reduced);
        else _splash.Step(dt, view, _shelf.FocusCenter, _shelf.FocusSize, reduced);
        Mark("splash");
        var metrics = new ShelfMetrics();
        // With no cards the text stands by itself, a little above the middle.
        if (_shelf.Count == 0) _hud.Step(dt, view, view.Y * 0.36f, Shelf.RowMargin);
        else _hud.Step(dt, view, view.Y * Shelf.RowHeight + metrics.CardHeight * metrics.FocusScale / 2 - metrics.FocusLift, _shelf.FocusCenter.X - _shelf.FocusSize.X / 2);
        _menu.Step(dt, view, reduced);
        Mark("hud");

        var work = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        // A frame's own work should stay far below a millisecond. One that does not says where the time went.
        if (work > SlowFrameMs) GD.Print($"slow frame {_frames}: {work:0.0} ms ({string.Join(", ", _marks.Select(m => $"{m.Name} {m.Ms:0.0}"))})");
        _stats.Add(delta, work);
        FrameMeasured?.Invoke(work, _marks);
    }

    /// <summary>For the performance script: the time the UI's own code took in each frame, in milliseconds.</summary>
    public Action<double, IReadOnlyList<(string Name, double Ms)>>? FrameMeasured { get; set; }

    private HomeGame? _describedGame;
    private long _describedAt;
    private string _described = "";

    private void UpdateText(Stage stage, bool launching)
    {
        var pad = _lastWasPad;
        var names = new Controls.Names(pad);
        string a = names.A, b = names.B, x = names.X, y = names.Y, menuKey = names.Menu;
        // The setup stands alone: no sections to go to while it is up.
        _hud.SetSections(_pages.SetupOpen ? [] : _sectionNames, _pages.Bar.Index, names.Previous, names.Next);
        if (!_pages.AtHome) _hud.SetHints(_pages.Hints(names));
        else if (_homeMenu) _hud.SetHints((a, "Choose"), (b, "Back"));
        else if (stage == Stage.Home && _session?.Notices.Contains("pointer") == true)
        {
            // Another program's window is in front and has the controller as its mouse. If this screen can be seen
            // around it, it says so, and how to get back.
            _hud.SetFocus("Another window is in front", "The left stick moves its pointer, A clicks, and pressing the right stick in opens the keyboard to write. To come back here, press the Windows key, or hold Back and Start for one second.");
            _hud.SetHints();
        }
        else if (_confirmLeave)
        {
            _hud.SetFocus("Leave to the desktop?", _session is { Guarded: false } ? "" : "Everything is put back the way it was.");
            _hud.SetHints((a, "Leave"), (b, "Stay"));
        }
        else if (_askUpdates)
        {
            _hud.SetFocus("Look for new versions automatically?",
                $"{_product} would then ask github.com for a newer version each time it starts, and install it after you leave. Nothing about you or this PC is sent. You can change your answer later.");
            _hud.SetHints((a, "Yes"), (b, "No"));
        }
        else if (_demoAsked)
        {
            _hud.SetFocus("Opening the demo", "");
            _hud.SetHints();
        }
        else if (_libraryLoaded && _shelf.Count == 0)
        {
            _hud.SetFocus("No games here yet", HomeRow.WhyEmpty(_steamHere, _canDemo));
            if (_canDemo) _hud.SetHints((a, "Open the demo"), (b, "Leave"));
            else _hud.SetHints((b, "Leave"));
        }
        else if (_shelf.Focused is { } game)
        {
            // The line under the name changes with the game and, at most, with the minute. It is not put together anew in every frame.
            var minute = System.Environment.TickCount64 / 60_000;
            if (!ReferenceEquals(_describedGame, game) || _describedAt != minute)
                (_describedGame, _describedAt, _described) = (game, minute, HomeRow.Describe(game, DateTimeOffset.Now));
            _hud.SetFocus(game.Title, _described);
            if (HomeRow.CanStart(game)) _hud.SetHints((a, game.State == "updateWaiting" ? "Update and start" : "Start"), (y, "Details"), (menuKey, "Menu"), (b, "Leave"));
            else if (game.Store == "steam") _hud.SetHints((x, "Downloads in Steam"), (y, "Details"), (menuKey, "Menu"), (b, "Leave"));
            else _hud.SetHints((y, "Details"), (menuKey, "Menu"), (b, "Leave"));
        }

        if (_splash.GameId is not { } id) return;
        var session = _session;
        var title = TitleOf(id);
        if (stage is Stage.InGame or Stage.QuickMenu)
        {
            _hud.SetSplash(title, _sim ? "This is where the game would be. Nothing real is running in the simulator." : "");
            _hud.SetSplashHints(_sim ? [(menuKey, "Quick menu")] : []);
            var note = session?.Notices.Contains("game-elevated") == true ? "Runs as administrator, so it can't be fully managed." : "Paused in the background? That is up to the game.";
            if (!_homeMenu) _menu.SetContent(title, note);
        }
        else if (launching)
        {
            var attention = session?.Attention.FirstOrDefault();
            if (session?.Notices.Contains("launcher-window") == true)
            {
                _hud.SetSplash(title, session.Notices.Contains("pointer")
                    ? "The game's launcher is waiting for you. The left stick moves the pointer, A clicks."
                    : "The game's launcher is waiting for you.");
                _hud.SetSplashHints();
            }
            else if (session?.LaunchTimedOut == true)
            {
                _hud.SetSplash(title, "This is taking longer than usual.");
                _hud.SetSplashHints((a, "Keep waiting"), (x, "Show its windows"), (b, "Cancel"));
            }
            else if (attention is not null)
            {
                _hud.SetSplash(title, $"A window may need you: {attention.Title}");
                _hud.SetSplashHints((y, "Show it"));
            }
            else
            {
                _hud.SetSplash(title, "Starting");
                _hud.SetSplashHints();
            }
        }
        if (_ask.Showing)
        {
            // The keyboard for another window covers whatever is up. Only its own hints are said.
            var keys = _ask.Hints(names);
            _hud.SetFocus("", "");
            _hud.SetSplash("", "");
            _hud.SetHints(keys);
            _hud.SetSplashHints(keys);
        }
    }

    // ----- input -----

    private bool Edge(string name, bool down)
    {
        var was = _held.GetValueOrDefault(name);
        _held[name] = down;
        return down && !was;
    }

    private void ReadInput(float dt, Stage stage)
    {
        // XInput reaches programs in the background too. This window acts only when it has focus, and never while
        // the Host uses the controller as a mouse on another window.
        // The Host says so when Windows has the keyboard somewhere else and yet nothing anyone could see stands
        // before this screen. The controller then counts all the same; the Host is busy getting the keyboard back.
        var mine = (_script is not null || DisplayServer.WindowIsFocused() || _session?.Notices.Contains("ui-alone") == true)
            && _session?.Notices.Contains("pointer") != true;
        // While text is being written, letters are letters: only controllers and a few keys that write nothing give commands.
        var typing = _pages.Typing || _ask.Showing;
        // Keys count one frame late, and not at all while a controller button moves: see PadEcho. The frame is for
        // the echo that arrives a moment before this program has seen the button itself.
        var real = _script is null || _realScript;
        var keys = !real || !_echo.Covers(_clock);
        bool Settled(string name, bool now)
        {
            var before = _keyWas.GetValueOrDefault(name);
            _keyWas[name] = now;
            return keys && (real ? now && before : now);
        }
        bool Down(StringName action) => mine & (Controls.Down(Controls.PadOnly(action)) | (Settled(action.ToString(), Controls.KeyDown(action)) && !typing));
        bool Key(Key key) => mine & typing & Settled(key.ToString(), Godot.Input.IsKeyPressed(key));
        var horizontal = (Down(Controls.Right) ? 1 : 0) - (Down(Controls.Left) ? 1 : 0);
        var vertical = (Down(Controls.Lower) ? 1 : 0) - (Down(Controls.Upper) ? 1 : 0);
        // The Guide button means the quick menu. Over a game the Host acts on it, from the controller reports, so
        // here it counts only on the home screen, or where the Host takes no such reports.
        var guide = mine && !typing && (stage == Stage.Home || _pads is null) && Controls.Down(Controls.PadOnly(Controls.Guide));
        var down = new (string Name, bool Down)[]
        {
            ("accept", Down(Controls.Accept)), ("cancel", Down(Controls.Cancel) || Key(Godot.Key.Escape)), ("x", Down(Controls.X)), ("y", Down(Controls.Y)),
            ("menu", Down(Controls.Menu) || guide || Key(Godot.Key.Enter) || Key(Godot.Key.KpEnter)), ("previous", Down(Controls.Previous)), ("next", Down(Controls.Next)),
            ("pageBack", Down(Controls.PageBack)), ("pageOn", Down(Controls.PageOn)),
        };
        if (typing != _wasTyping)
        {
            // The meaning of the keys just changed. What is held right now belongs to the old meaning and starts nothing.
            _wasTyping = typing;
            foreach (var (name, held) in down) _held[name] = held;
            (_typed, _erase, _typedBefore, _eraseBefore) = ("", 0, "", 0);
            Act(dt, stage, new Pressed(horizontal, vertical));
            return;
        }
        // What was written waits one frame as well, and is dropped when it turns out to be a controller's echo.
        var (written, erased) = !real ? (_typed, _erase) : keys ? (_typedBefore, _eraseBefore) : ("", 0);
        (_typedBefore, _eraseBefore) = !real || !keys ? ("", 0) : (_typed, _erase);
        var edges = new Dictionary<string, bool>();
        foreach (var (name, held) in down) edges[name] = Edge(name, held);
        var pressed = new Pressed(horizontal, vertical, edges["accept"], edges["cancel"], edges["x"], edges["y"], edges["menu"],
            (edges["next"] ? 1 : 0) - (edges["previous"] ? 1 : 0), (edges["pageOn"] ? 1 : 0) - (edges["pageBack"] ? 1 : 0), typing ? written : null, typing ? erased : 0);
        (_typed, _erase) = ("", 0);
        Act(dt, stage, pressed);
    }

    /// <summary>For the scripted run that presses real buttons: the same path a person's input takes.</summary>
    public void ReadRealInput(float dt)
    {
        _realScript = true;
        ReadInput(dt, _stage.Stage);
    }

    /// <summary>The scripted run sends real controller and key events, so they are judged like a person's.</summary>
    private bool _realScript;
    public bool ConfirmingLeave => _confirmLeave;
    public bool LastWasPad => _lastWasPad;

    /// <summary>One frame of input, already reduced to what was asked. The scripted run enters here as well.</summary>
    public void Act(float dt, Stage stage, in Pressed pressed)
    {
        if (_ask.Showing)
        {
            // Whatever else is up waits: the launch goes on behind the keyboard.
            _nav.Reset();
            _ask.Act(pressed, dt);
            return;
        }
        var busy = _pendingLaunch is not null || _splash.Active;
        if (stage == Stage.Home && !busy && !_pages.AtHome)
        {
            // A section, a game's page or the keyboard is in front, and the input is theirs.
            _nav.Reset();
            _pages.Act(pressed, dt);
            return;
        }
        var (horizontal, vertical, accept, cancel, x, y, menu) = (pressed.Horizontal, pressed.Vertical, pressed.Accept, pressed.Cancel, pressed.X, pressed.Y, pressed.Menu);
        if (stage == Stage.Home && !busy && _askUpdates && !_confirmLeave)
        {
            if (!accept && !cancel) return;
            // The answer goes to the Host, which stores it. Only a yes makes it look anything up.
            (_askUpdates, _updatesAsked) = (false, true);
            Play(accept ? UiSound.Move : UiSound.Back);
            _link.Send(new ChooseUpdates(accept), reply => { if (reply is UpdatesChanged updates) OnUpdates(updates); });
            _hud.Toast(accept ? "Thanks. New versions will install themselves after you leave." : "All right. Nothing will be looked up.");
            return;
        }
        if (stage == Stage.Home && !busy && _demoAsked) return;
        if (stage == Stage.Home && !busy && _homeMenu)
        {
            _nav.Reset();
            ActMenu(pressed, dt, inGame: false);
            return;
        }
        if (stage == Stage.Home && !busy)
        {
            if (menu && !_confirmLeave)
            {
                // The same menu as over a game, without the game: volume, the way to the desktop, power.
                _homeMenu = true;
                OpenMenu();
                Play(UiSound.MenuOpen);
                return;
            }
            if (pressed.Section != 0 && !_confirmLeave)
            {
                if (_pages.MoveSection(pressed.Section)) Play(UiSound.Move);
                else { Play(UiSound.Edge); Rumble(0, 0.35f, 0.06f); }
                return;
            }
            if (y && !_confirmLeave && _shelf.Focused is { } shown)
            {
                Play(UiSound.MenuOpen);
                _pages.OpenGame(shown.Id);
                return;
            }
            var steps = _nav.Update(_confirmLeave ? 0 : horizontal, dt);
            for (var i = 0; i < steps; i++)
            {
                if (_shelf.Move(horizontal)) { Play(UiSound.Move); Rumble(0.12f, 0, 0.02f); }
                else { Play(UiSound.Edge); Rumble(0, 0.35f, 0.06f); break; }
            }
            if (accept && _confirmLeave)
            {
                _confirmLeave = false;
                Play(UiSound.Back);
                ReportFrames("leaving");
                AskToLeave();
            }
            else if (accept && _shelf.Count == 0)
            {
                if (!_canDemo || !_libraryLoaded) return;
                _demoAsked = true;
                Play(UiSound.Launch);
                _link.Send(new StartDemo(), failed: _ => { _demoAsked = false; _hud.Toast("The demo could not be opened."); });
            }
            else if (accept && _shelf.Focused is { } wanted && !HomeRow.CanStart(wanted))
            {
                // The store has the game's files in its hands. Starting it now would only open the store's own waiting window.
                Play(UiSound.Edge);
                Rumble(0, 0.35f, 0.06f);
                _hud.Toast(wanted.State == "paused" ? "The download is paused in the store." : wanted.State == "uninstalling" ? "This game is being removed." : "Still downloading.");
            }
            else if (accept && _shelf.Focused is { } chosen) Launch(chosen);
            else if (x && _shelf.Focused is { Store: "steam" } stuck && !HomeRow.CanStart(stuck))
            {
                Play(UiSound.Move);
                _link.Send(new OpenInStore("steam", "downloads"));
            }
            else if (cancel)
            {
                _confirmLeave = !_confirmLeave;
                Play(_confirmLeave ? UiSound.MenuOpen : UiSound.Back);
            }
            return;
        }
        _nav.Reset();

        if (stage == Stage.Launching)
        {
            if (_session?.LaunchTimedOut == true)
            {
                if (accept) Choose("keepWaiting");
                else if (x) Choose("showWindows");
                else if (cancel) Choose("cancel");
            }
            else if (y && _session?.Attention.FirstOrDefault() is { } item) _link.Send(new ResolveAttention(item.Id, true));
        }
        else if (stage == Stage.InGame)
        {
            // On a real PC the Host's own inputs open the menu. In the simulator this key stands in for them.
            if (menu && _sim) _link.Send(new SimControl(null, "menu"));
        }
        else if (stage == Stage.QuickMenu) ActMenu(pressed, dt, inGame: true);
    }

    /// <summary>
    /// The user wants the desktop. The Host puts it back, which can take seconds; that it has begun is said at once,
    /// and if nothing comes of it, the ways that need neither this UI nor its connection are named.
    /// </summary>
    private void AskToLeave()
    {
        if (_leaveAsked is not null) return;
        (_leaveAsked, _leaveSaid) = (_clock, 0);
        _hud.Toast("Leaving to the desktop", 8);
        _link.Send(new ExitSession(), failed: _ => Leave("asked to leave"));
    }

    private void WatchLeaving(Stage stage)
    {
        if (_leaveAsked is not { } asked) return;
        var waited = _clock - asked;
        if (stage != Stage.Leaving && waited > 3 && _leaveSaid == 0)
        {
            // Three seconds and the Host has not even begun. Its own inputs do not go through this connection.
            _leaveSaid = 1;
            _hud.Toast("The way out is not answering. Hold Back and Start together for 3 seconds, or press Ctrl+Alt+Backspace.", 20);
        }
        else if (stage == Stage.Leaving && waited > 12 && _leaveSaid < 2)
        {
            _leaveSaid = 2;
            _hud.Toast("Still putting the desktop back. If it does not come: Ctrl+Shift+Esc, Run new task, explorer.exe.", 30);
        }
    }

    private void OpenMenu()
    {
        _menu.Reset();
        _menuNav.Reset();
        _volumeNav.Reset();
        _menuDirty = true;
        if (_canSystem) AskSystem();
    }

    /// <summary>What the quick menu is made from: the session, and the PC as the Host last described it.</summary>
    private QuickState MenuState(bool inGame) => new(inGame, _system?.Volume, _system?.Muted ?? false, _session?.Online ?? true,
        [.. (_session?.Attention ?? []).Select(a => new QuickAttention(a.Id, a.Title, a.Process))], _system?.Power ?? [],
        _system?.Brightness, _system?.Wifi, _system?.Bluetooth, _system?.Plans is { } plans ? [.. plans.Select(p => (p.Id, p.Name))] : null, _system?.Plan,
        _system?.Fps, _system?.LowFps, _system?.ProcessorLimit, HiddenGames: !inGame && _context.Hiding);

    private void AskSystem()
    {
        _systemAskedAt = _clock;
        _link.Send(new GetSystem(), reply => { if (reply is SystemData data && data != _system) (_system, _menuDirty) = (data, true); });
    }

    /// <summary>The quick menu has the input: over a game, or opened from the home screen.</summary>
    private void ActMenu(in Pressed pressed, float dt, bool inGame)
    {
        var model = _menu.Model;
        var steps = _menuNav.Update(pressed.Vertical, dt);
        for (var i = 0; i < steps; i++)
        {
            // On the bar, up opens the tile's panel; down has nowhere to go.
            var opened = model.OnBar;
            if (model.Move(pressed.Vertical)) { Play(opened ? UiSound.MenuOpen : UiSound.Move); Rumble(0.12f, 0, 0.02f); }
            else { Play(UiSound.Edge); Rumble(0, 0.35f, 0.06f); break; }
            if (opened) break;
        }
        if (model.OnBar)
        {
            var along = _volumeNav.Update(pressed.Horizontal, dt);
            for (var i = 0; i < along; i++)
            {
                if (model.MoveTile(pressed.Horizontal)) { Play(UiSound.Move); Rumble(0.12f, 0, 0.02f); }
                else { Play(UiSound.Edge); Rumble(0, 0.35f, 0.06f); break; }
            }
        }
        var turns = model.OnBar ? 0 : _volumeNav.Update(pressed.Horizontal, dt);
        for (var i = 0; i < turns; i++)
        {
            var kind = model.Focused?.Kind;
            if (model.Adjust(pressed.Horizontal) is not { } level) { if (kind is QuickKind.Volume or QuickKind.Brightness or QuickKind.Limit) Play(UiSound.Edge); break; }
            // Shown at once, and put right by the Host's answer if the device took another value.
            var percent = (int)Math.Round(level * 100);
            _system = kind switch
            {
                QuickKind.Brightness => _system! with { Brightness = level },
                QuickKind.Limit => _system! with { ProcessorLimit = percent },
                _ => _system! with { Volume = level, Muted = _system.Muted && level <= 0 },
            };
            _systemAskedAt = _clock;
            Request change = kind switch { QuickKind.Brightness => new SetBrightness(level), QuickKind.Limit => new SetProcessorLimit(percent), _ => new SetVolume(level) };
            _link.Send(change, reply => { if (reply is SystemData data) (_system, _menuDirty) = (data, true); },
                _ => { if (kind == QuickKind.Limit) _hud.Toast("Windows did not take that limit."); AskSystem(); });
            model.Update(MenuState(inGame));
            _menuDirty = false;
            Play(UiSound.Move);
        }
        if (pressed.Cancel || (pressed.Menu && (_sim || !inGame)))
        {
            if (pressed.Cancel && model.Back()) { Play(UiSound.Back); return; }
            CloseMenu(inGame);
            return;
        }
        if (!pressed.Accept) return;
        var action = model.Press(out var handled);
        if (!handled) { Play(UiSound.Edge); Rumble(0, 0.35f, 0.06f); return; }
        switch (action)
        {
            case null: Play(UiSound.Move); break;
            case "back": CloseMenu(inGame); break;
            case "close": Play(UiSound.Back); _link.Send(new CloseGame(false)); break;
            case "leave":
                Play(UiSound.Back);
                _homeMenu = false;
                AskToLeave();
                break;
            case "hidden":
                CloseMenu(inGame);
                OpenHiddenGames();
                break;
            case "sleep" or "restart" or "shutDown":
                Play(UiSound.Back);
                if (action == "sleep") CloseMenu(inGame);
                _link.Send(new PowerOff(action), failed: _ => _hud.Toast(action == "sleep" ? "The PC could not be put to sleep." : "That could not be done."));
                break;
            case "wifi:on" or "wifi:off" or "bluetooth:on" or "bluetooth:off":
                Play(UiSound.Move);
                var radio = action.Split(':');
                _systemAskedAt = _clock;
                _link.Send(new SetRadio(radio[0], radio[1] == "on"), reply => { if (reply is SystemData data) (_system, _menuDirty) = (data, true); },
                    _ => { _hud.Toast(radio[0] == "wifi" ? "Windows did not switch Wi-Fi." : "Windows did not switch Bluetooth."); AskSystem(); });
                break;
            case var plan when plan.StartsWith("plan:", StringComparison.Ordinal):
                Play(UiSound.Move);
                _systemAskedAt = _clock;
                _link.Send(new SetPowerPlan(plan["plan:".Length..]), reply =>
                {
                    if (reply is not SystemData data) return;
                    (_system, _menuDirty) = (data, true);
                    _hud.Toast("That power plan is in use until you leave to the desktop.");
                }, _ => { _hud.Toast("Windows did not take that power plan."); AskSystem(); });
                break;
            case var show when show.StartsWith("show:", StringComparison.Ordinal):
                Play(UiSound.Move);
                _link.Send(new ResolveAttention(show["show:".Length..], true));
                break;
        }
    }

    /// <summary>The menu's "Hidden games": asks for the PIN, then shows them in the library under their own filter.</summary>
    private void OpenHiddenGames() => _hidden.Open();

    public HiddenGames HiddenGames => _hidden;

    private void CloseMenu(bool inGame)
    {
        if (inGame) _link.Send(new ReturnToGame());
        else { _homeMenu = false; Play(UiSound.MenuClose); }
    }

    private void Choose(string choice)
    {
        Play(choice == "cancel" ? UiSound.Back : UiSound.Move);
        _link.Send(new ChooseLaunch(choice));
    }

    private void Launch(HomeGame game)
    {
        // The motion starts in this frame, not when the Host answers. If the Host says no, it simply turns around.
        (_pendingLaunch, _pendingFor) = (game.Id, 0);
        _splash.Begin(game.Id, game.Title);
        Play(UiSound.Launch);
        _backdrop.Pulse(1);
        Rumble(0.25f, 0.55f, 0.22f);
        _link.Send(new LaunchGame(game.Id), failed: reason =>
        {
            if (_pendingLaunch != game.Id) return;
            _pendingLaunch = null;
            _splash.Return();
            _hud.Toast(Texts.LaunchRefused(reason.Split(':')[0]));
        });
    }

    private void Play(UiSound sound)
    {
        var started = Stopwatch.GetTimestamp();
        _sounds.Play(sound);
        var ms = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        if (ms > 5) GD.Print($"slow sound {sound}: {ms:0.0} ms");
    }

    private void Rumble(float weak, float strong, float seconds)
    {
        if (_settings.Haptics && _lastWasPad && _padDevice >= 0) Godot.Input.StartJoyVibration(_padDevice, weak, strong, seconds);
    }

    /// <summary>
    /// While a game runs: no rendering, a slow main loop, and only the images that the way back needs. The last
    /// frame stays in the window, so the moment the game is gone the picture is already there.
    /// </summary>
    private void SetIdle(bool idle)
    {
        if (idle == _idle) return;
        _idle = idle;
        // Twenty looks a second for news from the Host are plenty, and each one costs next to nothing.
        OS.LowProcessorUsageMode = idle;
        OS.LowProcessorUsageModeSleepUsec = idle ? 50_000 : 6900;
        Engine.PhysicsTicksPerSecond = idle ? 1 : 60;
        if (!_sim) RenderingServer.RenderLoopEnabled = !idle;
        _ambience.Silence(idle);
        if (idle)
        {
            GD.Print($"idle: {_stats}");
            ReportFrames("idle");
            _art.Release(key => _splash.Wants(key) || _shelf.InUse(key) || _pages.Priority(key) is not null);
        }
        else _stats.Reset();
    }

    /// <summary>Tells the Host how smoothly the UI ran since the last report, for its log, and starts counting afresh.</summary>
    private void ReportFrames(string when)
    {
        if (_stats.Frames > 0 && !_link.Lost)
            _link.Send(new ReportFrames(when, _stats.Frames, _stats.Missed, _stats.WorstFrameMs, _stats.WorstWorkMs, _stats.AverageWorkMs, _stats.RefreshHz));
        if (when != "leaving") _stats.Reset();
    }

    public void SaveShot(string path) => GetViewport().GetTexture()?.GetImage()?.SavePng(path);
}
