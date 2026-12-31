using App.Ui.Logic;
using Godot;

namespace App.Ui;

/// <summary>
/// One game on screen: a quad drawn by the card shader, plus the game's name on covers that are painted and
/// carry none. The shelf and the splash decide where it is and how it looks; this class only passes that on.
/// </summary>
public partial class Card : Node2D
{
    public const float Margin = 60;
    public const float Radius = 14;

    private static Texture2D? _pixel;
    private static Shader? _shader;

    private readonly Sprite2D _quad = new();
    private readonly ShaderMaterial _material = new();
    private readonly Label _title = new();
    private readonly Sprite2D _track = new(), _fill = new();
    private double? _progress;
    private bool _paused;
    private float _barOpacity = 1;
    private readonly Dictionary<string, float> _sent = [];
    private Vector2 _size;

    public string? GameId { get; private set; }
    public bool HasArt => Art is not null;
    public bool HasHero => Hero is not null;
    /// <summary>The very image objects on show, so that a newer one for the same game is noticed and taken.</summary>
    public Texture2D? Art { get; private set; }
    public Texture2D? Hero { get; private set; }
    /// <summary>A real cover carries the game's name itself, so the card does not write it on top.</summary>
    public bool RealArt { get; set; }

    public Card()
    {
        _pixel ??= MakePixel();
        _shader ??= GD.Load<Shader>("res://shaders/card.gdshader");
        _material.Shader = _shader;
        _material.SetShaderParameter("margin", Margin);
        _quad.Texture = _pixel;
        _quad.Material = _material;
        AddChild(_quad);

        _title.LabelSettings = Styles.CardTitle;
        _title.HorizontalAlignment = HorizontalAlignment.Left;
        _title.VerticalAlignment = VerticalAlignment.Bottom;
        _title.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _title.MaxLinesVisible = 3;
        _title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _title.MouseFilter = Control.MouseFilterEnum.Ignore;
        AddChild(_title);

        // A download's progress, along the lower edge. Two plain rectangles, hidden for nearly every card.
        foreach (var bar in new[] { _track, _fill })
        {
            bar.Texture = _pixel;
            bar.Centered = false;
            bar.Visible = false;
            AddChild(bar);
        }
        _track.Modulate = new(0, 0, 0, 0.55f);
    }

    /// <param name="progress">0 to 1, or nothing for a card without a bar.</param>
    public void SetProgress(double? progress, bool paused)
    {
        if (progress == _progress && paused == _paused) return;
        (_progress, _paused) = (progress, paused);
        _track.Visible = _fill.Visible = progress is not null;
        if (progress is null) return;
        _fill.Modulate = paused ? new(0.75f, 0.75f, 0.78f, 0.9f) : new(1, 1, 1, 0.95f);
        LayOutBar();
    }

    private void LayOutBar()
    {
        if (_progress is not { } progress || _size == default) return;
        const float inset = 14, height = 6;
        var width = _size.X - inset * 2;
        var at = new Vector2(-_size.X / 2 + inset, _size.Y / 2 - inset - height);
        (_track.Position, _track.Scale) = (at, new(width, height));
        // Never quite empty, so that a download that has just begun shows at all.
        (_fill.Position, _fill.Scale) = (at, new(width * (float)Math.Clamp(progress, 0.02, 1), height));
    }

    private static ImageTexture MakePixel()
    {
        using var image = Image.CreateEmpty(1, 1, false, Image.Format.Rgba8);
        image.Fill(Colors.White);
        return ImageTexture.CreateFromImage(image);
    }

    public void Bind(string gameId, string title)
    {
        GameId = gameId;
        RealArt = false;
        SetProgress(null, false);
        Life(0, -1, 0);
        var palette = CoverDesign.For(gameId).Palette;
        _material.SetShaderParameter("c_deep", Styles.Vec(palette.Deep));
        _material.SetShaderParameter("c_primary", Styles.Vec(palette.Primary));
        _material.SetShaderParameter("c_secondary", Styles.Vec(palette.Secondary));
        _material.SetShaderParameter("c_accent", Styles.Vec(palette.Accent));
        _title.Text = title;
        SetArt(null);
        SetHero(null);
    }

    public void SetArt(Texture2D? texture)
    {
        Art = texture;
        _material.SetShaderParameter("art", texture ?? _pixel!);
        if (texture is not null) _material.SetShaderParameter("art_aspect", (float)texture.GetWidth() / texture.GetHeight());
    }

    public void SetHero(Texture2D? texture)
    {
        Hero = texture;
        _material.SetShaderParameter("hero", texture ?? _pixel!);
        if (texture is not null) _material.SetShaderParameter("hero_aspect", (float)texture.GetWidth() / texture.GetHeight());
    }

    /// <param name="center">Center of the card, in the parent's units.</param>
    /// <param name="size">Size of the card itself, without the room for shadow and glow around it.</param>
    /// <param name="titleScale">The card's scale compared to a card at rest, which the title follows.</param>
    public void Place(Vector2 center, Vector2 size, float titleScale)
    {
        Position = center;
        if (size != _size)
        {
            _size = size;
            var quad = size + new Vector2(Margin, Margin) * 2;
            _quad.Scale = quad;
            _material.SetShaderParameter("quad_size", quad);
            LayOutBar();
        }
        const float pad = 16;
        var room = new Vector2(size.X / titleScale - pad * 2, size.Y / titleScale * 0.5f);
        _title.Size = room;
        _title.Scale = new(titleScale, titleScale);
        _title.Position = new Vector2(-size.X / 2 + pad * titleScale, size.Y / 2 - (room.Y + pad) * titleScale);
    }

    public void Look(float focus, float shade, float loaded, float heroMix, float radius, float opacity, float shadow, float titleAlpha)
    {
        Send("focus", focus);
        Send("shade", shade);
        Send("loaded", loaded);
        Send("hero_mix", heroMix);
        Send("radius", radius);
        Send("opacity", opacity);
        Send("shadow", shadow);
        if (_fill.Visible && !Mathf.IsEqualApprox(_barOpacity, opacity))
        {
            _barOpacity = opacity;
            _track.SelfModulate = _fill.SelfModulate = new(1, 1, 1, opacity);
        }
        var alpha = RealArt ? 0 : Mathf.Clamp(titleAlpha * opacity, 0, 1);
        if (!Mathf.IsEqualApprox(_title.Modulate.A, alpha)) _title.Modulate = new(1, 1, 1, alpha);
        _title.Visible = alpha > 0.01f;
    }

    /// <summary>What makes a card alive beyond where it is and how it looks. A card at rest and out of focus has none of it.</summary>
    /// <param name="breath">-1 to 1 for the focused card's glow, 0 otherwise.</param>
    /// <param name="sheen">0 to 1 while the light passes over it, below 0 otherwise.</param>
    /// <param name="lean">Radians, into the direction it moves.</param>
    public void Life(float breath, float sheen, float lean)
    {
        Send("breath", breath);
        Send("sheen", sheen < 0 ? -1 : sheen);
        if (!Mathf.IsEqualApprox(Rotation, lean)) Rotation = lean;
    }

    /// <summary>Uniforms are only sent when they change. Most cards rest most of the time.</summary>
    private void Send(string name, float value)
    {
        if (_sent.TryGetValue(name, out var last) && Mathf.Abs(last - value) < 0.0005f) return;
        _sent[name] = value;
        _material.SetShaderParameter(name, value);
    }
}
