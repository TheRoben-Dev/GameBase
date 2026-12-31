using App.Ui.Logic;
using Godot;

namespace App.Ui;

/// <summary>
/// Every game the stores know, installed or not, as a grid of covers. Filters stand above it; the triggers jump
/// from letter to letter. Only the covers near the screen exist as nodes, and they are reused as the grid moves.
/// </summary>
public partial class LibraryScreen : Screen
{
    private sealed class Cell
    {
        public required Card Card;
        public Spring Scale, Focus, Loaded;
        public string Key = "";
    }

    private const float Margin = 84, CardWidth = 198, CardHeight = 297, Gap = 22, RowGap = 30, GridTop = 212, Bottom = 214, FocusScale = 1.1f;
    private static readonly SpringTuning FocusTuning = new(5.5f, 1f), LoadTuning = new(3.2f, 1f);

    private readonly Action<string> _open;
    private readonly Func<string, string, Action<string?>, bool> _write;
    private readonly GridModel _grid = new();
    private readonly NavRepeat _across = new(), _down = new();
    private readonly Dictionary<int, Cell> _bound = [];
    private readonly Dictionary<string, int> _keys = [];
    private readonly Stack<Cell> _pool = new();
    private readonly List<Label> _chips = [];
    private readonly Panel _chipBar = new() { MouseFilter = MouseFilterEnum.Ignore };
    private readonly Label _sortText = Text(Styles.RowDetail), _title = Text(Styles.Heading), _meta = Text(Styles.Meta), _empty = Text(Styles.Body, wrap: true), _letter = Text(Styles.SplashTitle);
    private readonly ColorRect _veil = new() { MouseFilter = MouseFilterEnum.Ignore };
    private readonly ColorRect _footer = new() { Color = new(0.01f, 0.015f, 0.03f, FooterStrength), MouseFilter = MouseFilterEnum.Ignore };
    private readonly Control _clip = new() { ClipContents = true, MouseFilter = MouseFilterEnum.Ignore };
    private readonly Node2D _cards = new();
    private const float FooterStrength = 0.84f, ClipTop = GridTop - 36;
    private IReadOnlyList<LibraryFilter> _filters = [];
    private IReadOnlyList<HomeGame> _shown = [];
    private string _filter = LibraryView.All, _search = "";
    private LibrarySort _sort = LibrarySort.Name;
    private Spring _scroll, _chipX, _chipWidth, _letterAlpha;
    private float _time, _rested;
    private int _lastFocus = -2;
    private int _seen = -1, _columns, _chip;
    private bool _onFilters, _placed;
    private double _letterFor;

    /// <param name="open">Opens a game's page.</param>
    /// <param name="write">Opens the keyboard with a title and a starting text. The answer is null when the user gave up.</param>
    public LibraryScreen(Context context, Action<string> open, Func<string, string, Action<string?>, bool> write) : base(context)
    {
        (_open, _write) = (open, write);
        // Rows that scroll up leave under the filters, and are cut off there.
        AddChild(_clip);
        _clip.AddChild(_cards);
        var veil = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/veil.gdshader") };
        veil.SetShaderParameter("strength", FooterStrength);
        veil.SetShaderParameter("top", 0.0f);
        _veil.Material = veil;
        AddChild(_veil);
        AddChild(_footer);
        var box = new StyleBoxFlat { BgColor = new(1, 1, 1, 0.13f), BorderColor = new(1, 1, 1, 0.30f) };
        box.SetCornerRadiusAll(18);
        box.SetBorderWidthAll(1);
        _chipBar.AddThemeStyleboxOverride("panel", box);
        AddChild(_chipBar);
        foreach (var label in new[] { _sortText, _title, _meta, _empty, _letter }) AddChild(label);
        _sortText.HorizontalAlignment = HorizontalAlignment.Right;
        _letter.HorizontalAlignment = HorizontalAlignment.Center;
        _empty.HorizontalAlignment = HorizontalAlignment.Center;
    }

    public HomeGame? Focused => _shown.Count > 0 ? _shown[_grid.Focus] : null;
    public int Count => _shown.Count;
    public string Filter => _filter;
    public IReadOnlyList<LibraryFilter> Filters => _filters;
    public bool OnFilters => _onFilters;
    public string Search => _search;
    /// <summary>The game whose cover is drawn by the game page for now.</summary>
    public string? HiddenGame { get; set; }

