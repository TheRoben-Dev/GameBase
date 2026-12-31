using App.Protocol;
using App.Ui.Logic;
using Godot;

namespace App.Ui;

/// <summary>
/// One game: start it, install or remove it, and see what the store knows about it. The cover flies here from
/// wherever the game was picked and back again, on one spring, so the page is a part of the scene and not a new one.
/// </summary>
public partial class GamePage : Screen
{
    private enum Mode { Actions, Achievements, Removing, Options }

    private readonly Card _cover = new();
    private readonly Label _title = Text(Styles.Title), _status = Text(Styles.Meta), _facts = Text(Styles.Small), _note = Text(Styles.Meta, wrap: true);
    private readonly ListView _actions = new() { RowHeight = 64 }, _achievements = new() { RowHeight = 84 };
    private readonly NavRepeat _nav = new();
    private IReadOnlyList<GameAction> _offered = [];
    private IReadOnlyList<GameOption> _options = [];
    private readonly Func<string, string, Action<string?>, bool> _write;
    private Func<(Vector2 Center, Vector2 Size)?> _from = () => null;
    private (Vector2 Center, Vector2 Size) _lastFrom;
    private HomeGame? _game;
    private AchievementsData? _earned;
    private Mode _mode;
    private Mode? _shownMode;
    private Spring _open, _loaded, _listAlpha;
    private string _key = "";
    private int _asked;

    /// <param name="write">Opens the keyboard: title, starting text, and what to do with the answer.</param>
    public GamePage(Context context, Func<string, string, Action<string?>, bool> write) : base(context)
    {
        _write = write;
        AddChild(_title);
        AddChild(_status);
        AddChild(_facts);
        AddChild(_note);
        AddChild(_actions);
        AddChild(_achievements);
        _title.ClipText = true;
        _title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
    }

    /// <summary>The cover belongs to the scene, not to the page: it is still on its way back when the page has faded.</summary>
    public Card Cover => _cover;
    public string? GameId => _game?.Id;
    public bool InAchievements => _mode == Mode.Achievements;
    public int AchievementCount => _earned?.Achievements.Count ?? -1;
    public IReadOnlyList<GameAction> Offered => _offered;
    public bool InOptions => _mode == Mode.Options;
    public IReadOnlyList<GameOption> Options => _options;
    public GameOption? FocusedOption => _mode == Mode.Options && _actions.Focus < _options.Count ? _options[_actions.Focus] : null;
    /// <summary>0 while the cover is where it came from, 1 when it stands on the page.</summary>
    public float Progress => Mathf.Clamp(_open.Value, 0, 1);
    /// <summary>Where the cover is right now. The launch transition starts from here.</summary>
    public Vector2 CoverCenter { get; private set; }
    public Vector2 CoverSize { get; private set; }
    /// <summary>The launch transition draws the cover itself while this is set.</summary>
    public bool HideCover { get; set; }

    /// <param name="from">Where the game's cover is on the screen below, asked every frame because that screen may still be moving.</param>
    public void Open(string gameId, Func<(Vector2 Center, Vector2 Size)?> from)
    {
        if (Context.Game(gameId) is not { } game) return;
        (_game, _from, _mode, _earned) = (game, from, Mode.Actions, null);
        _key = Artwork.CoverKey(gameId);
        _cover.Bind(game.Id, game.Title);
        _loaded.SnapTo(0);
        if (Context.Art.Get(_key) is { } texture)
        {
            _cover.SetArt(texture);
            _loaded.SnapTo(1);
        }
        _actions.Reset();
        _achievements.Reset();
        _listAlpha.SnapTo(0);
        Fill();
        Show(true);
    }

    public void Close()
    {
        Show(false);
        _asked++;
    }

