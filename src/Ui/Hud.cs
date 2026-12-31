using Godot;

namespace App.Ui;

/// <summary>
/// All text on screen: the focused game's name, the clock, the button hints, and what the splash and the quick
/// menu have to say. Groups fade as a whole, on springs, so text never pops.
/// </summary>
public partial class Hud : Control
{
    private readonly Label _wordmark = Text(Styles.Wordmark), _clock = Text(Styles.Small);
    private readonly Label _title = Text(Styles.Title), _meta = Text(Styles.Meta);
    private readonly Label _splashTitle = Text(Styles.SplashTitle), _splashStatus = Text(Styles.Body);
    private readonly Label _toast = Text(Styles.Body);
    private readonly Panel _toastPlate = new() { MouseFilter = MouseFilterEnum.Ignore };
    private readonly ColorRect _pulse = new() { Color = new(1, 1, 1, 0.9f), MouseFilter = MouseFilterEnum.Ignore };
    private readonly ColorRect _veil = new() { MouseFilter = MouseFilterEnum.Ignore };
    private readonly Control _home = Group(), _splash = Group(), _focus = Group();
    private readonly List<Label> _tabs = [];
    private readonly ColorRect _tabLine = new() { Color = new(1, 1, 1, 0.9f), MouseFilter = MouseFilterEnum.Ignore };
    private readonly PanelContainer _tabPrevious = Cap(""), _tabNext = Cap("");
    private App.Ui.Logic.Spring _tabX, _tabWidth, _focusAlpha;
    private int _tab = -1;
    private bool _tabsPlaced;
    private readonly HBoxContainer _hints = new() { MouseFilter = MouseFilterEnum.Ignore };
    private readonly HBoxContainer _splashHints = new() { MouseFilter = MouseFilterEnum.Ignore };
    private App.Ui.Logic.Spring _homeAlpha, _splashAlpha, _titleIn, _toastAlpha;
    // What the labels show, remembered here: reading a label's text back from the engine makes a new string each time.
    private (string Button, string Does)[] _hintKey = [], _splashHintKey = [];
    private string _focusTitle = "", _focusMeta = "", _splashTitleShown = "", _splashStatusShown = "", _previousShown = "", _nextShown = "";
    private readonly List<string> _tabShown = [];
    private double _toastLeft, _time;
    private int _minute = -1, _warmFrames = 4;
    private Control? _warm = new() { MouseFilter = MouseFilterEnum.Ignore, Modulate = new(1, 1, 1, 0.01f) };

    /// <summary>1 while the home screen is what the user looks at.</summary>
    public float HomeShown { get; set; }
    /// <summary>1 while the home row itself is in front: the focused game's name and its line are shown.</summary>
    public float FocusShown { get; set; } = 1;
    /// <summary>1 while the splash text is up.</summary>
    public float SplashShown { get; set; }
    /// <summary>The line under the splash title breathes while this is on, to say that something is happening.</summary>
    public bool Busy { get; set; }

    public Hud()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
        var veil = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/veil.gdshader") };
        veil.SetShaderParameter("strength", 0.72f);
        veil.SetShaderParameter("top", 0.35f);
        _veil.Material = veil;

        AddChild(_home);
        _home.AddChild(_wordmark);
        _home.AddChild(_clock);
        _home.AddChild(_focus);
        _focus.AddChild(_title);
        _focus.AddChild(_meta);
        _home.AddChild(_hints);
        _home.AddChild(_tabLine);
        _home.AddChild(_tabPrevious);
        _home.AddChild(_tabNext);
        AddChild(_splash);
        _splash.AddChild(_veil);
        _splash.AddChild(_splashTitle);
        _splash.AddChild(_splashStatus);
        _splash.AddChild(_pulse);
        _splash.AddChild(_splashHints);
        // A message may come up over anything, so it brings its own dark plate.
        var plate = new StyleBoxFlat { BgColor = new(0.02f, 0.03f, 0.05f, 0.86f), BorderColor = new(1, 1, 1, 0.16f) };
        plate.SetCornerRadiusAll(16);
        plate.SetBorderWidthAll(1);
        _toastPlate.AddThemeStyleboxOverride("panel", plate);
        _toastPlate.Modulate = Colors.Transparent;
        AddChild(_toastPlate);
        AddChild(_toast);
        _toast.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _toast.HorizontalAlignment = HorizontalAlignment.Center;
        _clock.HorizontalAlignment = HorizontalAlignment.Right;
        _splashStatus.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _meta.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _hints.AddThemeConstantOverride("separation", 14);
        _splashHints.AddThemeConstantOverride("separation", 14);
        _home.Modulate = _splash.Modulate = _toast.Modulate = Colors.Transparent;