    /// <summary>Where a game's cover is on screen right now, if it is.</summary>
    public (Vector2 Center, Vector2 Size)? CoverOf(string gameId)
    {
        foreach (var (index, cell) in _bound)
            if (_shown[index].Id == gameId) return (cell.Card.Position + Position, new Vector2(CardWidth, CardHeight) * cell.Scale.Value);
        return null;
    }


    /// <summary>Goes to the hidden games as soon as the library carries them.</summary>
    public void ShowHidden()
    {
        (_wantHidden, _search) = (true, "");
        Refresh();
    }

    private bool _wantHidden;

    private void Refresh()
    {
        _seen = Context.LibraryVersion;
        var keep = Focused?.Id;
        // With a search, the filters count what the search left.
        _filters = LibraryView.Filters(_search.Length > 0 ? LibraryView.Pick(Context.Games, LibraryView.All, _sort, _search) : [.. Context.Games]);
        if (_wantHidden && _filters.Any(f => f.Id == LibraryView.Hidden)) (_wantHidden, _filter, _onFilters) = (false, LibraryView.Hidden, false);
        if (_filters.All(f => f.Id != _filter)) _filter = LibraryView.All;
        _chip = Math.Max(0, _filters.ToList().FindIndex(f => f.Id == _filter));
        var shown = LibraryView.Pick(Context.Games, _filter, _sort, _search);
        var same = HomeRow.SameGames(shown, _shown);
        _shown = shown;
        while (_chips.Count < _filters.Count)
        {
            var chip = Text(Styles.Tab);
            AddChild(chip);
            _chips.Add(chip);
        }
        for (var i = 0; i < _chips.Count; i++)
        {
            _chips[i].Visible = i < _filters.Count;
            if (i < _filters.Count) _chips[i].Text = $"{_filters[i].Label}  {_filters[i].Count}";
        }
        if (same) return;
        // Other games, or another order: the covers are bound afresh, and the focus stays on its game if it is still there.
        foreach (var index in _bound.Keys.ToList()) Unbind(index);
        _grid.Resize(_shown.Count, Math.Max(1, _columns));
        if (keep is not null && _shown.ToList().FindIndex(g => g.Id == keep) is >= 0 and var at) _grid.FocusOn(at);
        else _grid.FocusOn(0);
    }

    public override bool Act(in Pressed pressed, float dt)
    {
        var across = _across.Update(pressed.Horizontal, dt);
        var down = _down.Update(pressed.Vertical, dt);
        if (pressed.X)
        {
            _sort = LibraryView.Next(_sort);
            Context.Play(UiSound.Move);
            Refresh();
        }
        else if (pressed.Y)
        {
            Context.Play(UiSound.MenuOpen);
            _write("Search the library", _search, text =>
            {
                if (text is null) return;
                _search = text.Trim();
                _onFilters = false;
                Refresh();
            });
        }
        else if (_onFilters)
        {
            for (var i = 0; i < across; i++)
            {
                var next = Math.Clamp(_chip + Math.Sign(pressed.Horizontal), 0, _filters.Count - 1);
                if (next == _chip) { Context.Bump(); break; }
                (_chip, _filter) = (next, _filters[next].Id);
                Context.Tick();
                Refresh();
            }
            if ((down > 0 && pressed.Vertical > 0) || pressed.Accept)
            {
                if (_shown.Count == 0) Context.Bump();
                else { _onFilters = false; Context.Tick(); }
            }
            else if (down > 0) Context.Bump();
        }
        else
        {
            for (var i = 0; i < across; i++)
            {
                if (_grid.Move(Math.Sign(pressed.Horizontal), 0)) Context.Tick();
                else { Context.Bump(); break; }
            }
            for (var i = 0; i < down; i++)
            {
                if (_grid.Move(0, Math.Sign(pressed.Vertical))) Context.Tick();
                else if (pressed.Vertical < 0) { _onFilters = true; Context.Tick(); break; }
                else { Context.Bump(); break; }
            }
            if (pressed.Page != 0 && _shown.Count > 0)
            {
                // By name the triggers go from letter to letter. In any other order they go a screen at a time.
                var to = _sort == LibrarySort.Name ? LibraryView.Jump(_shown, _grid.Focus, pressed.Page)
                    : Math.Clamp(_grid.Focus + pressed.Page * _grid.Columns * 2, 0, _shown.Count - 1);
                if (_grid.FocusOn(to))
                {
                    Context.Tick();
                    if (_sort == LibrarySort.Name) (_letter.Text, _letterFor) = (LibraryView.Letter(_shown[to].Title).ToString(), 0.7);
                }
                else Context.Bump();
            }
            if (pressed.Accept && Focused is { } game)
            {
                Context.Play(UiSound.MenuOpen);
                _open(game.Id);
            }
        }
        if (pressed.Cancel && _search.Length > 0)
        {
            // The first press of back gives the whole library back. The next one leaves the section.
            _search = "";
            Context.Play(UiSound.Back);
            Refresh();
            return true;
        }
        if (pressed.Cancel && _onFilters && _shown.Count > 0)
        {
            _onFilters = false;
            Context.Play(UiSound.Back);
            return true;
        }
        return false;
    }

