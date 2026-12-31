using App.Ui.Logic;
using Godot;

namespace App.Ui;

/// <summary>
/// The menu over a running game, and the same one from the home screen: a bar of tiles along the bottom of the
/// screen, and above the chosen tile a panel with its rows. What it shows is decided by <see cref="QuickMenuModel"/>;
/// this class only draws it and moves it.
/// </summary>
public partial class QuickMenu : Control
{
    private const int MaxRows = 12, MaxTiles = 10;
    private const float TileSize = 108, TileGap = 26, PanelWidth = 660, Pad = 30;
    private readonly ColorRect _shade = new() { Color = new(0.01f, 0.015f, 0.03f, 0.72f), MouseFilter = MouseFilterEnum.Ignore };
    private readonly Label _game = new() { LabelSettings = Styles.Title, MouseFilter = MouseFilterEnum.Ignore };
    private readonly Label _note = new() { LabelSettings = Styles.Meta, MouseFilter = MouseFilterEnum.Ignore };
    private readonly List<QuickTileView> _tiles = [];
    private readonly Spring[] _tileScale = new Spring[MaxTiles], _tileGlow = new Spring[MaxTiles];
    private readonly Label _tileName = new() { LabelSettings = Styles.Tab, MouseFilter = MouseFilterEnum.Ignore, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly Label _tileValue = new() { LabelSettings = Styles.RowDetail, MouseFilter = MouseFilterEnum.Ignore, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly Control _panel = new() { MouseFilter = MouseFilterEnum.Ignore };
    private readonly Panel _plate = new() { MouseFilter = MouseFilterEnum.Ignore };
    private readonly Panel _bar = new() { MouseFilter = MouseFilterEnum.Ignore };
    private readonly Label _heading = new() { LabelSettings = Styles.Heading, MouseFilter = MouseFilterEnum.Ignore, ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
    private readonly Label _panelNote = new() { LabelSettings = Styles.RowDetail, MouseFilter = MouseFilterEnum.Ignore, AutowrapMode = TextServer.AutowrapMode.WordSmart };
    private readonly List<(Label Label, Label Value, ColorRect Track, ColorRect Fill)> _rows = [];
    private readonly float[] _level = new float[MaxRows];
    private IReadOnlyList<QuickItem> _shown = [];
    private IReadOnlyList<QuickTile> _shownTiles = [];
    // What the labels show, remembered here: reading a label's text back from the engine makes a new string each time.
    private string _titleShown = "", _noteShown = "", _headingShown = "", _panelNoteShown = "", _nameShown = "", _valueShown = "";
    private readonly string[] _valueText = new string[MaxRows];
    private Spring _alpha, _barY, _panelAlpha, _panelX, _nameX;
    private bool _placed, _panelPlaced;
    private int _shownSelected = -1, _focusedTile = -1;
    private float _time, _rested;

    public bool Open { get; set; }
    public QuickMenuModel Model { get; } = new();

    public QuickMenu()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
        _shade.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(_shade);
        AddChild(_game);
        AddChild(_note);
        // Everything exists from the start, so that opening the menu or a window turning up creates nothing.
        for (var i = 0; i < MaxTiles; i++)
        {
            var tile = new QuickTileView { Visible = false, Size = new(TileSize, TileSize), PivotOffset = new(TileSize / 2, TileSize / 2) };
            AddChild(tile);
            _tiles.Add(tile);
            _tileScale[i] = new(1);
        }
        AddChild(_tileName);
        AddChild(_tileValue);

        AddChild(_panel);
        var plate = new StyleBoxFlat { BgColor = new(0.05f, 0.06f, 0.09f, 0.88f), BorderColor = new(1, 1, 1, 0.16f) };
        plate.SetCornerRadiusAll(24);
        plate.SetBorderWidthAll(1);
        _plate.AddThemeStyleboxOverride("panel", plate);
        _panel.AddChild(_plate);
        var box = new StyleBoxFlat { BgColor = new(1, 1, 1, 0.13f), BorderColor = new(1, 1, 1, 0.30f) };
        box.SetCornerRadiusAll(12);
        box.SetBorderWidthAll(1);
        _bar.AddThemeStyleboxOverride("panel", box);
        _panel.AddChild(_bar);
        _panel.AddChild(_heading);
        _panel.AddChild(_panelNote);
        for (var i = 0; i < MaxRows; i++)
        {
            var label = new Label { LabelSettings = Styles.Body, MouseFilter = MouseFilterEnum.Ignore, Visible = false, ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis, VerticalAlignment = VerticalAlignment.Center };
            var value = new Label { LabelSettings = Styles.Meta, MouseFilter = MouseFilterEnum.Ignore, Visible = false, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            var track = new ColorRect { Color = new(1, 1, 1, 0.18f), MouseFilter = MouseFilterEnum.Ignore, Visible = false };
            var fill = new ColorRect { Color = new(1, 1, 1, 0.92f), MouseFilter = MouseFilterEnum.Ignore, Visible = false };
            _panel.AddChild(label);
            _panel.AddChild(value);
            _panel.AddChild(track);
            _panel.AddChild(fill);
            _rows.Add((label, value, track, fill));
            _valueText[i] = "";
        }
        _panel.Modulate = Colors.Transparent;
        Modulate = Colors.Transparent;
        Visible = false;
    }

    private static void Say(Label label, ref string shown, string text)
    {
        if (shown == text) return;
        shown = text;
        label.Text = text;
    }

    public void SetContent(string title, string note)
    {
        Say(_game, ref _titleShown, title);
        Say(_note, ref _noteShown, note);
        var tiles = Model.Tiles;
        if (!ReferenceEquals(tiles, _shownTiles))
        {
            _shownTiles = tiles;
            for (var i = 0; i < _tiles.Count; i++)
            {
                _tiles[i].Visible = i < tiles.Count;
                if (i < tiles.Count) _tiles[i].Show(tiles[i].Icon, tiles[i].Alert);
            }
            _focusedTile = -1;
        }
        var items = Model.Items;
        if (ReferenceEquals(items, _shown)) return;
        // While the panel fades out its last rows stay as they were.
        if (items.Count == 0) return;
        _shown = items;
        Say(_heading, ref _headingShown, Model.Heading);
        Say(_panelNote, ref _panelNoteShown, Model.Note ?? "");
        for (var i = 0; i < _rows.Count; i++)
        {
            var (label, value, track, fill) = _rows[i];
            var there = i < items.Count;
            label.Visible = there;
            value.Visible = there && items[i].Value.Length > 0;
            track.Visible = fill.Visible = there && Model.Level(items[i]) is not null;
            if (!there) continue;
            label.Text = items[i].Label;
        }
        _shownSelected = -1;
    }

    public void Reset()
    {
        Model.Reset();
        _placed = _panelPlaced = false;
        _shown = [];
        _rested = 0;
    }

    public void Step(float dt, Vector2 view, bool reducedMotion)
    {
        var alpha = Mathf.Clamp(_alpha.Step(Open ? 1 : 0, dt, new(4.5f, 1f)), 0, 1);
        Modulate = new(1, 1, 1, alpha);
        Visible = alpha > 0.004f;
        if (!Visible) return;
        _time += dt;
        _rested += dt;

        _game.Position = new(140, 168 * Styles.TextScale);
        _note.Position = new(140, 236 * Styles.TextScale);

        // The bar: centered, a little above the bottom edge, where a thumb expects it on a TV.
        var tiles = _shownTiles;
        var count = Math.Min(tiles.Count, _tiles.Count);
        var focused = Math.Min(Model.Tile, Math.Max(0, count - 1));
        var onBar = Model.OnBar;
        var step = TileSize + TileGap;
        // A bar too wide for the screen gets narrower gaps instead of leaving it.
        if (count > 1 && count * step - TileGap > view.X - 160) step = (view.X - 160 - TileSize) / (count - 1);
        var rowLeft = (view.X - ((count - 1) * step + TileSize)) / 2;
        var rowTop = view.Y - 150 - TileSize - 64 * Styles.TextScale;
        if (focused != _focusedTile) { _focusedTile = focused; _rested = 0; }
        var breath = reducedMotion ? 0 : Organic.Breath(_time, _rested);
        for (var i = 0; i < count; i++)
        {
            var tile = _tiles[i];
            var isFocus = i == focused;
            // The tiles come up one after the other, from the middle of the opening on.
            var arrived = reducedMotion ? 1 : Mathf.Clamp(alpha * 1.7f - i * 0.07f, 0, 1);
            var scale = _tileScale[i].Step(isFocus ? 1.16f : 1, dt, SpringTuning.Snappy);
            var glow = Mathf.Clamp(_tileGlow[i].Step(isFocus ? 1 : 0, dt, new(5f, 1f)), 0, 1);
            if (reducedMotion) (scale, glow) = (isFocus ? 1.16f : 1, isFocus ? 1 : 0);
            // With a panel open the bar steps back: its tile stays lit, the others dim.
            tile.Light(glow, onBar ? 1 : isFocus ? 1 : 0.45f);
            tile.Position = new(rowLeft + i * step, rowTop + (1 - arrived) * 34 - glow * 8);
            tile.Scale = Vector2.One * (scale + (isFocus ? breath * 0.012f : 0));
            tile.Modulate = new(1, 1, 1, arrived);
        }

        var center = rowLeft + focused * step + TileSize / 2;
        if (count > 0)
        {
            var tile = tiles[focused];
            Say(_tileName, ref _nameShown, tile.Label);
            Say(_tileValue, ref _valueShown, tile.Value);
            const float nameWidth = 520;
            var nameTarget = Mathf.Clamp(center - nameWidth / 2, 20, view.X - nameWidth - 20);
            if (!_placed || reducedMotion) _nameX.SnapTo(nameTarget);
            var nameX = _nameX.Step(nameTarget, dt, SpringTuning.Snappy);
            _tileName.Position = new(nameX, rowTop + TileSize + 26);
            _tileName.Size = new(nameWidth, 0);
            _tileValue.Position = new(nameX, rowTop + TileSize + 26 + 34 * Styles.TextScale);
            _tileValue.Size = new(nameWidth, 0);
            _placed = true;
        }

        // The panel: above its tile, growing upward from just over the bar.
        var panelAlpha = Mathf.Clamp(_panelAlpha.Step(onBar ? 0 : 1, dt, new(5.5f, 1f)), 0, 1);
        if (reducedMotion) panelAlpha = onBar ? 0 : 1;
        _panel.Visible = panelAlpha > 0.004f;
        if (!_panel.Visible) { _panelPlaced = false; return; }
        _panel.Modulate = new(1, 1, 1, panelAlpha);
        var rowHeight = 64 * Mathf.Max(1, Styles.TextScale * 0.92f);
        var rows = Math.Min(_shown.Count, _rows.Count);
        var inner = PanelWidth - 2 * Pad;
        var headingHeight = 52 * Styles.TextScale;
        _panelNote.Size = new(inner, 0);
        var noteHeight = _panelNoteShown.Length > 0 ? _panelNote.GetLineCount() * (_panelNote.GetLineHeight() + 3) + 14 : 0;
        var height = Pad + headingHeight + noteHeight + 8 + rows * rowHeight + Pad - 8;
        var targetX = Mathf.Clamp(center - PanelWidth / 2, 60, Mathf.Max(60, view.X - PanelWidth - 60));
        if (!_panelPlaced || reducedMotion) _panelX.SnapTo(targetX);
        var x = _panelX.Step(targetX, dt, SpringTuning.Snappy);
        // It rises a short way while it fades in. With reduced motion it only fades.
        var y = Mathf.Max(40, rowTop - 40 - height) + (reducedMotion ? 0 : (1 - panelAlpha) * 22);
        _plate.Position = new(x, y);
        _plate.Size = new(PanelWidth, height);
        _heading.Position = new(x + Pad, y + Pad - 6);
        _heading.Size = new(inner, headingHeight);
        _panelNote.Position = new(x + Pad, y + Pad + headingHeight);
        var top = y + Pad + headingHeight + noteHeight + 8;

        var selected = Math.Min(Model.Selected, Math.Max(0, rows - 1));
        if (selected != _shownSelected || !ReferenceEquals(Model.Items, _shown))
            _shownSelected = selected;
        for (var i = 0; i < rows; i++)
        {
            var (label, value, track, fill) = _rows[i];
            var item = _shown[i];
            var info = item.Kind == QuickKind.Info;
            var adjusts = item.Kind is QuickKind.Volume or QuickKind.Brightness or QuickKind.Limit;
            // The row that can be adjusted says so while it has the focus.
            var text = adjusts && i == selected ? $"‹  {item.Value}  ›" : item.Value;
            if (_valueText[i] != text) { _valueText[i] = text; value.Text = text; }
            // Values are short and shown whole; the label beside them gives way.
            var valueWidth = value.Visible ? Mathf.Max(value.GetMinimumSize().X + 8, adjusts ? 150 * Styles.TextScale : 0) : 0;
            var rowY = top + i * rowHeight;
            var labelWidth = inner - 36 - valueWidth - (valueWidth > 0 ? 20 : 0);
            if (track.Visible)
            {
                // A track between the name and the number shows the level at a glance from the sofa.
                labelWidth = Mathf.Min(labelWidth, 210 * Styles.TextScale);
                var trackLeft = x + Pad + 18 + labelWidth + 16;
                var trackWidth = Mathf.Max(40, x + PanelWidth - Pad - 18 - valueWidth - 20 - trackLeft);
                var level = (float)(Model.Level(item) ?? 0);
                _level[i] = !_panelPlaced || reducedMotion ? level : Mathf.Lerp(_level[i], level, 1 - Mathf.Exp(-dt * 22));
                track.Position = new(trackLeft, rowY + (rowHeight - 8) / 2 - 3);
                track.Size = new(trackWidth, 6);
                fill.Position = track.Position;
                fill.Size = new(trackWidth * Mathf.Clamp(_level[i], 0, 1), 6);
                track.Modulate = fill.Modulate = new(1, 1, 1, i == selected ? 1 : 0.6f);
            }
            label.Position = new(x + Pad + 18, rowY);
            label.Size = new(labelWidth, rowHeight - 8);
            label.Modulate = new(1, 1, 1, i == selected ? 1 : info ? 0.5f : 0.66f);
            value.Position = new(x + PanelWidth - Pad - 18 - valueWidth, rowY);
            value.Size = new(valueWidth, rowHeight - 8);
            value.Modulate = new(1, 1, 1, i == selected ? 0.95f : 0.6f);
        }
        var barTarget = top + selected * rowHeight;
        if (!_panelPlaced || reducedMotion) _barY.SnapTo(barTarget);
        _bar.Position = new(x + Pad - 6, _barY.Step(barTarget, dt, SpringTuning.Snappy));
        _bar.Size = new(inner + 12, rowHeight - 8);
        // A row that only tells is not marked as something to press.
        _bar.Modulate = new(1, 1, 1, rows > 0 && _shown[selected].Kind == QuickKind.Info ? 0.35f : 1);
        _panelPlaced = true;
    }
}

/// <summary>
/// One tile of the quick menu's bar: a rounded plate with a sign drawn in lines. The signs are this app's own,
/// drawn here from a few strokes each, so there is no picture file and they stay sharp at any size.
/// </summary>
public partial class QuickTileView : Control
{
    private static readonly Color Ink = new(0.05f, 0.06f, 0.09f), Amber = new(1f, 0.72f, 0.26f);
    private static readonly Vector2[] Play = [new(-9, -15), new(15, 0), new(-9, 15), new(-9, -15)];
    private static readonly Vector2[] Speaker = [new(-18, -6), new(-10, -6), new(0, -15), new(0, 15), new(-10, 6), new(-18, 6), new(-18, -6)];
    private static readonly Vector2[] Door = [new(2, -17), new(-15, -17), new(-15, 17), new(2, 17)];
    private static readonly Vector2[] ArrowHead = [new(11, -8), new(19, 0), new(11, 8)];
    private static readonly Vector2[] BackWindow = [new(-8, -9), new(-8, -17), new(18, -17), new(18, 5), new(10, 5)];
    private readonly StyleBoxFlat _box = new();
    private QuickIcon _icon;
    private bool _alert;
    private float _glow = -1, _strength = -1;

    public QuickTileView()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        _box.SetCornerRadiusAll(30);
        _box.SetBorderWidthAll(1);
        _box.AntiAliasing = true;
    }

    public void Show(QuickIcon icon, bool alert)
    {
        if (icon == _icon && alert == _alert) return;
        (_icon, _alert) = (icon, alert);
        QueueRedraw();
    }

    /// <param name="glow">0 for a tile at rest, 1 for the one with the focus.</param>
    /// <param name="strength">Below 1 while a panel is open and this is not its tile.</param>
    public void Light(float glow, float strength)
    {
        // Drawn again only while it changes: a resting bar costs nothing.
        if (Mathf.Abs(glow - _glow) < 0.004f && Mathf.Abs(strength - _strength) < 0.004f) return;
        (_glow, _strength) = (glow, strength);
        QueueRedraw();
    }

    public override void _Draw()
    {
        var glow = Mathf.Max(0, _glow);
        var strength = Mathf.Max(0, _strength);
        // At rest a pane of glass with a light sign; with the focus a light plate with a dark sign.
        _box.BgColor = new(1, 1, 1, Mathf.Lerp(0.10f, 0.94f, glow) * Mathf.Lerp(0.6f, 1, strength));
        _box.BorderColor = new(1, 1, 1, Mathf.Lerp(0.20f, 0.0f, glow) * strength);
        _box.ShadowColor = new(1, 1, 1, 0.22f * glow);
        _box.ShadowSize = Mathf.RoundToInt(18 * glow);
        DrawStyleBox(_box, new(Vector2.Zero, Size));
        var color = Colors.White.Lerp(Ink, glow);
        color.A = Mathf.Lerp(0.55f, 1, strength) * Mathf.Lerp(0.86f, 1, glow);
        DrawSetTransform(Size / 2, 0, Vector2.One * (Size.X / 84));
        const float w = 3.2f;
        switch (_icon)
        {
            case QuickIcon.Game:
                DrawPolyline(Play, color, w, true);
                break;
            case QuickIcon.Windows:
                DrawRect(new(-18, -5, 26, 22), color, false, w, true);
                DrawPolyline(BackWindow, color, w, true);
                break;
            case QuickIcon.Sound:
                DrawPolyline(Speaker, color, w, true);
                DrawArc(new(2, 0), 9, -0.9f, 0.9f, 12, color, w, true);
                DrawArc(new(2, 0), 17, -0.9f, 0.9f, 16, color, w, true);
                break;
            case QuickIcon.Screen:
                DrawArc(Vector2.Zero, 8, 0, Mathf.Tau, 24, color, w, true);
                for (var i = 0; i < 8; i++)
                {
                    var ray = Vector2.Right.Rotated(i * Mathf.Tau / 8);
                    DrawLine(ray * 14, ray * 19, color, w, true);
                }
                break;
            case QuickIcon.Network:
                DrawCircle(new(0, 13), 3.2f, color, true, -1, true);
                DrawArc(new(0, 13), 12, -2.3f, -0.84f, 12, color, w, true);
                DrawArc(new(0, 13), 21, -2.3f, -0.84f, 16, color, w, true);
                DrawArc(new(0, 13), 30, -2.3f, -0.84f, 20, color, w, true);
                break;
            case QuickIcon.Performance:
                DrawArc(new(0, 6), 19, Mathf.Pi, Mathf.Tau, 24, color, w, true);
                DrawLine(new(0, 6), new(9, -7), color, w, true);
                DrawCircle(new(0, 6), 3.2f, color, true, -1, true);
                DrawLine(new(-19, 14), new(19, 14), color, w, true);
                break;
            case QuickIcon.Hidden:
                DrawArc(new(0, 14), 24, -2.25f, -0.89f, 16, color, w, true);
                DrawArc(new(0, -14), 24, 0.89f, 2.25f, 16, color, w, true);
                DrawArc(Vector2.Zero, 5, 0, Mathf.Tau, 16, color, w, true);
                DrawLine(new(-14, 15), new(14, -15), color, w, true);
                break;
            case QuickIcon.Leave:
                DrawPolyline(Door, color, w, true);
                DrawLine(new(-4, 0), new(19, 0), color, w, true);
                DrawPolyline(ArrowHead, color, w, true);
                break;
            case QuickIcon.Power:
                DrawArc(new(0, 2), 16, -1.05f, Mathf.Pi + 1.05f, 28, color, w, true);
                DrawLine(new(0, -18), new(0, -2), color, w, true);
                break;
        }
        DrawSetTransform(Vector2.Zero);
        if (_alert) DrawCircle(new(Size.X - 16, 16), 8, Amber, true, -1, true);
    }
}