        // The first time a letter is drawn at a new size, it has to be made, and the first use of a shader compiles
        // it. Both cost a frame. So every style is drawn once, all but invisible, in the first frames, when nothing
        // moves yet. Later nothing is new, and the launch can start without a stumble.
        AddChild(_warm);
        var y = 0f;
        foreach (var style in Styles.All)
        {
            _warm.AddChild(new Label
            {
                LabelSettings = style, MouseFilter = MouseFilterEnum.Ignore, Position = new(0, y),
                Text = "ABCDEFGHIJKLMNOPQRSTUVWXYZ abcdefghijklmnopqrstuvwxyz 0123456789 .,:;!?'\"-·&()/+",
            });
            y += 60;
        }
    }

    private static Label Text(LabelSettings settings) => new() { LabelSettings = settings, MouseFilter = MouseFilterEnum.Ignore };

    private static Control Group()
    {
        var group = new Control { MouseFilter = MouseFilterEnum.Ignore };
        group.SetAnchorsPreset(LayoutPreset.FullRect);
        return group;
    }

    public void SetWordmark(string text) => _wordmark.Text = text.ToUpperInvariant();

    /// <summary>The focused game changed. The new name is there at once and settles in with a short rise.</summary>
    public void SetFocus(string title, string meta)
    {
        if (_focusTitle == title && _focusMeta == meta) return;
        (_title.Text, _meta.Text) = (_focusTitle, _focusMeta) = (title, meta);
        _titleIn.SnapTo(0.35f);
    }

    public void SetSplash(string title, string status)
    {
        if (_splashTitleShown != title) _splashTitle.Text = _splashTitleShown = title;
        if (_splashStatusShown != status) _splashStatus.Text = _splashStatusShown = status;
    }

    /// <summary>The message that is showing now, or nothing.</summary>
    public string ToastText => _toastLeft > 0 ? _toast.Text : "";

    public void Toast(string text, double seconds = 4)
    {
        _toast.Text = text;
        _toastLeft = seconds;
    }

    /// <summary>Hints are pairs of a button name and what it does. They are only rebuilt when they change.</summary>
    public void SetHints(params (string Button, string Does)[] hints) => Fill(_hints, ref _hintKey, hints);
    public void SetSplashHints(params (string Button, string Does)[] hints) => Fill(_splashHints, ref _splashHintKey, hints);

    /// <summary>The sections of the top bar, which one is open, and the buttons that go left and right along them.</summary>
    public void SetSections(IReadOnlyList<string> names, int current, string previous, string next)
    {
        while (_tabs.Count < names.Count)
        {
            var tab = Text(Styles.Tab);
            _home.AddChild(tab);
            _tabs.Add(tab);
            _tabShown.Add("");
        }
        for (var i = 0; i < _tabs.Count; i++)
        {
            var visible = i < names.Count;
            if (_tabs[i].Visible != visible) _tabs[i].Visible = visible;
            if (visible && _tabShown[i] != names[i]) _tabs[i].Text = _tabShown[i] = names[i];
        }
        _tab = Math.Clamp(current, 0, Math.Max(0, names.Count - 1));
        if (_previousShown != previous) _tabPrevious.GetChild<Label>(0).Text = _previousShown = previous;
        if (_nextShown != next) _tabNext.GetChild<Label>(0).Text = _nextShown = next;
    }

    private static PanelContainer Cap(string button)
    {
        // A cap keeps its own height, whatever the row it sits in was once stretched to.
        var cap = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore, SizeFlagsVertical = SizeFlags.ShrinkCenter };
        var box = new StyleBoxFlat { BgColor = new(1, 1, 1, 0.88f) };
        box.SetCornerRadiusAll(15);
        box.ContentMarginLeft = box.ContentMarginRight = button.Length == 1 ? 10 : 12;
        box.ContentMarginTop = box.ContentMarginBottom = 3;
        cap.AddThemeStyleboxOverride("panel", box);
        cap.AddChild(new Label { Text = button, LabelSettings = Styles.Glyph, MouseFilter = MouseFilterEnum.Ignore });
        return cap;
    }

    private static void Fill(HBoxContainer row, ref (string Button, string Does)[] current, (string Button, string Does)[] hints)
    {
        // Asked in every frame, and nearly always for what is already there.
        if (current.AsSpan().SequenceEqual(hints)) return;
        current = [.. hints];
        // The nodes of the old hints are used again. Making new ones costs more than a frame should.
        var nodes = row.GetChildren();
        for (var i = 0; i < hints.Length; i++)
        {
            if (nodes.Count <= i * 3)
            {
                row.AddChild(Cap(""));
                row.AddChild(new Label { LabelSettings = Styles.Hint, MouseFilter = MouseFilterEnum.Ignore, SizeFlagsVertical = SizeFlags.ShrinkCenter });
                row.AddChild(new Control { CustomMinimumSize = new(22, 0), MouseFilter = MouseFilterEnum.Ignore });
                nodes = row.GetChildren();
            }
            var (button, does) = hints[i];
            var cap = (PanelContainer)nodes[i * 3];
            if (cap.GetThemeStylebox("panel") is StyleBoxFlat box) box.ContentMarginLeft = box.ContentMarginRight = button.Length == 1 ? 10 : 12;
            cap.GetChild<Label>(0).Text = button;
            ((Label)nodes[i * 3 + 1]).Text = does;
        }
        for (var i = 0; i < nodes.Count; i++) ((Control)nodes[i]).Visible = i < hints.Length * 3;
    }

    /// <param name="focusLeft">Left edge of the focused card. The game's name stands under it.</param>
    public void Step(float dt, Vector2 view, float shelfBottom, float focusLeft)
    {
        _time += dt;
        var fade = new App.Ui.Logic.SpringTuning(4f, 1f);
        var home = Mathf.Clamp(_homeAlpha.Step(HomeShown, dt, fade), 0, 1);
        var splash = Mathf.Clamp(_splashAlpha.Step(SplashShown, dt, fade), 0, 1);
        var rise = _titleIn.Step(1, dt, App.Ui.Logic.SpringTuning.Snappy);
        _home.Modulate = new(1, 1, 1, home);
        _home.Visible = home > 0.004f;
        _splash.Modulate = new(1, 1, 1, splash);
        _splash.Visible = splash > 0.004f;
        var focusShown = Mathf.Clamp(_focusAlpha.Step(FocusShown, dt, new(5f, 1f)), 0, 1);
        _focus.Modulate = new(1, 1, 1, focusShown);
        _focus.Visible = focusShown > 0.004f;
        if (_warm is not null)
        {
            (_splash.Visible, _splash.Modulate) = (true, new(1, 1, 1, Mathf.Max(splash, 0.01f)));
            if (--_warmFrames < 0)
            {
                _warm.QueueFree();
                _warm = null;
            }
        }

        var now = DateTime.Now;
        if (now.Minute != _minute)
        {
            _minute = now.Minute;
            _clock.Text = now.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        }

        const float edge = 84;
        _wordmark.Position = new(edge, 58);
        _clock.Size = new(300, 0);
        _clock.Position = new(view.X - edge - 300, 54);

        // The sections follow the name, with the buttons that walk along them at either end.
        var tabX = edge + _wordmark.GetMinimumSize().X + 64;
        var capHeight = _tabPrevious.GetMinimumSize().Y;
        _tabPrevious.Position = new(tabX, 58 + (_wordmark.GetMinimumSize().Y - capHeight) / 2);
        _tabPrevious.Size = _tabPrevious.GetMinimumSize();
        tabX += _tabPrevious.GetMinimumSize().X + 26;
        for (var i = 0; i < _tabs.Count && _tabs[i].Visible; i++)
        {
            var size = _tabs[i].GetMinimumSize();
            _tabs[i].Position = new(tabX, 58 + (_wordmark.GetMinimumSize().Y - size.Y) / 2);
            _tabs[i].Modulate = new(1, 1, 1, i == _tab ? 1 : 0.5f);
            if (i == _tab)
            {
                if (!_tabsPlaced) { _tabX.SnapTo(tabX); _tabWidth.SnapTo(size.X); }
                _tabsPlaced = true;
                _tabLine.Position = new(_tabX.Step(tabX, dt, App.Ui.Logic.SpringTuning.Snappy), _tabs[i].Position.Y + size.Y + 6);
                _tabLine.Size = new(_tabWidth.Step(size.X, dt, App.Ui.Logic.SpringTuning.Snappy), 3);
            }
            tabX += size.X + 38;
        }
        _tabNext.Position = new(tabX - 12, _tabPrevious.Position.Y);
        _tabNext.Size = _tabNext.GetMinimumSize();
        _tabLine.Visible = _tabPrevious.Visible = _tabNext.Visible = _tab >= 0 && _tabs.Count > 0 && _tabs[0].Visible;

        var titleY = shelfBottom + 40;
        var titleX = Mathf.Clamp(focusLeft, edge, Mathf.Max(edge, view.X - edge - 720));
        _title.Position = new(titleX, titleY + (1 - rise) * 14);
        _title.Modulate = new(1, 1, 1, Mathf.Clamp(rise * 1.6f - 0.4f, 0, 1));
        // A long line under the title wraps inside the screen, wherever the focused card stands.
        _meta.Size = new(Mathf.Min(view.X - edge - titleX, 1040), 0);
        _meta.Position = new(titleX + 2, titleY + 64 * Styles.TextScale + (1 - rise) * 8);
        _meta.Modulate = _title.Modulate;
        _hints.Position = new(edge, view.Y - 86);

        _veil.Position = new(0, view.Y * 0.4f);
        _veil.Size = new(view.X, view.Y * 0.6f);
        var left = edge + 12;
        _splashStatus.Size = new(Mathf.Min(view.X - 2 * left, 980), 0);
        _splashStatus.Position = new(left, view.Y - 208);
        _splashTitle.Position = new(left, view.Y - 208 - 96 * Styles.TextScale);
        _splashHints.Position = new(left, view.Y - 86);
        // A line that breathes says "working" without the nervousness of a spinner.
        var breath = Busy ? 0.5f + 0.5f * Mathf.Sin((float)_time * 2.4f) : 0;
        _pulse.Position = new(left, view.Y - 228);
        _pulse.Size = new(Busy && _splashTitle.Text.Length > 0 ? 120 + 160 * breath : 0, 3);
        _pulse.Modulate = new(1, 1, 1, 0.35f + 0.55f * breath);

        _toastLeft -= dt;
        var toast = Mathf.Clamp(_toastAlpha.Step(_toastLeft > 0 ? 1 : 0, dt, fade), 0, 1);
        _toast.Modulate = new(1, 1, 1, toast);
        _toast.Visible = toast > 0.004f;
        var toastWidth = Mathf.Min(view.X - 2 * edge, 1300);
        _toast.Size = new(toastWidth, 0);
        _toast.Position = new((view.X - toastWidth) / 2, 112);
        var words = _toast.GetMinimumSize();
        var line = _toast.LabelSettings.Font.GetStringSize(_toast.Text, HorizontalAlignment.Left, -1, _toast.LabelSettings.FontSize).X;
        var plateWidth = Mathf.Min(line, toastWidth) + 56;
        _toastPlate.Modulate = _toast.Modulate;
        _toastPlate.Visible = _toast.Visible;
        _toastPlate.Position = new((view.X - plateWidth) / 2, 112 - 10);
        _toastPlate.Size = new(plateWidth, words.Y + 22);
    }
}
