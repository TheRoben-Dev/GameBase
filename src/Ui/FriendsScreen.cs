using App.Protocol;
using App.Ui.Logic;
using Godot;

namespace App.Ui;

/// <summary>
/// Friends from the stores that have them. On the left the list, with each friend's picture and state. On the
/// right the friend under the focus: who they are, what they play and whether that game is in this library, and
/// below it how many are around. Chat stays the store's business: its own window is asked for and comes in front.
/// </summary>
public partial class FriendsScreen : Screen
{
    private static readonly Color InGame = new(0.56f, 0.86f, 0.32f), Online = new(0.34f, 0.74f, 1f), Away = new(0.98f, 0.76f, 0.28f),
        Busy = new(0.96f, 0.38f, 0.36f), Offline = new(0.46f, 0.49f, 0.55f);

    private readonly Label _heading = Text(Styles.Heading), _summary = Text(Styles.Meta, wrap: true);
    private readonly NavRepeat _nav = new();
    private readonly ListView _list = new() { RowHeight = 92 };
    private readonly Action<string> _openGame;

    private readonly Panel _panel = new() { MouseFilter = MouseFilterEnum.Ignore };
    private readonly ColorRect _plate = new() { Color = new(1, 1, 1, 0.08f), MouseFilter = MouseFilterEnum.Ignore };
    private readonly TextureRect _avatar = Picture(), _cover = Picture();
    private readonly Panel _dot = new() { MouseFilter = MouseFilterEnum.Ignore };
    private readonly StyleBoxFlat _dotBox = new();
    private readonly Label _name = Text(Styles.Title), _state = Text(Styles.Body), _seen = Text(Styles.Meta, wrap: true);
    private readonly Label _caption = Text(Styles.Wordmark), _gameTitle = Text(Styles.Row, wrap: true), _gameNote = Text(Styles.RowDetail, wrap: true);
    private readonly ColorRect _line = new() { Color = new(1, 1, 1, 0.14f), MouseFilter = MouseFilterEnum.Ignore };
    private readonly (Label Number, Label Caption, ColorRect Mark)[] _counts = new (Label, Label, ColorRect)[3];

    private IReadOnlyList<FriendDto> _friends = [];
    private readonly Dictionary<string, int> _pictures = [];
    private double _age = double.MaxValue;
    private bool _asking, _answered, _again;
    private int _shownFocus = -2, _seenLibrary = -1;
    private HomeGame? _game;
    private string? _coverKey;
    private Spring _panelAlpha;

    public FriendsScreen(Context context, Action<string> openGame) : base(context)
    {
        _openGame = openGame;
        _heading.Text = "Friends";
        _list.Art = context.Art;
        var box = new StyleBoxFlat { BgColor = new(0.04f, 0.05f, 0.08f, 0.46f), BorderColor = new(1, 1, 1, 0.12f) };
        box.SetCornerRadiusAll(18);
        box.SetBorderWidthAll(1);
        _panel.AddThemeStyleboxOverride("panel", box);
        _dot.AddThemeStyleboxOverride("panel", _dotBox);
        _caption.Text = "PLAYING NOW";
        _name.ClipText = true;
        _name.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        foreach (var node in new Control[] { _heading, _summary, _list, _panel }) AddChild(node);
        foreach (var node in new Control[] { _plate, _avatar, _dot, _name, _state, _seen, _line, _caption, _cover, _gameTitle, _gameNote }) _panel.AddChild(node);
        string[] captions = ["In a game", "Around", "Offline"];
        Color[] marks = [InGame, Online, Offline];
        for (var i = 0; i < _counts.Length; i++)
        {
            _counts[i] = (Text(Styles.Title), Text(Styles.RowDetail), new() { Color = marks[i], MouseFilter = MouseFilterEnum.Ignore });
            _counts[i].Caption.Text = captions[i];
            _panel.AddChild(_counts[i].Mark);
            _panel.AddChild(_counts[i].Number);
            _panel.AddChild(_counts[i].Caption);
        }
    }

