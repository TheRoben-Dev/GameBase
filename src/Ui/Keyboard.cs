using App.Ui.Logic;
using Godot;

namespace App.Ui;

/// <summary>
/// Writing with a controller: a board of keys over a dimmed screen. A real keyboard types into it directly, and
/// the clipboard can be pasted, which is the easy way to enter a long key.
/// </summary>
public partial class Keyboard : Screen
{
    private const float KeyWidth = 96, KeyHeight = 70, Gap = 8;

    private readonly KeyboardModel _model = new();
    private readonly NavRepeat _across = new(), _down = new();
    private readonly ColorRect _shade = new() { Color = new(0.01f, 0.015f, 0.03f, 0.88f), MouseFilter = MouseFilterEnum.Ignore };
    private readonly Label _title = Text(Styles.Heading), _text = Text(Styles.Body), _count = Text(Styles.RowDetail);
    private readonly Panel _field = new() { MouseFilter = MouseFilterEnum.Ignore }, _bar = new() { MouseFilter = MouseFilterEnum.Ignore };
    private readonly List<(Panel Cap, Label Face)> _keys = [];
    private Action<string?>? _done;
    private Spring _barX, _barY, _barWidth;
    private bool _secret, _placed, _canHide;
    private double _time;

    public Keyboard(Context context) : base(context)
    {
        _shade.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(_shade);
        var field = new StyleBoxFlat { BgColor = new(0, 0, 0, 0.45f), BorderColor = new(1, 1, 1, 0.35f) };
        field.SetCornerRadiusAll(12);
        field.SetBorderWidthAll(1);
        _field.AddThemeStyleboxOverride("panel", field);
        AddChild(_field);
        AddChild(_title);
        AddChild(_text);
        AddChild(_count);
        _text.ClipText = true;
        _text.VerticalAlignment = VerticalAlignment.Center;
        _count.HorizontalAlignment = HorizontalAlignment.Right;
        for (var i = 0; i < 50; i++)
        {
            var box = new StyleBoxFlat { BgColor = new(1, 1, 1, 0.07f) };
            box.SetCornerRadiusAll(10);
            var cap = new Panel { MouseFilter = MouseFilterEnum.Ignore };
            cap.AddThemeStyleboxOverride("panel", box);
            var face = Text(Styles.KeyCap);
            face.HorizontalAlignment = HorizontalAlignment.Center;
            face.VerticalAlignment = VerticalAlignment.Center;
            AddChild(cap);
            cap.AddChild(face);
            _keys.Add((cap, face));
        }
        var bar = new StyleBoxFlat { BgColor = new(1, 1, 1, 0.22f), BorderColor = new(1, 1, 1, 0.75f) };
        bar.SetCornerRadiusAll(10);
        bar.SetBorderWidthAll(2);
        _bar.AddThemeStyleboxOverride("panel", bar);
        AddChild(_bar);
    }

    public string Written => _model.Text;
    public string Title => _title.Text;

    /// <param name="done">Gets what was written, or null when the user gave up.</param>
    /// <param name="canHide">The user may hide and show what is written, with the buttons that change sections elsewhere. For text that may be a password.</param>
    public void Begin(string title, string start, Action<string?> done, bool secret = false, int maxLength = 64, bool canHide = false)
    {
        (_title.Text, _done, _secret, _placed, _canHide) = (title, done, secret, false, canHide);
        _model.Begin(start, maxLength);
        Show(true);
    }

    private void End(string? result)
    {
        Show(false);
        var done = _done;
        _done = null;
        done?.Invoke(result);
    }

