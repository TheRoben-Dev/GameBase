using App.Ui.Logic;
using Godot;

namespace App.Ui;

/// <summary>
/// The home row. The focused game stays at one anchor and the row slides under it. Every card follows its place
/// on a spring, so a new input bends the motion that is already under way instead of restarting it.
/// Only the cards near the screen exist as nodes; they are reused as the row moves.
/// </summary>
public partial class Shelf : Node2D
{
    private static readonly SpringTuning FocusTuning = new(5.5f, 1f);
    private static readonly SpringTuning LoadTuning = new(3.2f, 1f);

    private readonly Artwork _art;
    private readonly Dictionary<int, Card> _bound = [];
    private readonly Stack<Card> _pool = new();
    private IReadOnlyList<HomeGame> _games = [];
    private ShelfModel _model = new(0, new());
    private Spring[] _x = [], _scale = [], _focus = [], _loaded = [], _appear = [];
    private double _appearClock = -1;
    private float _rested, _time, _sinceFocus;
    private int _lastFocus = -1;
    private bool _placed;

    /// <summary>Free space between the ends of the row and the edges of the screen, and the row's height on screen.</summary>
    public const float RowMargin = 84, RowHeight = 0.455f;

    public Shelf(Artwork art) => _art = art;

    public HomeGame? Focused => _games.Count > 0 ? _games[_model.Focus] : null;
    public int FocusIndex => _model.Focus;
    public int Count => _games.Count;
    /// <summary>Where the focused card is right now. The splash starts from here and returns to here.</summary>
    public Vector2 FocusCenter { get; private set; }
    public Vector2 FocusSize { get; private set; }
    /// <summary>The focused card is drawn by the splash while this is set.</summary>
    public bool HideFocused { get; set; }
    /// <summary>0 at home, 1 when a game has the screen: the other cards step back and fade.</summary>
    public float Away { get; set; }
    public float PixelsPerUnit { get; set; } = 1;
    /// <summary>1 while the home row is the section on show, 0 while another section or a game's page is.</summary>
    public float Shown { get; set; } = 1;
    private Spring _shown = new(1);

    public void SetGames(IReadOnlyList<HomeGame> games)
    {
        var keep = Focused?.Id;
        _games = games;
        _model = new(games.Count, new());
        if (keep is not null && games.ToList().FindIndex(g => g.Id == keep) is >= 0 and var index) _model.FocusOn(index);
        (_x, _scale, _focus, _loaded, _appear) = (new Spring[games.Count], new Spring[games.Count], new Spring[games.Count], new Spring[games.Count], new Spring[games.Count]);
        for (var i = 0; i < games.Count; i++)
        {
            _scale[i].SnapTo(_model.ScaleOf(i));
            _focus[i].SnapTo(i == _model.Focus ? 1 : 0);
        }
        _placed = false;
        foreach (var index2 in _bound.Keys.ToList()) Unbind(index2);
    }

    /// <summary>The same games in the same order, with newer facts about them. Nothing moves.</summary>
    public void Refresh(IReadOnlyList<HomeGame> games)
    {
        if (games.Count != _games.Count) { SetGames(games); return; }
        _games = games;
    }

    /// <summary>Lets the cards come in, the focused one first and the others in its wake.</summary>
    public void Appear() => _appearClock = 0;

    /// <returns>False at the end of the row. The row then answers with a small bump.</returns>
    public bool Move(int delta)
    {
        if (_games.Count == 0) return false;
        if (_model.Move(delta))
        {
            _rested = 0;
            return true;
        }
        foreach (var index in _bound.Keys) _x[index].Velocity -= Math.Sign(delta) * 900;
        return false;
    }

    /// <summary>What the artwork loader should do next: the focused cover, its large image, then the neighbors outward.</summary>
    private readonly List<int> _leaving = [];

    public int? Priority(string key)
    {
        if (Focused is { } focused && key == Artwork.HeroKey(focused.Id)) return 1;
        foreach (var (index, card) in _bound)
            if (key == Artwork.CoverKey(card.GameId!)) return Math.Abs(index - _model.Focus) * 2;
        return null;
    }

