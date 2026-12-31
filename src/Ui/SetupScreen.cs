using App.Protocol;
using App.Ui.Logic;
using Godot;

namespace App.Ui;

/// <summary>
/// The first-time setup: a few plain steps over everything else. Back goes one step back and never out of it, so
/// that nobody lands in an empty library without having read how to leave.
/// </summary>
public partial class SetupScreen : Screen
{
    private const int MaxLines = 4, MaxOptions = 2;
    private readonly ColorRect _shade = new() { Color = new(0.02f, 0.025f, 0.04f, 0.93f) };
    private readonly Label _count = Text(Styles.Meta), _title = Text(Styles.Title);
    private readonly Label[] _lines = new Label[MaxLines];
    private readonly Panel[] _plates = new Panel[MaxOptions];
    private readonly Label[] _labels = new Label[MaxOptions];
    private readonly Panel _bar = new() { MouseFilter = MouseFilterEnum.Ignore };
    private Spring _barY;
    private bool _placed;
    private readonly Func<string, string, Action<string?>, bool, int, bool> _write;
    private readonly Func<SetupState> _state;
    private readonly Action _finished;
    private IReadOnlyList<SetupStep> _steps = [];
    private int _step, _option;
    private bool _heldVertical;

    public SetupScreen(Context context, Func<SetupState> state, Func<string, string, Action<string?>, bool, int, bool> write, Action finished) : base(context)
    {
        (_state, _write, _finished) = (state, write, finished);
        AddChild(_shade);
        AddChild(_count);
        AddChild(_title);
        for (var i = 0; i < MaxLines; i++) AddChild(_lines[i] = Text(Styles.Row, wrap: true));
        var plate = new StyleBoxFlat { BgColor = new(1, 1, 1, 0.06f) };
        plate.SetCornerRadiusAll(12);
        for (var i = 0; i < MaxOptions; i++)
        {
            AddChild(_plates[i] = new() { MouseFilter = MouseFilterEnum.Ignore });
            _plates[i].AddThemeStyleboxOverride("panel", plate);
        }
        var bar = new StyleBoxFlat { BgColor = new(1, 1, 1, 0.16f), BorderColor = new(1, 1, 1, 0.7f) };
        bar.SetCornerRadiusAll(12);
        bar.SetBorderWidthAll(2);
        _bar.AddThemeStyleboxOverride("panel", bar);
        AddChild(_bar);
        for (var i = 0; i < MaxOptions; i++) AddChild(_labels[i] = Text(Styles.Row));
    }

    public SetupStep? Current => _step < _steps.Count ? _steps[_step] : null;
    public int Option => _option;

    protected override void Opened()
    {
        _steps = SetupModel.Build(_state());
        (_step, _option, _placed) = (0, 0, false);
    }

    public override bool Act(in Pressed pressed, float dt)
    {
        if (Current is not { } step) return true;
        // One step per push of the stick: two options need no repeat.
        var vertical = pressed.Vertical != 0 ? pressed.Vertical : pressed.Horizontal;
        if (vertical != 0 && !_heldVertical)
        {
            var next = Math.Clamp(_option + Math.Sign(vertical), 0, step.Options.Count - 1);
            if (next != _option) { _option = next; Context.Tick(); }
            else Context.Bump();
        }
        _heldVertical = vertical != 0;
        if (pressed.Cancel)
        {
            if (_step == 0) Context.Bump();
            else { Go(_step - 1); Context.Play(UiSound.Back); }
            return true;
        }
        if (pressed.Accept) Choose(step.Options[_option].Id);
        return true;
    }

    private void Go(int step) => (_step, _option, _placed) = (step, 0, false);

    private void Choose(string id)
    {
        Context.Play(UiSound.Move);
        switch (id)
        {
            case "updatesOn" or "updatesOff":
                Context.ChooseUpdates(id == "updatesOn");
                Go(_step + 1);
                break;
            case "sessionFull" or "sessionSafe":
                Context.ChooseSession(id == "sessionFull");
                // Asked by itself, of someone who went through the setup before, it is also the last step.
                if (_step + 1 < _steps.Count) Go(_step + 1);
                else _finished();
                break;
            case "steamKey":
                var at = _step;
                _write("Your Steam Web API key", "", key =>
                {
                    if (string.IsNullOrWhiteSpace(key)) return;
                    Context.Toast("Asking Steam about the key");
                    Context.Link.Send(new SignInStore("steam", key.Trim()), reply =>
                    {
                        if (reply is not SignedIn signedIn) return;
                        Context.Toast(signedIn.Account.Length > 0 ? $"Connected to Steam as {signedIn.Account}. The library is being fetched." : "Connected to Steam. The library is being fetched.");
                        // Still on the question that was answered: on to the next one.
                        if (Showing && _step == at && Current?.Id == "steam") Go(_step + 1);
                    }, reason => Context.Toast(Texts.SignInFailure(reason.Split(':')[0]), 7));
                }, true, 32);
                break;
            case "done":
                _finished();
                break;
            default:
                Go(_step + 1);
                break;
        }
    }

    public override (string Button, string Does)[] Hints(Controls.Names names) =>
        _step == 0 ? [(names.A, "Choose")] : [(names.A, "Choose"), (names.B, "One step back")];

    public override void Step(float dt, Vector2 view, bool reducedMotion)
    {
        _shade.Position = Vector2.Zero;
        _shade.Size = view;
        if (Current is not { } step) return;
        var width = Mathf.Min(view.X - 240, 1120);
        var left = (view.X - width) / 2;
        var lineHeight = 44 * Styles.TextScale;
        var height = 150 * Styles.TextScale + step.Lines.Count * lineHeight * 1.7f + step.Options.Count * 78;
        var y = Mathf.Max(96, (view.Y - height) / 2 - 20);
        _count.Text = $"{_step + 1} of {_steps.Count}";
        _count.Position = new(left, y);
        _title.Text = step.Title;
        _title.Position = new(left, y + 40 * Styles.TextScale);
        _title.Size = new(width, 0);
        y += 150 * Styles.TextScale;
        for (var i = 0; i < MaxLines; i++)
        {
            _lines[i].Visible = i < step.Lines.Count;
            if (i >= step.Lines.Count) continue;
            _lines[i].Text = step.Lines[i];
            _lines[i].Position = new(left, y);
            _lines[i].Size = new(width, 0);
            y += Mathf.Max(lineHeight, _lines[i].GetMinimumSize().Y) + 18;
        }
        y += 30;
        // The highlight carries on from where it is when the choice moves, and starts in place on a new step.
        if (!_placed || reducedMotion) { _barY.SnapTo(_option); _placed = true; }
        var barAt = _barY.Step(_option, dt, SpringTuning.Snappy);
        var plateWidth = Mathf.Min(width, 620) + 48;
        _bar.Position = new(left - 24, y + barAt * 78);
        _bar.Size = new(plateWidth, 64);
        for (var i = 0; i < MaxOptions; i++)
        {
            var shown = i < step.Options.Count;
            (_plates[i].Visible, _labels[i].Visible) = (shown, shown);
            if (!shown) continue;
            _plates[i].Position = new(left - 24, y);
            _plates[i].Size = new(plateWidth, 64);
            _labels[i].Text = step.Options[i].Label;
            _labels[i].Position = new(left, y + (64 - _labels[i].GetMinimumSize().Y) / 2);
            _labels[i].Modulate = new(1, 1, 1, i == _option ? 1 : 0.62f);
            y += 78;
        }
    }
}