    public override bool Act(in Pressed pressed, float dt)
    {
        if (!Showing) return false;
        if (pressed.Typed is { Length: > 0 } typed) _model.Type(typed);
        for (var i = 0; i < pressed.Erase; i++) _model.Remove();
        var across = _across.Update(pressed.Horizontal, dt);
        var down = _down.Update(pressed.Vertical, dt);
        for (var i = 0; i < across; i++) if (_model.Move(Math.Sign(pressed.Horizontal), 0)) Context.Tick(); else { Context.Bump(); break; }
        for (var i = 0; i < down; i++) if (_model.Move(0, Math.Sign(pressed.Vertical))) Context.Tick(); else { Context.Bump(); break; }
        if (_canHide && pressed.Section != 0)
        {
            _secret = !_secret;
            Context.Play(UiSound.Move);
        }
        if (pressed.Cancel)
        {
            Context.Play(UiSound.Back);
            End(null);
        }
        else if (pressed.Menu) Finish();
        else if (pressed.X) { if (_model.Remove()) Context.Play(UiSound.Move); else Context.Bump(); }
        else if (pressed.Y) { if (_model.Type(" ")) Context.Play(UiSound.Move); else Context.Bump(); }
        else if (pressed.Accept)
        {
            switch (_model.Press())
            {
                case KeyPress.Done: Finish(); break;
                case KeyPress.Paste:
                    if (_model.Type(DisplayServer.ClipboardGet())) Context.Play(UiSound.Move); else Context.Bump();
                    break;
                case KeyPress.Refused: Context.Bump(); break;
                default: Context.Play(UiSound.Move); break;
            }
        }
        return true;
    }

    /// <summary>Gives the writing up, as the back button does, without a sound.</summary>
    public void GiveUp()
    {
        if (Showing) End(null);
    }

    /// <summary>Whether what is written is shown as dots now.</summary>
    public bool TextHidden => _secret;

    private void Finish()
    {
        Context.Play(UiSound.MenuClose);
        End(_model.Text);
    }

    public override (string Button, string Does)[] Hints(Controls.Names names) =>
        [(names.Pad ? "A" : "Keys", names.Pad ? "Type" : "Write"), (names.Pad ? "X" : "Backspace", "Erase"), .. names.Pad ? new[] { ("Y", "Space") } : [], (names.Pad ? "Start" : "Enter", "Done"),
            .. _canHide && names.Pad ? new[] { (names.Previous, _secret ? "Show the text" : "Hide the text") } : [], (names.B, "Cancel")];

    public override void Step(float dt, Vector2 view, bool reducedMotion)
    {
        _time += dt;
        var rows = _model.Rows;
        float boardWidth = 10 * KeyWidth + 9 * Gap, boardHeight = rows.Count * (KeyHeight + Gap) - Gap;
        var left = (view.X - boardWidth) / 2;
        var top = view.Y - boardHeight - 150;
        _title.Position = new(left, top - 168);
        _field.Position = new(left, top - 104);
        _field.Size = new(boardWidth, 76);
        // The caret blinks at the end of the text, where the next letter goes.
        _text.Text = _model.Shown(_secret) + (_time % 1.0 < 0.55 ? "|" : "");
        _text.Position = new(left + 22, top - 104);
        _text.Size = new(boardWidth - 44, 76);
        _count.Text = $"{_model.Text.Length} of {_model.MaxLength}";
        _count.Position = new(left + boardWidth - 300, top - 150);
        _count.Size = new(300, 0);

        var used = 0;
        for (var r = 0; r < rows.Count; r++)
        {
            for (var c = 0; c < rows[r].Count; c++)
            {
                var (cap, face) = _keys[used++];
                var (from, width) = _model.Span(r, c);
                var at = new Vector2(left + from * (KeyWidth + Gap), top + r * (KeyHeight + Gap));
                var size = new Vector2(width * (KeyWidth + Gap) - Gap, KeyHeight);
                cap.Position = at;
                cap.Size = size;
                cap.Visible = true;
                face.Size = size;
                var text = rows[r][c] switch
                {
                    KeyboardModel.Shift => _model.Shifted ? "SHIFT" : "Shift",
                    KeyboardModel.Space => "Space",
                    KeyboardModel.Paste => "Paste",
                    KeyboardModel.Erase => "Erase",
                    KeyboardModel.Done => "Done",
                    var key => _model.Face(key),
                };
                if (face.Text != text) face.Text = text;
                if (r == _model.Row && c == _model.Column)
                {
                    if (!_placed || reducedMotion) { _barX.SnapTo(at.X); _barY.SnapTo(at.Y); _barWidth.SnapTo(size.X); }
                    _placed = true;
                    _bar.Position = new(_barX.Step(at.X, dt, SpringTuning.Snappy), _barY.Step(at.Y, dt, SpringTuning.Snappy));
                    _bar.Size = new(_barWidth.Step(size.X, dt, SpringTuning.Snappy), KeyHeight);
                }
            }
        }
        for (; used < _keys.Count; used++) _keys[used].Cap.Visible = false;
    }
}
