using App.Ui.Logic;
using Godot;

namespace App.Ui;

/// <summary>The small menu over a running game: go back to it, or close it. The full menu comes with the full UI.</summary>
public partial class QuickMenu : Control
{
    private readonly ColorRect _shade = new() { Color = new(0.01f, 0.015f, 0.03f, 0.72f), MouseFilter = MouseFilterEnum.Ignore };
    private readonly Panel _bar = new() { MouseFilter = MouseFilterEnum.Ignore };
    private readonly Label _game = new() { LabelSettings = Styles.Title, MouseFilter = MouseFilterEnum.Ignore };
    private readonly Label _note = new() { LabelSettings = Styles.Meta, MouseFilter = MouseFilterEnum.Ignore };
    private readonly List<Label> _items = [];
    private Spring _alpha, _barY;

    public bool Open { get; set; }
    public int Selected { get; private set; }
    public IReadOnlyList<string> Items { get; private set; } = [];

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
        Modulate = Colors.Transparent;
        Visible = false;
    }

    public void SetContent(string game, string note, IReadOnlyList<string> items)
    {
        (_game.Text, _note.Text) = (game, note);
        if (!items.SequenceEqual(Items))
        {
            foreach (var label in _items) label.QueueFree();
            _items.Clear();
            foreach (var item in items)
            {
                var label = new Label { Text = item, LabelSettings = Styles.Body, MouseFilter = MouseFilterEnum.Ignore };
                AddChild(label);
                _items.Add(label);
            }
            Items = [.. items];
            Selected = 0;
        }
    }

    public void Reset() => Selected = 0;

    /// <returns>False when the selection could not move, which the caller answers with the edge sound.</returns>
    public bool Move(int delta)
    {
        var next = Math.Clamp(Selected + delta, 0, Math.Max(0, Items.Count - 1));
        if (next == Selected) return false;
        Selected = next;
        return true;
    }

    public void Step(float dt, Vector2 view, bool reducedMotion)
    {
        var alpha = Mathf.Clamp(_alpha.Step(Open ? 1 : 0, dt, new(4.5f, 1f)), 0, 1);
        Modulate = new(1, 1, 1, alpha);
        Visible = alpha > 0.004f;
        if (!Visible) return;

        const float left = 140, rowHeight = 68;
        var top = view.Y * 0.36f;
        // The menu slides in a short way from the left while it fades. With reduced motion it only fades.
        var slide = reducedMotion ? 0 : (1 - alpha) * -36;
        _game.Position = new(left + slide, top - 150 * Styles.TextScale);
        _note.Position = new(left + slide, top - 82 * Styles.TextScale);
        for (var i = 0; i < _items.Count; i++)
        {
            _items[i].Position = new(left + 28 + slide, top + i * rowHeight + 10);
            _items[i].Modulate = new(1, 1, 1, i == Selected ? 1 : 0.62f);
        }
        var barTarget = top + Selected * rowHeight;
        var y = reducedMotion ? barTarget : _barY.Step(barTarget, dt, SpringTuning.Snappy);
        if (reducedMotion) _barY.SnapTo(barTarget);
        _bar.Position = new(left + slide, y);
        _bar.Size = new(460, rowHeight - 8);
    }
}