    private void Fill()
    {
        if (_game is null) return;
        // The library may have newer facts: a download that moved on, or a game that is installed now.
        _game = Context.Game(_game.Id) ?? _game;
        var offered = GameActions.For(_game, Context.FeaturesOf(_game.Store), Context.Choices);
        if (_mode == Mode.Options)
        {
            var options = GameOptions.For(_game, Context.Collections);
            if (!options.SequenceEqual(_options) || _shownMode != _mode)
            {
                _options = options;
                _actions.SetRows([.. options.Select(o => new ListRow(o.Label, null, o.Value))]);
            }
            _offered = offered;
        }
        else if (!offered.SequenceEqual(_offered) || _shownMode != _mode || _actions.Count != (_mode == Mode.Removing ? 2 : offered.Count))
        {
            _offered = offered;
            _actions.SetRows(_mode == Mode.Removing ? [new("Keep it"), new("Remove it from this PC")] : [.. offered.Select(a => new ListRow(a.Label))]);
        }
        _shownMode = _mode;
        _title.Text = _game.Title;
        _status.Text = HomeRow.Describe(_game, DateTimeOffset.Now);
        var facts = new List<string> { Texts.StoreLabel(_game.Store) };
        if (_game.Installed && Texts.Size(_game.SizeBytes) is { Length: > 0 } size) facts.Add($"{size} on this PC");
        if (_earned is { Achievements.Count: > 0 } earned) facts.Add($"Achievements: {earned.Achievements.Count(a => a.Unlocked)} of {earned.Achievements.Count}");
        _facts.Text = string.Join("  ·  ", facts);
    }

    private void AskAchievements()
    {
        if (_game is null) return;
        var asked = ++_asked;
        var id = _game.Id;
        _earned = null;
        _achievements.SetRows([]);
        _note.Text = "Asking the store";
        Context.Link.Send(new GetAchievements(id), reply =>
        {
            // The answer may come after the page was closed or shows another game.
            if (asked != _asked || _game?.Id != id) return;
            if (reply is not AchievementsData data) { _note.Text = "The achievements could not be fetched."; return; }
            _earned = data;
            // Earned ones first, the newest at the top. Then the ones still to get, as the store orders them.
            var rows = data.Achievements.OrderByDescending(a => a.Unlocked).ThenByDescending(a => a.UnlockedAt ?? DateTimeOffset.MinValue)
                .Select(a => new ListRow(a.Name, a.Hidden && !a.Unlocked && string.IsNullOrWhiteSpace(a.Description) ? "Hidden until it is earned" : a.Description ?? "",
                    a.Unlocked ? a.UnlockedAt is { } at && at > DateTimeOffset.UnixEpoch.AddYears(1) ? "Earned " + HomeRow.Ago(DateTimeOffset.Now - at) : "Earned" : null, Faint: !a.Unlocked)).ToList();
            _achievements.SetRows(rows);
            var problem = Texts.Problem(data.Problem, _game.Store, "achievements");
            _note.Text = problem is not null ? rows.Count > 0 ? problem + " This is what was known before." : problem
                : Texts.Achievements(data.Achievements.Count(a => a.Unlocked), data.Achievements.Count);
            Fill();
        }, _ => { if (asked == _asked) _note.Text = "The achievements could not be fetched."; });
    }

