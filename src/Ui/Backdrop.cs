using App.Ui.Logic;
using Godot;

namespace App.Ui;

/// <summary>The moving color field behind everything. It takes the colors of the focused game and glides to them.</summary>
public partial class Backdrop : ColorRect
{
    private readonly ShaderMaterial _material = new();
    private readonly Spring[] _channels = new Spring[12];
    private Palette _target = Palette.Neutral;
    private Spring _dim;
    private float _time, _sentAspect;

    /// <summary>0 at home, 1 while something lies over the home screen.</summary>
    public float Dim { get; set; }

    public Backdrop()
    {
        _material.Shader = GD.Load<Shader>("res://shaders/backdrop.gdshader");
        Material = _material;
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
        var start = Values(Palette.Neutral);
        for (var i = 0; i < _channels.Length; i++) _channels[i].SnapTo(start[i]);
    }

    public void SetPalette(Palette palette) => _target = palette;

    private static float[] Values(Palette p) =>
    [
        p.Deep.R, p.Deep.G, p.Deep.B, p.Primary.R, p.Primary.G, p.Primary.B,
        p.Secondary.R, p.Secondary.G, p.Secondary.B, p.Accent.R, p.Accent.G, p.Accent.B,
    ];

    public void Step(float dt, bool reducedMotion)
    {
        // The field drifts so slowly that it is felt more than seen. With reduced motion it stands still.
        if (!reducedMotion) _time += dt;
        var target = Values(_target);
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
        _material.SetShaderParameter("t", _time);
        var aspect = Size.Y > 0 ? Size.X / Size.Y : 1.7778f;
        if (!Mathf.IsEqualApprox(aspect, _sentAspect)) _material.SetShaderParameter("aspect", _sentAspect = aspect);
    }

    private Vector3 Read(int at) => new(_channels[at].Value, _channels[at + 1].Value, _channels[at + 2].Value);
}
