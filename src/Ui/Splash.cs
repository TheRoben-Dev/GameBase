using App.Ui.Logic;
using Godot;

namespace App.Ui;

/// <summary>
/// The launch transition. The focused cover grows until it fills the screen and its large image fades in; it
/// holds there until the game is ready, and the same motion runs backwards when the game is gone. One spring
/// drives all of it, so a launch that is cancelled halfway simply turns around.
/// </summary>
public partial class Splash : Node2D
{
    private static readonly SpringTuning FadeTuning = new(3.5f, 1f);

    private readonly Card _card = new();
    private readonly Artwork _art;
    private Spring _grow, _hero, _fade;
    private float _target;

    public Splash(Artwork art)
    {
        _art = art;
        AddChild(_card);
        Visible = false;
    }

    public string? GameId { get; private set; }
    /// <summary>0 is the card in the row, 1 is the full screen.</summary>
    public float Progress => Mathf.Clamp(_grow.Value, 0, 1);
    public bool Up => _target > 0.5f;
    /// <summary>True from the first frame of a launch until the card is back in its row.</summary>
    public bool Active { get; private set; }
    public bool Settled => _grow.IsSettled(_target, 0.002f);

    public void Begin(string gameId, string title)
    {
        if (GameId != gameId || !Active)
        {
            _card.Bind(gameId, title);
            _hero.SnapTo(0);
        }
        GameId = gameId;
        _target = 1;
        Active = true;
    }

    /// <summary>Puts the splash up at once, with no motion. For a UI that starts while a game is already running.</summary>
    public void Show(string gameId, string title)
    {
        Begin(gameId, title);
        _grow.SnapTo(1);
        _fade.SnapTo(1);
    }

    public void Return() => _target = 0;

    public void Step(float dt, Vector2 view, Vector2 fromCenter, Vector2 fromSize, bool reducedMotion)
    {
        if (!Active) return;
        var grow = reducedMotion ? _target : _grow.Step(_target, dt, SpringTuning.Launch);
        if (reducedMotion) _grow.SnapTo(_target);
        // With reduced motion nothing travels: the full-screen image fades over the home screen and back.
        var fade = Mathf.Clamp(_fade.Step(_target, dt, FadeTuning), 0, 1);

        var key = Artwork.CoverKey(GameId!);
        if (_art.Get(key) is { } cover && !ReferenceEquals(_card.Art, cover)) _card.SetArt(cover);
        var heroKey = Artwork.HeroKey(GameId!);
        if (_art.Get(heroKey) is { } hero) { if (!ReferenceEquals(_card.Hero, hero)) _card.SetHero(hero); }
        else
        {
            if (_card.HasHero) _card.SetHero(null);
            var (width, height) = Artwork.HeroSize(view, PixelsPerUnit);
            _art.Want(heroKey, GameId!, width, height, mipmaps: false);
        }
        // The large image may arrive after the launch began. It fades in whenever it does.
        var heroReady = _hero.Step(_card.HasHero ? 1 : 0, dt, FadeTuning);
        var along = reducedMotion ? 1 : grow;
        var heroMix = Mathf.Clamp(heroReady, 0, 1) * Mathf.SmoothStep(0.10f, 0.70f, along);

        var center = fromCenter.Lerp(view / 2, along);
        var size = fromSize.Lerp(view, along);
        var flat = Mathf.Clamp(along, 0, 1);
        _card.Place(center, size, size.X / new ShelfMetrics().CardWidth);
        _card.Look(focus: 1 - Mathf.SmoothStep(0, 0.25f, flat), shade: 0, loaded: _card.HasArt ? 1 : 0, heroMix,
            radius: Card.Radius * (1 - flat), opacity: reducedMotion ? fade : 1, shadow: 1 - flat, titleAlpha: 0);
        Visible = true;

        var back = reducedMotion ? fade < 0.004f : _grow.IsSettled(0, 0.002f);
        if (_target < 0.5f && back)
        {
            Active = false;
            Visible = false;
            _grow.SnapTo(0);
            _card.SetHero(null);
        }
    }

    public float PixelsPerUnit { get; set; } = 1;

    public bool Wants(string key) => Active && GameId is { } id && (key == Artwork.HeroKey(id) || key == Artwork.CoverKey(id));
}
