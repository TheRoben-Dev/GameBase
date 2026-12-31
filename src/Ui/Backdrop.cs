using App.Ui.Logic;
using Godot;

namespace App.Ui;

/// <summary>
/// The moving field behind everything. It takes the colors of the focused game, or of the theme the user chose,
/// and glides to them; over them moves whatever background was chosen, or the user's own pictures take turns.
/// </summary>
public partial class Backdrop : ColorRect
{
    private static readonly SpringTuning PulseTuning = new(1.1f, 1f), FadeTuning = new(0.35f, 1f);
    private readonly ShaderMaterial _material = new();
    private readonly Spring[] _channels = new Spring[12];
    private readonly PictureShow _show = new();
    private Palette _target = Palette.Neutral;
    private Palette? _theme;
    private Spring _dim, _level = new(1), _pulse, _mix;
    private float _time, _sentAspect, _sentPulse, _strength = 1;
    private int _style;
    private IReadOnlyList<string> _pictures = [];
    private bool _hasPicture;
    private Task? _reading;
    private volatile Image? _loaded;
    private string? _loading, _shownFile;
    private bool _frontIsB;

    /// <summary>0 at home, 1 while something lies over the home screen.</summary>
    public float Dim { get; set; }
    /// <summary>The picture on screen, or null where none is. For scripted runs.</summary>
    public string? ShownPicture => _shownFile;
    public int Style => _style;

    public Backdrop()
    {
        _material.Shader = GD.Load<Shader>("res://shaders/backdrop.gdshader");
        Material = _material;
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
        var start = Values(Palette.Neutral);
        for (var i = 0; i < _channels.Length; i++) _channels[i].SnapTo(start[i]);
    }

    /// <summary>The colors of the game in focus. A theme, where one is chosen, wins over them.</summary>
    public void SetPalette(Palette palette) => _target = palette;

    /// <summary>What the user chose for the background. Acts at once; colors and strength glide to their new values.</summary>
    public void Apply(UiSettings settings, IReadOnlyList<string> pictures)
    {
        _theme = Atmosphere.Theme(settings.Colors);
        _strength = Atmosphere.Strength(settings.BackdropLevel);
        _pictures = pictures;
        // Pictures that are gone leave the soft light, not an empty screen.
        var style = settings.Backdrop == Atmosphere.Pictures && pictures.Count == 0 ? 0 : Atmosphere.StyleOf(settings.Backdrop);
        if (style == _style) return;
        _style = style;
        _material.SetShaderParameter("style", style);
        if (style != Atmosphere.StyleOf(Atmosphere.Pictures))
        {
            // The pictures' memory is given back when they are not shown.
            (_hasPicture, _frontIsB, _shownFile, _loading, _loaded) = (false, false, null, null, null);
            _mix.SnapTo(0);
            _material.SetShaderParameter("pic_mix", 0f);
            _material.SetShaderParameter("pic_a", default(Variant));
            _material.SetShaderParameter("pic_b", default(Variant));
        }
    }

    /// <summary>
    /// Before the program closes: a picture that is still being read is waited for, briefly. A thread that is still
    /// in the engine's code while the engine shuts down brings the program down.
    /// </summary>
    public void Finish()
    {
        try { _reading?.Wait(TimeSpan.FromSeconds(3)); }
        catch (AggregateException) { }
    }

    /// <summary>A short swell of light: small when the focus moves, larger when a game starts.</summary>
    public void Pulse(float strength) => _pulse.Value = Mathf.Min(1, _pulse.Value + strength);

    private static float[] Values(Palette p) =>
    [
        p.Deep.R, p.Deep.G, p.Deep.B, p.Primary.R, p.Primary.G, p.Primary.B,
        p.Secondary.R, p.Secondary.G, p.Secondary.B, p.Accent.R, p.Accent.G, p.Accent.B,
    ];