    public override (string Button, string Does)[] Hints(Controls.Names names)
    {
        var hints = new List<(string, string)>();
        if (!_onFilters && _shown.Count > 0) hints.Add((names.A, "Open"));
        hints.Add((names.X, "Sort"));
        hints.Add((names.Y, "Search"));
        if (!_onFilters && _shown.Count > 0) hints.Add(($"{names.PageBack} {names.PageOn}", _sort == LibrarySort.Name ? "Next letter" : "Jump"));
        hints.Add((names.B, _search.Length > 0 ? "Clear the search" : "Home"));
        return [.. hints];
    }

    public override int? Priority(string key) => _keys.TryGetValue(key, out var index) ? Math.Abs(index - _grid.Focus) : null;

    public override void Step(float dt, Vector2 view, bool reducedMotion)
    {
        if (_seen != Context.LibraryVersion) Refresh();
        var columns = Math.Max(1, Mathf.FloorToInt((view.X - 2 * Margin + Gap) / (CardWidth + Gap)));
        if (columns != _columns)
        {
            _columns = columns;
            foreach (var index in _bound.Keys.ToList()) Unbind(index);
            _grid.Resize(_shown.Count, columns);
            _placed = false;
        }
        _time += dt;
        _rested += dt;
        var at = _onFilters ? -1 : _grid.Focus;
        if (at != _lastFocus) (_lastFocus, _rested) = (at, 0);
        const float pitch = CardHeight + RowGap;
        var visibleRows = Math.Max(1, Mathf.FloorToInt((view.Y - GridTop - Bottom + RowGap) / pitch));
        var top = _grid.Follow(visibleRows) * pitch;
        if (!_placed || reducedMotion) _scroll.SnapTo(top);
        _placed = true;
        var scroll = _scroll.Step(top, dt, SpringTuning.Snappy);
        var left = (view.X - (columns * CardWidth + (columns - 1) * Gap)) / 2;

        var firstRow = Math.Max(0, Mathf.FloorToInt(scroll / pitch) - 1);
        var lastRow = firstRow + visibleRows + 2;
        int first = firstRow * columns, last = Math.Min(_shown.Count, (lastRow + 1) * columns) - 1;
        _leaving.Clear();
        foreach (var index in _bound.Keys) if (index < first || index > last) _leaving.Add(index);
        foreach (var index in _leaving) Unbind(index);
        // Rows that are on screen are bound at once. The rows kept ready above and below it take their turn, a few
        // cards a frame, so that no frame has to set up a whole row's names.
        int firstSeen = Math.Max(0, Mathf.FloorToInt(scroll / pitch)) * columns, lastSeen = Math.Min(_shown.Count, (Mathf.FloorToInt(scroll / pitch) + visibleRows + 1) * columns) - 1;
        var spare = AheadPerFrame;
        _clip.Position = new(0, ClipTop);
        _clip.Size = new(view.X, view.Y - ClipTop);
        _cards.Position = new(0, -ClipTop);
        var (coverWidth, coverHeight) = Artwork.CoverSize(Context.PixelsPerUnit);
        for (var index = first; index <= last; index++)
        {
            var game = _shown[index];
            var focused = index == _grid.Focus && !_onFilters;
            if (!_bound.TryGetValue(index, out var cell))
            {
                if ((index < firstSeen || index > lastSeen) && spare-- <= 0) continue;
                cell = Bind(index, focused);
            }
            var card = cell.Card;
            var scale = reducedMotion ? focused ? FocusScale : 1 : cell.Scale.Step(focused ? FocusScale : 1, dt, SpringTuning.Snappy);
            if (reducedMotion) cell.Scale.SnapTo(scale);
            var focus = Mathf.Clamp(cell.Focus.Step(focused ? 1 : 0, dt, FocusTuning), 0, 1);
            if (Context.Art.Get(cell.Key) is { } texture)
            {
                if (!ReferenceEquals(card.Art, texture)) card.SetArt(texture);
                card.RealArt = Context.Art.IsReal(cell.Key);
            }
            else if (!card.HasArt) Context.Art.Want(cell.Key, game.Id, coverWidth, coverHeight, mipmaps: true);
            var loaded = Mathf.Clamp(cell.Loaded.Step(card.HasArt ? 1 : 0, dt, LoadTuning), 0, 1);
            int row = index / columns, column = index % columns;
            var center = new Vector2(left + column * (CardWidth + Gap) + CardWidth / 2, GridTop + CardHeight / 2 + row * pitch - scroll);
            card.Place(center, new Vector2(CardWidth, CardHeight) * scale, scale * CardWidth / HomeCard.CardWidth);
            card.SetProgress(game.State is "working" or "paused" ? game.Progress ?? 0 : null, game.State == "paused");
            // Games that are not on this PC stand back, so a glance tells what can be played right now.
            var shade = Math.Max((1 - focus) * 0.16f, game.Installed && HomeRow.CanStart(game) ? 0 : 0.42f * (1 - focus * 0.5f));
            var hidden = game.Id == HiddenGame;
            // A row on its way out at the top fades before it reaches the edge, so nothing is cut in half at full strength.
            var leaving = Mathf.Clamp(1 - (GridTop - (center.Y - CardHeight / 2)) / (CardHeight * 0.55f), 0, 1);
            card.Look(focus, shade, loaded, heroMix: 0, Card.Radius, hidden ? 0 : Alpha * leaving, shadow: 1, titleAlpha: 1);
            card.Life(focused && !reducedMotion ? Organic.Breath(_time, _rested) : 0, focused && !reducedMotion ? Organic.Sheen(_rested) : -1, 0);
            card.Visible = !hidden;
            card.ZIndex = focused ? 1 : 0;
        }

        // The filters, with a soft plate behind the chosen one.
        var x = left;
        for (var i = 0; i < _filters.Count && i < _chips.Count; i++)
        {
            var chip = _chips[i];
            chip.Position = new(x + 18, 136);
            chip.Modulate = new(1, 1, 1, i == _chip ? 1 : 0.55f);
            var width = chip.GetMinimumSize().X + 36;
            if (i == _chip)
            {
                if (reducedMotion || _chipWidth.Value <= 0) { _chipX.SnapTo(x); _chipWidth.SnapTo(width); }
                _chipBar.Position = new(_chipX.Step(x, dt, SpringTuning.Snappy), 128);
                _chipBar.Size = new(_chipWidth.Step(width, dt, SpringTuning.Snappy), 46 * Styles.TextScale);
            }
            x += width + 10;
        }
        _chipBar.Modulate = new(1, 1, 1, _onFilters ? 1 : 0.45f);
        if (_sortShown != (_sort, _search))
        {
            _sortShown = (_sort, _search);
            _sortText.Text = _search.Length > 0 ? $"Search: {_search}  ·  Sorted by {LibraryView.NameOf(_sort).ToLowerInvariant()}" : $"Sorted by {LibraryView.NameOf(_sort).ToLowerInvariant()}";
        }
        _sortText.Size = new(700, 46 * Styles.TextScale);
        _sortText.VerticalAlignment = VerticalAlignment.Center;
        _sortText.Position = new(view.X - left - 700, 128);

        // The focused game's name stands on a dark foot, with the next row only hinted at behind it.
        var foot = view.Y - 124 * Styles.TextScale - 86;
        _veil.Position = new(0, foot - 70);
        _veil.Size = new(view.X, 70);
        _footer.Position = new(0, foot);
        _footer.Size = new(view.X, view.Y - foot);
        var shownGame = _onFilters ? null : Focused;
        _title.Text = shownGame?.Title ?? "";
        _meta.Text = shownGame is null ? "" : HomeRow.Describe(shownGame, DateTimeOffset.Now);
        _title.Position = new(left, foot + 14);
        _meta.Position = new(left + 2, foot + 14 + 46 * Styles.TextScale);
        _empty.Visible = _shown.Count == 0;
        if (_shown.Count == 0)
        {
            _empty.Text = _search.Length > 0 ? $"No game has “{_search}” in its name." : Context.Games.Count == 0 ? "No games here yet." : "No games under this filter.";
            _empty.Size = new(view.X - 2 * Margin, 0);
            _empty.Position = new(Margin, view.Y * 0.42f);
        }

        // A jump shows the letter it landed on, large and briefly.
        _letterFor -= dt;
        var letter = Mathf.Clamp(_letterAlpha.Step(_letterFor > 0 ? 1 : 0, dt, new(5f, 1f)), 0, 1);
        _letter.Visible = letter > 0.01f;
        _letter.Modulate = new(1, 1, 1, letter * 0.9f);
        _letter.Size = new(200, 0);
        _letter.Position = new(view.X - left - 200, view.Y - 250);
    }