    public override bool Act(in Pressed pressed, float dt)
    {
        if (_game is not { } game) return false;
        var list = _mode == Mode.Achievements ? _achievements : _actions;
        var steps = _nav.Update(pressed.Vertical, dt);
        for (var i = 0; i < steps; i++)
        {
            if (list.Move(Math.Sign(pressed.Vertical))) Context.Tick();
            else { Context.Bump(); break; }
        }
        if (pressed.Cancel && _mode != Mode.Actions)
        {
            if (_mode is Mode.Options or Mode.Removing) _actions.Reset();
            _mode = Mode.Actions;
            _asked++;
            Context.Play(UiSound.Back);
            Fill();
            return true;
        }
        if (!pressed.Accept || _mode == Mode.Achievements) return false;
        if (_mode == Mode.Options)
        {
            if (FocusedOption is { } option) Choose(game, option);
            return false;
        }
        if (_mode == Mode.Removing)
        {
            var remove = _actions.Focus == 1;
            _mode = Mode.Actions;
            _actions.Reset();
            Fill();
            if (!remove) { Context.Play(UiSound.Back); return false; }
            Context.Play(UiSound.Move);
            Context.Link.Send(new UninstallGame(game.Id), _ => Context.Toast($"{Capital(Texts.StoreName(game.Store))} was asked to remove it."),
                _ => Context.Toast("It could not be removed. Is the game still running?"));
            return false;
        }
        if (_actions.Focus >= _offered.Count) return false;
        switch (_offered[_actions.Focus].Id)
        {
            case GameActions.Start:
                Context.Launch(game);
                break;
            case GameActions.Install:
                Context.Play(UiSound.Move);
                Context.Link.Send(new InstallGame(game.Id), _ => Context.Toast($"{Capital(Texts.StoreName(game.Store))} was asked to install it. It may ask you where to put it."),
                    _ => Context.Toast($"{Capital(Texts.StoreName(game.Store))} did not take the request. Is it installed and signed in?"));
                break;
            case GameActions.Downloads:
                Context.Play(UiSound.Move);
                Context.Link.Send(new OpenInStore(game.Store, "downloads"));
                break;
            case GameActions.StorePage or GameActions.Hub:
                Context.Play(UiSound.Move);
                Context.Link.Send(new OpenInStore(game.Store, _offered[_actions.Focus].Id, game.Id), failed: _ => Context.Toast("That could not be opened."));
                break;
            case GameActions.Achievements:
                _mode = Mode.Achievements;
                Context.Play(UiSound.MenuOpen);
                AskAchievements();
                break;
            case GameActions.Options:
                _mode = Mode.Options;
                Context.Play(UiSound.MenuOpen);
                _actions.Reset();
                Fill();
                break;
            case GameActions.Remove:
                _mode = Mode.Removing;
                Context.Play(UiSound.MenuOpen);
                _actions.Reset();
                Fill();
                break;
        }
        return false;
    }

    private void Choose(HomeGame game, GameOption option)
    {
        Context.Play(UiSound.Move);
        void Failed(string _) => Context.Toast("That could not be saved.");
        if (option.Id == GameOptions.KeepShell) Context.Link.Send(new SetGameOption(game.Id, "keepShell", !game.KeepShell), failed: Failed);
        else if (option.Id == GameOptions.New)
        {
            _write("Name of the new collection", "", name =>
            {
                if (string.IsNullOrWhiteSpace(name)) return;
                Context.Link.Send(new SetGameCollection(game.Id, name.Trim(), true), failed: _ => Context.Toast("That name can't be used. It may have up to 40 letters."));
            });
        }
        else if (option.Id.StartsWith(LibraryView.CollectionPrefix, StringComparison.Ordinal))
        {
            var name = option.Id[LibraryView.CollectionPrefix.Length..];
            Context.Link.Send(new SetGameCollection(game.Id, name, !game.In(name)), failed: Failed);
        }
    }

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    public override (string Button, string Does)[] Hints(Controls.Names names) => _mode switch
    {
        Mode.Achievements => [(names.B, "Back")],
        Mode.Removing => [(names.A, "Choose"), (names.B, "Keep it")],
        Mode.Options => [(names.A, FocusedOption?.Id == GameOptions.New ? "Name it" : "Change"), (names.B, "Back")],
        _ => [(names.A, "Choose"), (names.B, "Back")],
    };

    public override int? Priority(string key) => key == _key && (Showing || Visible) ? 0 : null;