    public void Step(float dt, bool reducedMotion)
    {
        // The field drifts so slowly that it is felt more than seen. With reduced motion it stands still.
        if (!reducedMotion) _time += dt;
        var target = Values(_theme ?? _target);
        var moving = false;
        for (var i = 0; i < _channels.Length; i++)
        {
            if (_channels[i].IsSettled(target[i], 0.0005f)) continue;
            _channels[i].Step(target[i], dt, SpringTuning.Gentle);
            moving = true;
        }
        if (moving)
        {
            _material.SetShaderParameter("c_deep", Read(0));
            _material.SetShaderParameter("c_primary", Read(3));
            _material.SetShaderParameter("c_secondary", Read(6));
            _material.SetShaderParameter("c_accent", Read(9));
        }
        if (!_dim.IsSettled(Dim))
        {
            _dim.Step(Dim, dt, SpringTuning.Smooth);
            _material.SetShaderParameter("dim", Mathf.Clamp(_dim.Value, 0, 1));
        }
        if (!_level.IsSettled(_strength, 0.002f))
        {
            _level.Step(_strength, dt, SpringTuning.Gentle);
            _material.SetShaderParameter("level", _level.Value);
        }
        if (reducedMotion) _pulse.SnapTo(0);
        else if (!_pulse.IsSettled(0, 0.002f)) _pulse.Step(0, dt, PulseTuning);
        else _pulse.SnapTo(0);
        if (_pulse.Value != _sentPulse) _material.SetShaderParameter("pulse", _sentPulse = Mathf.Clamp(_pulse.Value, 0, 1));
        if (_style == Atmosphere.StyleOf(Atmosphere.Pictures)) StepPictures(dt, reducedMotion);
        _material.SetShaderParameter("t", _time);
        var aspect = Size.Y > 0 ? Size.X / Size.Y : 1.7778f;
        if (!Mathf.IsEqualApprox(aspect, _sentAspect)) _material.SetShaderParameter("aspect", _sentAspect = aspect);
    }

    /// <summary>
    /// The picture shown is read and made smaller on another thread and handed to the graphics card here, one at a
    /// time. The one before stays until the new one has faded in over it.
    /// </summary>
    private void StepPictures(float dt, bool reducedMotion)
    {
        var due = _show.Step(dt, _pictures.Count) || (_shownFile is null && _loading is null);
        if (due && _loading is null && _show.Index < _pictures.Count && _pictures[_show.Index] != _shownFile)
        {
            var file = _loading = _pictures[_show.Index];
            _reading = Task.Run(() => _loaded = Read(file));
        }
        if (_loaded is { } image && _loading is { } loaded)
        {
            (_loaded, _loading, _shownFile) = (null, null, loaded);
            if (image.IsEmpty()) return;
            // The two textures take turns at being the one that fades in.
            var texture = ImageTexture.CreateFromImage(image);
            var first = !_hasPicture;
            _hasPicture = true;
            _frontIsB = !first && !_frontIsB;
            var slot = _frontIsB ? "b" : "a";
            _material.SetShaderParameter("pic_" + slot, texture);
            _material.SetShaderParameter($"pic_{slot}_aspect", (float)image.GetWidth() / Math.Max(1, image.GetHeight()));
            if (first)
            {
                _material.SetShaderParameter("pic_b", texture);
                _material.SetShaderParameter("pic_b_aspect", (float)image.GetWidth() / Math.Max(1, image.GetHeight()));
                _mix.SnapTo(0);
            }
            else if (reducedMotion) _mix.SnapTo(_frontIsB ? 1 : 0);
            image.Dispose();
        }
        var to = _frontIsB ? 1f : 0f;
        if (_mix.IsSettled(to, 0.002f)) return;
        _mix.Step(to, dt, FadeTuning);
        _material.SetShaderParameter("pic_mix", Mathf.Clamp(_mix.Value, 0, 1));
    }

    /// <summary>The picture at no more than the size of a 1080p screen. An empty picture for a file that is none.</summary>
    private static Image Read(string file)
    {
        try
        {
            var image = Image.LoadFromFile(file);
            if (image is null || image.IsEmpty()) return new Image();
            if (image.IsCompressed()) image.Decompress();
            image.Convert(Image.Format.Rgb8);
            var scale = Math.Min(1f, Math.Max(1920f / image.GetWidth(), 1080f / image.GetHeight()));
            if (scale < 1) image.Resize(Math.Max(1, (int)(image.GetWidth() * scale)), Math.Max(1, (int)(image.GetHeight() * scale)), Image.Interpolation.Lanczos);
            return image;
        }
        catch (Exception e)
        {
            GD.Print($"background picture not read: {Path.GetFileName(file)} ({e.GetType().Name})");
            return new Image();
        }
    }

    private Vector3 Read(int at) => new(_channels[at].Value, _channels[at + 1].Value, _channels[at + 2].Value);
}
