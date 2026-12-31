using App.Ui.Logic;
using Godot;

namespace App.Ui;

/// <summary>
/// Everything beside the home row: the sections of the top bar, the game page that opens over them, and the
/// keyboard over that. It decides who gets the input and who is on screen; the screens do the rest.
/// </summary>
public partial class Pages : Control
{
    private readonly Context _context;
    private readonly Dictionary<Section, Screen> _screens = [];
    private readonly LibraryScreen _library;
    private readonly GamePage _game;
    private readonly Keyboard _keys;
    private readonly SettingsScreen _settings;
    private readonly SetupScreen _setup;
    private Func<(Vector2 Center, Vector2 Size)?> _homeCover = () => null;
    private bool _gameFromHome;
    private int _libraryLaidOut = -1;

    /// <param name="setupState">What the first-time setup needs to know to choose its steps.</param>
    /// <param name="setupDone">The setup was seen to its end.</param>
    public Pages(Context context, Func<SetupState> setupState, Action setupDone)
    {
        _context = context;
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
        _screens[Section.Library] = _library = new(context, OpenGame, Write);
        _screens[Section.Friends] = new FriendsScreen(context, OpenGame);
        _screens[Section.Downloads] = new DownloadsScreen(context, OpenGame);
        _screens[Section.Settings] = _settings = new(context, Write, () => _setup!.Show(true));
        foreach (var screen in _screens.Values) AddChild(screen);
        AddChild(_game = new(context, Write, () => _game!.Close()));
        AddChild(_game.Cover);
        _game.Cover.Visible = false;
        AddChild(_setup = new(context, setupState, Write, () => { _setup!.Show(false); setupDone(); }));
        AddChild(_keys = new(context) { ZIndex = 1 });
    }

    public SectionBar Bar { get; } = new();
    public Section Section => Bar.Current;
    public GamePage Game => _game;
    public LibraryScreen Library => _library;
    public Keyboard Keys => _keys;
    public SettingsScreen Settings => _settings;
    public SetupScreen Setup => _setup;
    public bool SetupOpen => _setup.Showing;
    public void OpenSetup() => _setup.Show(true);
    public Screen? Screen(Section section) => _screens.GetValueOrDefault(section);
    public bool GameOpen => _game.Showing;
    /// <summary>True while text is being written, when a key is a letter and not a command.</summary>
    public bool Typing => _keys.Showing;
    /// <summary>True while the home row is what the user looks at and steers.</summary>
    public bool AtHome => Bar.Current == Section.Home && !_game.Showing && !_keys.Showing && !_setup.Showing;
    /// <summary>True while the next controller button is taken as a choice of button, and means nothing else.</summary>
    public bool Capturing => _settings.Capturing && !_setup.Showing && !_keys.Showing && Bar.Current == Section.Settings;
    /// <summary>The home row's focused card is drawn by the game page while its cover travels from or to it.</summary>
    public bool HidesHomeCover => _gameFromHome && (_game.Showing || _game.Progress > 0.002f);

    /// <summary>Where the home row's focused cover is, for a game page that opens from there.</summary>
    public void SetHomeCover(Func<(Vector2 Center, Vector2 Size)?> where) => _homeCover = where;

    public void OpenGame(string gameId)
    {
        _gameFromHome = Bar.Current == Section.Home;
        _game.Open(gameId, Bar.Current switch
        {
            Section.Home => _homeCover,
            Section.Library => () => _library.CoverOf(gameId),
            _ => () => null,
        });
    }

    public bool Write(string title, string start, Action<string?> done) => Write(title, start, done, secret: false, maxLength: 64);

    public bool Write(string title, string start, Action<string?> done, bool secret, int maxLength)
    {
        _keys.Begin(title, start, done, secret, maxLength);
        return true;
    }

    /// <summary>Goes to the section on the left or right. False at the end of the bar.</summary>
    public bool MoveSection(int delta)
    {
        var before = Bar.Current;
        if (!Bar.Move(delta)) return false;
        Switch(before, Math.Sign(delta));
        return true;
    }

    public bool OpenSection(Section section)
    {
        var before = Bar.Current;
        var side = Bar.Sections.ToList().IndexOf(section) > Bar.Index ? 1 : -1;
        if (!Bar.Open(section)) return false;
        Switch(before, side);
        return true;
    }

    private void Switch(Section before, int side)
    {
        // The old screen leaves the way the new one comes, like one strip that is pulled along.
        if (_screens.TryGetValue(before, out var old)) old.Show(false, -side);
        if (_screens.TryGetValue(Bar.Current, out var next)) next.Show(true, side);
    }

    /// <summary>Input for whatever is on top. Only called while the home row does not have it.</summary>
    public void Act(in Pressed pressed, float dt)
    {
        if (_keys.Showing) { _keys.Act(pressed, dt); return; }
        if (_setup.Showing) { _setup.Act(pressed, dt); return; }
        if (_game.Showing)
        {
            if (!_game.Act(pressed, dt) && pressed.Cancel)
            {
                _context.Play(UiSound.Back);
                _game.Close();
            }
            return;
        }
        if (pressed.Section != 0)
        {
            if (MoveSection(pressed.Section)) _context.Play(UiSound.Move);
            else _context.Bump();
            return;
        }
        if (_screens.TryGetValue(Bar.Current, out var screen) && !screen.Act(pressed, dt) && pressed.Cancel)
        {
            _context.Play(UiSound.Back);
            OpenSection(Section.Home);
        }
    }

    public (string Button, string Does)[] Hints(Controls.Names names) =>
        _keys.Showing ? _keys.Hints(names) : _setup.Showing ? _setup.Hints(names) : _game.Showing ? _game.Hints(names) : _screens.TryGetValue(Bar.Current, out var screen) ? screen.Hints(names) : [];

    public int? Priority(string key)
    {
        if (_game.Priority(key) is { } first) return first;
        return _screens.TryGetValue(Bar.Current, out var screen) && screen.Visible ? screen.Priority(key) is { } p ? p + 1 : null : null;
    }

    /// <param name="shown">False while a launch or a running game covers everything: the screens stay as they are, unseen.</param>
    public void Step(float dt, Vector2 view, bool reducedMotion, bool shown)
    {
        Visible = shown || _game.Cover.Visible;
        _library.HiddenGame = !_gameFromHome && (_game.Showing || _game.Progress > 0.002f) ? _game.GameId : null;
        foreach (var (section, screen) in _screens)
        {
            // A game's page stands alone: the section under it steps aside and comes back when the page closes.
            var wanted = section == Bar.Current && !_game.Showing;
            if (wanted != screen.Showing) screen.Show(wanted);
            screen.StepShown(dt, reducedMotion);
            if (screen.Visible) screen.Step(dt, view, reducedMotion);
        }
        _game.StepShown(dt, reducedMotion);
        // The cover is still on its way back for a moment after the page itself has faded.
        if (_game.Visible || _game.Progress > 0.002f) _game.Step(dt, view, reducedMotion);
        else _game.Cover.Visible = false;
        // Once the library's first screenful is bound, it is laid out one time unseen, so that showing it only fades it in.
        if (_library.Visible) _libraryLaidOut = -1;
        else if (_library.Prepare(view) && _libraryLaidOut != _context.LibraryVersion)
        {
            _libraryLaidOut = _context.LibraryVersion;
            _library.Step(0, view, reducedMotion);
        }
        _setup.StepShown(dt, reducedMotion);
        if (_setup.Visible) _setup.Step(dt, view, reducedMotion);
        _keys.StepShown(dt, reducedMotion);
        if (_keys.Visible) _keys.Step(dt, view, reducedMotion);
    }
}