    /// <summary>How many cards of the rows kept ready off screen are set up in one frame.</summary>
    private const int AheadPerFrame = 2;
    private static readonly ShelfMetrics HomeCard = new();
    private readonly List<int> _leaving = [];
    private (LibrarySort Sort, string Search)? _sortShown;

    private Cell Bind(int index, bool focused)
    {
        var cell = _pool.Count > 0 ? _pool.Pop() : NewCell();
        var game = _shown[index];
        cell.Card.Bind(game.Id, game.Title);
        cell.Key = Artwork.CoverKey(game.Id);
        cell.Scale.SnapTo(focused ? FocusScale : 1);
        cell.Focus.SnapTo(focused ? 1 : 0);
        if (Context.Art.Get(cell.Key) is { } texture)
        {
            cell.Card.SetArt(texture);
            cell.Loaded.SnapTo(1);
        }
        else cell.Loaded.SnapTo(0);
        _bound[index] = cell;
        _keys[cell.Key] = index;
        return cell;
    }

    /// <summary>
    /// Gets the first screenful ready while the library is not on show, a little in each quiet frame, so that
    /// opening it makes and binds nothing.
    /// </summary>
    /// <returns>True when there was nothing left to do.</returns>
    public bool Prepare(Vector2 view)
    {
        if (_seen != Context.LibraryVersion) { Refresh(); return false; }
        var columns = Math.Max(1, Mathf.FloorToInt((view.X - 2 * Margin + Gap) / (CardWidth + Gap)));
        if (columns != _columns)
        {
            _columns = columns;
            foreach (var index in _bound.Keys.ToList()) Unbind(index);
            _grid.Resize(_shown.Count, columns);
            _placed = false;
        }
        var rows = Mathf.CeilToInt(view.Y / (CardHeight + RowGap)) + 1;
        var first = Math.Max(0, _grid.Top - 1) * columns;
        var last = Math.Min(_shown.Count, first + columns * rows) - 1;
        for (var index = first; index <= last; index++)
        {
            if (_bound.ContainsKey(index)) continue;
            Bind(index, index == _grid.Focus && !_onFilters).Card.Visible = false;
            return false;
        }
        return true;
    }

    private Cell NewCell()
    {
        var card = new Card();
        _cards.AddChild(card);
        return new() { Card = card };
    }

    private void Unbind(int index)
    {
        if (!_bound.Remove(index, out var cell)) return;
        if (_keys.TryGetValue(cell.Key, out var at) && at == index) _keys.Remove(cell.Key);
        cell.Card.Visible = false;
        cell.Card.SetArt(null);
        _pool.Push(cell);
    }
}
