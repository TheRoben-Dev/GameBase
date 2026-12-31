using App.Ui.Logic;
using Godot;

namespace App.Ui;

/// <summary>
/// The menu over a running game, and the same one from the home screen: back to the game, windows that wait
/// behind it, volume, network, the way to the desktop and power. What it shows is decided by <see cref="QuickMenuModel"/>.
/// </summary>
public partial class QuickMenu : Control
{
    private const int MaxRows = 12;
    private readonly ColorRect _shade = new() { Color = new(0.01f, 0.015f, 0.03f, 0.72f), MouseFilter = MouseFilterEnum.Ignore };
    private readonly Panel _bar = new() { MouseFilter = MouseFilterEnum.Ignore };
    private readonly Label _game = new() { LabelSettings = Styles.Title, MouseFilter = MouseFilterEnum.Ignore };
    private readonly Label _note = new() { LabelSettings = Styles.Meta, MouseFilter = MouseFilterEnum.Ignore };
    private readonly List<(Label Label, Label Value)> _rows = [];
    private IReadOnlyList<QuickItem> _shown = [];
    private Spring _alpha, _barY;
    private bool _placed;
    private int _shownSelected = -1;

    public bool Open { get; set; }
    public QuickMenuModel Model { get; } = new();

    public QuickMenu()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
        _shade.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(_shade);
        var box = new StyleBoxFlat { BgColor = new(1, 1, 1, 0.13f), BorderColor = new(1, 1, 1, 0.30f) };
        box.SetCornerRadiusAll(12);
        box.SetBorderWidthAll(1);
        _bar.AddThemeStyleboxOverride("panel", box);
        AddChild(_bar);
        AddChild(_game);
        AddChild(_note);
        // All rows exist from the start, so that opening the menu or a window turning up creates nothing.
        for (var i = 0; i < MaxRows; i++)
        {
            var label = new Label { LabelSettings = Styles.Body, MouseFilter = MouseFilterEnum.Ignore, Visible = false, ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
            var value = new Label { LabelSettings = Styles.Meta, MouseFilter = MouseFilterEnum.Ignore, Visible = false, HorizontalAlignment = HorizontalAlignment.Right };
            AddChild(label);
            AddChild(value);
            _rows.Add((label, value));
        }
        Modulate = Colors.Transparent;
        Visible = false;
    }

    public void SetContent(string title, string note)
    {
        var heading = Model.Question ?? title;
        if (_game.Text != heading) _game.Text = heading;
        var under = Model.Note ?? (Model.Question is null ? note : "");
        if (_note.Text != under) _note.Text = under;
        var items = Model.Items;
        if (ReferenceEquals(items, _shown)) return;
        _shown = items;
        for (var i = 0; i < _rows.Count; i++)
        {
            var (label, value) = _rows[i];
            label.Visible = i < items.Count;
            value.Visible = i < items.Count && items[i].Value.Length > 0;
            if (i >= items.Count) continue;
            if (label.Text != items[i].Label) label.Text = items[i].Label;
        }
        _shownSelected = -1;
    }

    public void Reset()
    {
        Model.Reset();
        _placed = false;
    }

    public void Step(float dt, Vector2 view, bool reducedMotion)
    {
        var alpha = Mathf.Clamp(_alpha.Step(Open ? 1 : 0, dt, new(4.5f, 1f)), 0, 1);
        Modulate = new(1, 1, 1, alpha);
        Visible = alpha > 0.004f;
        if (!Visible) return;

        const float left = 140, width = 720;
        var rowHeight = 64 * Mathf.Max(1, Styles.TextScale * 0.92f);
        var count = Math.Min(_shown.Count, _rows.Count);
        // The rows stay on the screen whatever their number: a long list starts higher.
        var top = Mathf.Clamp(view.Y * 0.36f, 250 * Styles.TextScale, Mathf.Max(250 * Styles.TextScale, view.Y - 110 - count * rowHeight));
        // The menu slides in a short way from the left while it fades. With reduced motion it only fades.
        var slide = reducedMotion ? 0 : (1 - alpha) * -36;
        _game.Position = new(left + slide, top - 150 * Styles.TextScale);
        _note.Position = new(left + slide, top - 82 * Styles.TextScale);
        var selected = Model.Selected;
        if (selected != _shownSelected)
        {
            // The row that can be adjusted says so while it has the focus.
            _shownSelected = selected;
            for (var i = 0; i < count; i++)
            {
                var text = _shown[i].Kind is QuickKind.Volume or QuickKind.Brightness or QuickKind.Limit && i == selected ? $"<  {_shown[i].Value}  >" : _shown[i].Value;
                if (_rows[i].Value.Text != text) _rows[i].Value.Text = text;
            }
        }
        for (var i = 0; i < count; i++)
        {
            var (label, value) = _rows[i];
            var info = _shown[i].Kind == QuickKind.Info;
            // Values are short and shown whole; the label beside them gives way.
            var valueWidth = value.Visible ? value.GetMinimumSize().X + 8 : 0;
            label.Position = new(left + 28 + slide, top + i * rowHeight);
            label.Size = new(width - 56 - valueWidth - (valueWidth > 0 ? 20 : 0), rowHeight - 8);
            label.VerticalAlignment = VerticalAlignment.Center;
            label.Modulate = new(1, 1, 1, i == selected ? 1 : info ? 0.5f : 0.66f);
            value.Position = new(left + width - 28 - valueWidth + slide, top + i * rowHeight);
            value.Size = new(valueWidth, rowHeight - 8);
            value.VerticalAlignment = VerticalAlignment.Center;
            value.Modulate = new(1, 1, 1, i == selected ? 0.95f : 0.6f);
        }
        var barTarget = top + selected * rowHeight;
        if (!_placed || reducedMotion) { _barY.SnapTo(barTarget); _placed = true; }
        _bar.Position = new(left + slide, _barY.Step(barTarget, dt, SpringTuning.Snappy));
        _bar.Size = new(width, rowHeight - 8);
    }
}