    public bool InUse(string key) => Priority(key) is not null;

    public void Step(float dt, Vector2 view, bool reducedMotion)
    {
        if (_games.Count == 0) return;
        var metrics = _model.Metrics;
        var anchor = new Vector2(_model.AnchorX(view.X, RowMargin), view.Y * RowHeight);
        if (!_placed)
        {
            // The first frame with a known screen size: everything is where it belongs, nothing flies in from zero.
            _placed = true;
            for (var i = 0; i < _games.Count; i++) _x[i].SnapTo(anchor.X + _model.OffsetOf(i));
        }
        if (_appearClock >= 0) _appearClock += dt;
        _time += dt;
        _sinceFocus += dt;
        if (_model.Focus != _lastFocus) (_lastFocus, _sinceFocus) = (_model.Focus, 0);
        // Under a launch the row is on its way out, and nothing in it breathes or floats.
        var alive = reducedMotion ? 0 : 1 - Mathf.Clamp(Away * 4, 0, 1);

        // Which games are near enough to the screen to need a card. The room beyond the edges is for cards that
        // are still on their way in or out while the row moves fast.
        var reach = metrics.CardWidth * 2.5f;
        bool Near(int index) => anchor.X + _model.OffsetOf(index) is var x && x > -reach && x < view.X + reach;
        var first = _model.Focus;
        var last = _model.Focus;
        while (first > 0 && Near(first - 1)) first--;
        while (last < _games.Count - 1 && Near(last + 1)) last++;
        // All the cards this screen can ever need are made now, so that moving along the row never creates one.
        for (var spare = Mathf.CeilToInt((view.X + 2 * reach) / (metrics.CardWidth + metrics.Gap)) + 1 - _bound.Count - _pool.Count; spare > 0; spare--)
        {
            var card = NewCard();
            card.Visible = false;
            _pool.Push(card);
        }
        _leaving.Clear();
        foreach (var index in _bound.Keys) if (index < first || index > last) _leaving.Add(index);
        foreach (var index in _leaving) Unbind(index);

        var away = Mathf.Clamp(Away, 0, 1);
        var shownNow = Mathf.Clamp(_shown.Step(Shown, dt, new(4.2f, 1f)), 0, 1);
        for (var i = 0; i < _games.Count; i++)
        {
            var targetX = anchor.X + _model.OffsetOf(i);
            var focused = i == _model.Focus;
            if (i < first || i > last)
            {
                // Out of sight: be in place already when the row brings it back.
                _x[i].SnapTo(targetX);
                _scale[i].SnapTo(_model.ScaleOf(i));
                _focus[i].SnapTo(focused ? 1 : 0);
                continue;
            }
            if (!_bound.TryGetValue(i, out var card)) card = Bind(i);

            float x, scale, focus;
            if (reducedMotion)
            {
                // No travel: cards are where they belong at once, and only the highlight fades over.
                _x[i].SnapTo(targetX);
                _scale[i].SnapTo(_model.ScaleOf(i));
                (x, scale) = (targetX, _model.ScaleOf(i));
            }
            else
            {
                // Cards further from the focus follow a little later, so a move runs through the row.
                var follow = Organic.Follow(SpringTuning.Snappy, i - _model.Focus);
                x = _x[i].Step(targetX, dt, follow);
                scale = _scale[i].Step(_model.ScaleOf(i), dt, follow);
            }
            focus = Mathf.Clamp(_focus[i].Step(focused ? 1 : 0, dt, FocusTuning), 0, 1);

            var appear = 1f;
            if (_appearClock >= 0)
            {
                var due = _appearClock - Math.Abs(i - _model.Focus) * 0.045;
                appear = reducedMotion ? (due > 0 ? 1 : 0) : Mathf.Clamp(_appear[i].Step(due > 0 ? 1 : 0, dt, SpringTuning.Smooth), 0, 1.05f);
            }

            var key = Artwork.CoverKey(card.GameId!);
            if (_art.Get(key) is { } texture)
            {
                // Also when the card already shows one: a real cover may have replaced the painted one meanwhile.
                if (!ReferenceEquals(card.Art, texture)) card.SetArt(texture);
                card.RealArt = _art.IsReal(key);
            }
            else if (!card.HasArt)
            {
                {
                    // Painted for the size it has with focus, so that the largest view of it is sharp.
                    var width = Mathf.CeilToInt(metrics.CardWidth * metrics.FocusScale * PixelsPerUnit);
                    _art.Want(key, card.GameId!, width, Mathf.CeilToInt(width * metrics.CardHeight / metrics.CardWidth), mipmaps: true);
                }
            }
            var loaded = Mathf.Clamp(_loaded[i].Step(card.HasArt ? 1 : 0, dt, LoadTuning), 0, 1);

            var grown = (scale - 1) / (metrics.FocusScale - 1);
            var side = Math.Sign(i - _model.Focus);
            var breath = focused ? Organic.Breath(_time, _rested) * alive : 0;
            var afloat = focused ? 0 : Organic.Float(_time, i, _rested) * alive;
            var center = new Vector2(x + side * away * 140, anchor.Y - metrics.FocusLift * grown + (1 - appear) * 46 + afloat);
            var size = new Vector2(metrics.CardWidth, metrics.CardHeight) * (scale * (1 + 0.006f * breath));
            var hidden = focused && HideFocused;
            var opacity = hidden ? 0 : Mathf.Clamp(appear, 0, 1) * (focused ? 1 : 1 - away) * shownNow;
            card.Place(center, size, scale);
            // The focused game's name stands large under the row, so its card shows the picture alone.
            var shown = _games[i];
            card.SetProgress(shown.State is "working" or "paused" ? shown.Progress ?? 0 : null, shown.State == "paused");
            // A game the store is busy with stands back a little, like one that is out of reach for now.
            var busy = HomeRow.CanStart(shown) ? 0 : 0.30f;
            card.Look(focus, shade: Math.Max((1 - focus) * 0.22f, busy), loaded, heroMix: 0, Card.Radius, opacity, shadow: 1, titleAlpha: 1 - focus);
            card.Life(breath, focused && alive > 0 ? Organic.Sheen(_sinceFocus) : -1, reducedMotion ? 0 : Organic.Lean(_x[i].Velocity));
            card.Visible = opacity > 0.003f;
            card.ZIndex = focused ? 1 : 0;
            // What follows the focused card, the text under it and the splash, follows its place, not its breath.
            if (focused) (FocusCenter, FocusSize) = (center, new Vector2(metrics.CardWidth, metrics.CardHeight) * scale);
        }

        // The large image is only painted for a game the user stays on. Scrolling past costs nothing.
        _rested += dt;
        if (_rested > 0.15f && Focused is { } game && _art.Get(Artwork.HeroKey(game.Id)) is null)
        {
            var (width, height) = Artwork.HeroSize(view, PixelsPerUnit);
            _art.Want(Artwork.HeroKey(game.Id), game.Id, width, height, mipmaps: false);
        }
    }

    private Card Bind(int index)
    {
        var card = _pool.Count > 0 ? _pool.Pop() : NewCard();
        var game = _games[index];
        card.Bind(game.Id, game.Title);
        _bound[index] = card;
        if (_art.Get(Artwork.CoverKey(game.Id)) is { } texture)
        {
            // Already in memory: show it as it is. Only artwork that arrives late fades in.
            card.SetArt(texture);
            _loaded[index].SnapTo(1);
        }
        else _loaded[index].SnapTo(0);
        if (_appearClock < 0) _appear[index].SnapTo(1);
        return card;
    }

    private Card NewCard()
    {
        var card = new Card();
        AddChild(card);
        return card;
    }

    private void Unbind(int index)
    {
        if (!_bound.Remove(index, out var card)) return;
        card.Visible = false;
        card.SetArt(null);
        _pool.Push(card);
    }
}