    private static TextureRect Picture() => new()
    {
        MouseFilter = MouseFilterEnum.Ignore, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale,
    };

    public bool Answered => _answered;
    public int Rows => _list.Count;
    public int FocusRow => _list.Focus;
    /// <summary>The game of the friend under the focus, when this library has it.</summary>
    public string? FocusedGame => _game?.Id;

    private static string Key(FriendDto friend) => $"avatar:{friend.Store}:{friend.Id}";

    public static Color DotOf(string status, string? gameTitle) => Texts.FriendRank(status, gameTitle) switch
    {
        0 => InGame,
        1 => Online,
        2 => status == "busy" ? Busy : Away,
        _ => Offline,
    };

    protected override void Opened()
    {
        // Friends come and go. Looking again each time the section opens is often enough, and never more than once in half a minute.
        if (_age > 30) Ask();
    }

    private void Ask()
    {
        if (_asking) return;
        (_asking, _age) = (true, 0);
        if (!_answered) _summary.Text = "Asking the store";
        Context.Link.Send(new GetFriends(), reply =>
        {
            (_asking, _answered) = (false, true);
            if (reply is not FriendsData data) { _summary.Text = "The friends list could not be fetched."; return; }
            var now = DateTimeOffset.Now;
            var focused = _list.Focus < _friends.Count ? _friends[_list.Focus] : null;
            _friends = [.. data.Friends.OrderBy(f => Texts.FriendRank(f.Status, f.GameTitle)).ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase)];
            _pictures.Clear();
            for (var i = 0; i < _friends.Count; i++)
            {
                var key = Key(_friends[i]);
                _pictures[key] = i;
                Context.Art.SetFile(key, _friends[i].AvatarFile);
            }
            _list.SetRows([.. _friends.Select(f => new ListRow(f.Name, Texts.Friend(f.Status, f.GameTitle, f.LastSeen, now), Faint: f.Status == "offline",
                Picture: Key(f), Dot: DotOf(f.Status, f.GameTitle)))]);
            // The focus stays with the friend it was on, wherever the new order puts them.
            if (focused is not null && _friends.ToList().FindIndex(f => f.Store == focused.Store && f.Id == focused.Id) is >= 0 and var at && at != _list.Focus)
                _list.Move(at - _list.Focus);
            _shownFocus = -2;
            var store = Context.Stores.FirstOrDefault(s => s.Features.Contains("friends"))?.Id ?? "steam";
            var playing = _friends.Count(f => Texts.FriendRank(f.Status, f.GameTitle) == 0);
            var around = _friends.Count(f => f.Status != "offline");
            var problem = Texts.Problem(data.Problem, store, "friends");
            _summary.Text = problem is not null ? _friends.Count > 0 ? problem + " This is what was known before." : problem
                : _friends.Count == 0 ? "No friends on this account yet."
                : around == 0 ? "Nobody is around right now." : $"{around} around, {playing} of them in a game.";
            _counts[0].Number.Text = playing.ToString();
            _counts[1].Number.Text = (around - playing).ToString();
            _counts[2].Number.Text = (_friends.Count - around).ToString();
            // Pictures that were not on this PC yet are being fetched now. One more look soon brings them in.
            if (!_again && _friends.Any(f => f.AvatarUrl is not null && f.AvatarFile is null)) (_again, _age) = (true, 54);
        }, _ => { (_asking, _answered) = (false, true); _summary.Text = "The friends list could not be fetched."; });
    }

    // Chat belongs to the store's own program, and so far only Steam has one to hand over to.
    private static bool CanChat(FriendDto friend) => friend.Store == "steam";

    private FriendDto? Focused => _list.Focus < _friends.Count ? _friends[_list.Focus] : null;

    public override bool Act(in Pressed pressed, float dt)
    {
        var steps = _nav.Update(pressed.Vertical, dt);
        for (var i = 0; i < steps; i++)
        {
            if (_list.Move(Math.Sign(pressed.Vertical))) Context.Tick();
            else { Context.Bump(); break; }
        }
        if (pressed.Accept && Focused is { } friend && CanChat(friend))
        {
            Context.Play(UiSound.Move);
            var store = Texts.StoreName(friend.Store);
            Context.Toast($"Opening {store}'s chat with {friend.Name}.", 3);
            Context.Link.Send(new OpenInStore(friend.Store, "chat", FriendId: friend.Id), failed: _ => Context.Toast($"{store}'s chat could not be opened."));
        }
        else if (pressed.Y && _game is not null)
        {
            Context.Play(UiSound.MenuOpen);
            _openGame(_game.Id);
        }
        else if (pressed.X)
        {
            Context.Play(UiSound.Move);
            Ask();
        }
        return false;
    }

    public override (string Button, string Does)[] Hints(Controls.Names names)
    {
        var hints = new List<(string, string)>();
        if (Focused is { } friend && CanChat(friend)) hints.Add((names.A, $"Chat in {Texts.StoreName(friend.Store)}"));
        if (_game is not null) hints.Add((names.Y, "Open the game"));
        hints.Add((names.X, "Look again"));
        hints.Add((names.B, "Home"));
        return [.. hints];
    }

    public override int? Priority(string key)
    {
        if (key == _coverKey) return 0;
        if (!_pictures.TryGetValue(key, out var index)) return null;
        // What is on screen comes first, and what is far from it is let go.
        var (first, end) = _list.Shown;
        return index == _list.Focus ? 0 : index >= first - 2 && index < end + 4 ? 1 + Math.Abs(index - _list.Focus) : null;
    }

    private HomeGame? GameOf(FriendDto friend) => friend.GameId is not { Length: > 0 } id || friend.Status == "offline" ? null
        : Context.Game(id) ?? Context.Game($"{friend.Store}:{id}");

    private void Show(FriendDto friend)
    {
        var playing = !string.IsNullOrWhiteSpace(friend.GameTitle) && friend.Status != "offline";
        _name.Text = friend.Name;
        _state.Text = playing ? "In a game" : Texts.Friend(friend.Status, null, null, DateTimeOffset.Now);
        _seen.Text = friend.Status == "offline" && friend.LastSeen is { } seen && seen > DateTimeOffset.UnixEpoch.AddYears(1)
            ? "Last seen " + HomeRow.Ago(DateTimeOffset.Now - seen) : $"Friend on {Texts.StoreName(friend.Store)}";
        _dotBox.BgColor = DotOf(friend.Status, friend.GameTitle);
        _game = GameOf(friend);
        _coverKey = _game is null ? null : Artwork.CoverKey(_game.Id);
        _caption.Visible = _gameTitle.Visible = _gameNote.Visible = playing;
        _gameTitle.Text = friend.GameTitle ?? "";
        _gameNote.Text = _game is null ? "Not in your library" : _game.Installed ? "In your library, installed" : "In your library, not installed";
    }

    public override void Step(float dt, Vector2 view, bool reducedMotion)
    {
        _age += dt;
        // While the section stays open, the list is brought up to date once a minute.
        if (_age > 60 && Showing) Ask();

        var s = Styles.TextScale;
        const float left = 84;
        var whole = view.X - 2 * left;
        _heading.Position = new(left, 132);
        _summary.Position = new(left + 2, 132 + 52 * s);
        _summary.Size = new(Mathf.Min(whole, 1180), 0);
        var top = 132 + (112 + (_summary.GetLineCount() - 1) * 34) * s;
        var height = Mathf.Max(92, view.Y - top - 140);
        // On a narrow or greatly enlarged screen the list has the page to itself.
        var two = _friends.Count > 0 && whole >= 1000 * Mathf.Max(1, s * 0.9f);
        var listWidth = two ? Mathf.Clamp(whole * 0.42f, 480, 760) : Mathf.Min(whole, 1180);
        _list.Step(dt, new(left - 22, top, listWidth, height), reducedMotion);

        var alpha = Mathf.Clamp(_panelAlpha.Step(two ? 1 : 0, dt, new(5f, 1f)), 0, 1);
        _panel.Visible = alpha > 0.01f;
        _panel.Modulate = new(1, 1, 1, alpha);
        if (!_panel.Visible) { (_game, _coverKey) = two ? (_game, _coverKey) : (null, null); return; }

        if (_shownFocus != _list.Focus || _seenLibrary != Context.LibraryVersion)
        {
            (_shownFocus, _seenLibrary) = (_list.Focus, Context.LibraryVersion);
            if (Focused is { } friend) Show(friend);
        }

        var x = left - 22 + listWidth + 40;
        var width = Mathf.Min(view.X - left - x, 900);
        // The panel ends where the list's last whole row ends, so both stand on one line.
        var panelHeight = Mathf.Max(_list.Size.Y, 420 * s);
        _panel.Position = new(x, top);
        _panel.Size = new(width, Mathf.Min(panelHeight, height + 40));
        const float pad = 36;
        var inner = width - pad * 2;

        var big = Mathf.Round(Mathf.Min(168 * s, inner * 0.32f));
        _plate.Position = _avatar.Position = new(pad, pad);
        _plate.Size = _avatar.Size = new(big, big);
        if (Focused is { } shown)
        {
            var texture = Context.Art.Get(Key(shown));
            if (_avatar.Texture != texture) _avatar.Texture = texture;
        }
        var textX = pad + big + 28;
        var textWidth = width - textX - pad;
        _name.Position = new(textX, pad + big * 0.5f - 62 * s);
        _name.Size = new(textWidth, 58 * s);
        var dot = Mathf.Round(16 * s);
        _dotBox.SetCornerRadiusAll((int)dot);
        _dot.Position = new(textX + 2, pad + big * 0.5f + 12 * s);
        _dot.Size = new(dot, dot);
        _state.Position = new(textX + dot + 14, pad + big * 0.5f + 2 * s);
        _seen.Position = new(textX + 2, pad + big * 0.5f + 44 * s);
        _seen.Size = new(textWidth, 0);

        var y = pad + big + 30;
        _line.Position = new(pad, y);
        _line.Size = new(inner, 1);
        y += 26;

        var playing = _caption.Visible;
        _cover.Visible = playing && _game is not null;
        if (playing)
        {
            _caption.Position = new(pad, y);
            y += 40 * s;
            var gameX = pad;
            if (_game is not null)
            {
                var (cw, ch) = Artwork.CoverSize(Context.PixelsPerUnit);
                var coverWidth = Mathf.Round(Mathf.Min(132 * s, inner * 0.3f));
                var coverHeight = Mathf.Round(coverWidth * ch / Mathf.Max(cw, 1));
                var texture = Context.Art.Get(_coverKey!);
                if (texture is null) Context.Art.Want(_coverKey!, _game.Id, cw, ch, mipmaps: true);
                if (_cover.Texture != texture) _cover.Texture = texture;
                _cover.Position = new(pad, y);
                _cover.Size = new(coverWidth, coverHeight);
                gameX = pad + coverWidth + 26;
            }
            _gameTitle.Position = new(gameX, y + (_game is null ? 0 : 8 * s));
            _gameTitle.Size = new(width - gameX - pad, 0);
            _gameNote.Position = new(gameX, _gameTitle.Position.Y + Mathf.Max(1, _gameTitle.GetLineCount()) * 38 * s + 6);
            _gameNote.Size = new(width - gameX - pad, 0);
        }

        // How many are where, along the panel's lower edge.
        var countsTop = _panel.Size.Y - pad - 96 * s;
        var room = countsTop > (playing ? y + (_game is null ? 90 : 210) * s : y);
        var each = inner / _counts.Length;
        for (var i = 0; i < _counts.Length; i++)
        {
            var (number, caption, mark) = _counts[i];
            number.Visible = caption.Visible = mark.Visible = room;
            mark.Position = new(pad + i * each, countsTop + 6 * s);
            mark.Size = new(4, 84 * s);
            number.Position = new(pad + i * each + 20, countsTop);
            caption.Position = new(pad + i * each + 22, countsTop + 60 * s);
        }
    }
}