    public override void Step(float dt, Vector2 view, bool reducedMotion)
    {
        if (_game is null) return;
        Fill();
        var metrics = new ShelfMetrics();
        var size = new Vector2(metrics.CardWidth, metrics.CardHeight) * metrics.FocusScale;
        const float left = 84;
        var home = new Vector2(left + size.X / 2, 190 + size.Y / 2);
        if (_from() is { } from) _lastFrom = from;
        else if (_lastFrom.Size == default) _lastFrom = (home, size * 0.92f);
        var open = reducedMotion ? Showing ? 1 : 0 : _open.Step(Showing ? 1 : 0, dt, SpringTuning.Smooth);
        if (reducedMotion) _open.SnapTo(open);
        (CoverCenter, CoverSize) = (_lastFrom.Center.Lerp(home, open), _lastFrom.Size.Lerp(size, open));

        if (Context.Art.Get(_key) is { } texture)
        {
            if (!ReferenceEquals(_cover.Art, texture)) _cover.SetArt(texture);
            _cover.RealArt = Context.Art.IsReal(_key);
        }
        else if (!_cover.HasArt)
        {
            var (width, height) = Artwork.CoverSize(Context.PixelsPerUnit);
            Context.Art.Want(_key, _game.Id, width, height, mipmaps: true);
        }
        var loaded = Mathf.Clamp(_loaded.Step(_cover.HasArt ? 1 : 0, dt, new(3.2f, 1f)), 0, 1);
        _cover.Place(CoverCenter, CoverSize, CoverSize.X / metrics.CardWidth);
        _cover.SetProgress(_game.State is "working" or "paused" ? _game.Progress ?? 0 : null, _game.State == "paused");
        // With reduced motion the cover does not travel, so it fades with the page instead.
        _cover.Look(focus: 0, shade: 0, loaded, heroMix: 0, Card.Radius, HideCover ? 0 : reducedMotion ? Alpha : 1, shadow: 1, titleAlpha: 1);
        _cover.Visible = !HideCover && (open > 0.002f || Showing);

        var x = left + size.X + 70;
        var width2 = Mathf.Min(view.X - x - left, 1180);
        _title.Position = new(x, 184);
        _title.Size = new(width2, 0);
        _status.Position = new(x + 2, 184 + 66 * Styles.TextScale);
        _facts.Position = new(x + 2, 184 + 108 * Styles.TextScale);
        var top = 184 + 176 * Styles.TextScale;
        var room = new Rect2(x - 22, top, Mathf.Min(width2, 620), Mathf.Max(64, view.Y - top - 150));
        var showAchievements = _mode == Mode.Achievements;
        var mix = Mathf.Clamp(_listAlpha.Step(showAchievements ? 1 : 0, dt, new(5f, 1f)), 0, 1);
        _actions.Active = !showAchievements;
        _actions.Modulate = new(1, 1, 1, 1 - mix);
        _actions.Visible = mix < 0.99f;
        if (_actions.Visible) _actions.Step(dt, room, reducedMotion);
        _achievements.Visible = mix > 0.01f;
        _achievements.Modulate = new(1, 1, 1, mix);
        var explaining = _mode == Mode.Options && !showAchievements;
        _note.Visible = _achievements.Visible || explaining;
        _note.Modulate = new(1, 1, 1, explaining ? 1 - mix : mix);
        if (explaining)
        {
            // What the focused row does, under the rows.
            var about = FocusedOption?.About ?? "";
            if (_note.Text != about) _note.Text = about;
            var rowHeight = _actions.RowHeight * Styles.TextScale;
            _note.Position = new(x + 2, top + Mathf.Min(_options.Count, Mathf.Floor(room.Size.Y / rowHeight)) * rowHeight + 18);
            _note.Size = new(Mathf.Min(width2, 760), 0);
        }
        if (_achievements.Visible)
        {
            _note.Position = new(x + 2, top);
            _note.Size = new(width2, 0);
            var listTop = top + 58 * Styles.TextScale + (_note.GetLineCount() - 1) * 34 * Styles.TextScale;
            _achievements.Step(dt, new(x - 22, listTop, width2, Mathf.Max(84, view.Y - listTop - 140)), reducedMotion);
        }
    }
}
