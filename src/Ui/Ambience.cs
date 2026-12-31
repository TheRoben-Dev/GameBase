using System.Runtime.InteropServices;
using App.Ui.Logic;
using Godot;

namespace App.Ui;

/// <summary>
/// The sound of the home screen while nothing plays: one of the computed loops, or the user's own music. It fades
/// in at home, fades out when a game starts, and is stopped altogether for as long as one runs.
/// </summary>
public partial class Ambience : Node
{
    private static readonly SpringTuning FadeIn = new(0.28f, 1f), FadeOut = new(0.9f, 1f);
    private readonly AudioStreamPlayer _player = new();
    private readonly Shuffle _shuffle = new((uint)System.Environment.TickCount);
    private string _kind = Atmosphere.Off, _playing = Atmosphere.Off;
    private IReadOnlyList<string> _music = [];
    private volatile Prepared? _ready;
    private string? _preparing;

    /// <summary>
    /// What another thread made ready: plain bytes and nothing of the engine's. The engine's own objects are made
    /// on the main thread, because a thread that is still making one while the program closes brings it down.
    /// </summary>
    private sealed record Prepared(string Kind, byte[] Data, string? File);
    private Spring _gain;
    private float _volume;
    private bool _silenced, _ended;

    /// <summary>What is on the air now: a kind of <see cref="Atmosphere.Ambiences"/>, "off" while nothing is. For scripted runs.</summary>
    public string Playing => _player.Playing && !_player.StreamPaused ? _playing : Atmosphere.Off;
    /// <summary>How loud it is at this moment, 0 to 1.</summary>
    public float Level => _gain.Value;

    public override void _Ready()
    {
        AddChild(_player);
        _player.Finished += () => _ended = true;
    }

    public void Apply(UiSettings settings, IReadOnlyList<string> music)
    {
        _volume = settings.AmbienceVolume;
        _music = music;
        // Music that is gone leaves silence. Nothing else was asked for.
        _kind = settings.Ambience == Atmosphere.Music && music.Count == 0 ? Atmosphere.Off : settings.Ambience;
    }

    /// <summary>While a game has the screen nothing plays and nothing is mixed. Coming back starts from silence.</summary>
    public void Silence(bool silent)
    {
        if (silent == _silenced) return;
        _silenced = silent;
        if (!silent) return;
        _gain.SnapTo(0);
        _player.StreamPaused = true;
    }

    /// <param name="wanted">The UI has the screen to itself and no game is starting.</param>
    public void Step(float dt, bool wanted)
    {
        var on = wanted && !_silenced && _kind != Atmosphere.Off && _volume > 0.001f;
        // Another kind was chosen: what plays fades out first, then the new one fades in.
        var same = _playing == _kind;
        var target = on && same ? _volume : 0;
        if (!_gain.IsSettled(target, 0.002f)) _gain.Step(target, dt, target > _gain.Value ? FadeIn : FadeOut);
        else _gain.SnapTo(target);

        if (on && !same && _gain.Value <= 0.01f) Change();
        if (_ready is { } prepared)
        {
            (_ready, _preparing) = (null, null);
            if (prepared.Kind == _kind)
            {
                _player.Stream = Stream(prepared);
                _playing = prepared.Kind;
                _player.StreamPaused = false;
                _player.Play();
            }
        }
        if (_ended)
        {
            // A piece of the user's music ran out: the next one follows.
            _ended = false;
            if (_playing == Atmosphere.Music && _kind == Atmosphere.Music) { _playing = Atmosphere.Off; _gain.SnapTo(0); }
        }

        var audible = _gain.Value > 0.002f;
        if (_player.Stream is not null && _player.StreamPaused == audible) _player.StreamPaused = !audible;
        if (audible) _player.VolumeDb = Mathf.LinearToDb(_gain.Value * 0.5f);
    }

    /// <summary>Computes the loop, or reads the next piece of music's file, on another thread. The frame loop never waits for either.</summary>
    private void Change()
    {
        if (_preparing is not null) return;
        var kind = _preparing = _kind;
        _player.Stop();
        _playing = Atmosphere.Off;
        var file = kind == Atmosphere.Music && _shuffle.Next(_music.Count) is >= 0 and var at ? _music[at] : null;
        Task.Run(() =>
        {
            byte[] data = [];
            try { data = file is null ? MemoryMarshal.AsBytes(AmbienceSynth.Render(kind).AsSpan()).ToArray() : new FileInfo(file).Length <= MostBytes ? File.ReadAllBytes(file) : []; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            _ready = new(kind, data, file);
        });
    }

    /// <summary>A piece of music larger than this is passed over. It is held in memory whole while it plays.</summary>
    private const long MostBytes = 96L << 20;

    private static AudioStream Stream(Prepared prepared)
    {
        AudioStream? stream = null;
        try
        {
            if (prepared.Data.Length > 0) stream = prepared.File is { } file ? Piece(file, prepared.Data) : new AudioStreamWav
            {
                Format = AudioStreamWav.FormatEnum.Format16Bits,
                MixRate = AmbienceSynth.SampleRate,
                Stereo = true,
                LoopMode = AudioStreamWav.LoopModeEnum.Forward,
                LoopBegin = 0,
                LoopEnd = prepared.Data.Length / 4,
                Data = prepared.Data,
            };
        }
        catch (Exception e) { GD.Print($"ambient sound not made: {e.GetType().Name}"); }
        // Something that cannot be played is answered with two seconds of silence, so that the next piece gets its turn.
        return stream ?? new AudioStreamWav { Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = 8000, Data = new byte[32000] };
    }

    private static AudioStream? Piece(string file, byte[] data) => Path.GetExtension(file).ToLowerInvariant() switch
    {
        ".ogg" => AudioStreamOggVorbis.LoadFromBuffer(data),
        ".mp3" => new AudioStreamMP3 { Data = data },
        ".wav" => AudioStreamWav.LoadFromBuffer(data),
        _ => null,
    };
}
