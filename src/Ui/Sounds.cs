using System.Runtime.InteropServices;
using App.Ui.Logic;
using Godot;

namespace App.Ui;

/// <summary>Plays the UI's own sounds. They are computed once at start and held in memory, a few hundred kilobytes in all.</summary>
public partial class Sounds : Node
{
    private readonly Dictionary<UiSound, AudioStreamPlayer> _players = [];
    private string _set = "soft";

    public float Volume { get; set; } = 0.7f;

    /// <summary>Which of <see cref="Atmosphere.SoundSets"/>. Changing it computes them anew, which takes a few milliseconds.</summary>
    public string Style
    {
        get => _set;
        set
        {
            if (value == _set) return;
            _set = value;
            if (_players.Count > 0) Fill();
        }
    }

    public override void _Ready()
    {
        foreach (var sound in Enum.GetValues<UiSound>())
        {
            // A fast row of moves must not cut its own sounds off.
            var player = new AudioStreamPlayer { MaxPolyphony = sound == UiSound.Move ? 6 : 2 };
            AddChild(player);
            _players[sound] = player;
        }
        Fill();
    }

    private void Fill()
    {
        foreach (var (sound, player) in _players)
        {
            var samples = SoundSynth.Render(sound, _set);
            player.Stream = new AudioStreamWav
            {
                Format = AudioStreamWav.FormatEnum.Format16Bits,
                MixRate = SoundSynth.SampleRate,
                Stereo = false,
                Data = MemoryMarshal.AsBytes(samples.AsSpan()).ToArray(),
            };
        }
    }

    public void Play(UiSound sound)
    {
        if (Volume <= 0.001f || !_players.TryGetValue(sound, out var player)) return;
        player.VolumeDb = Mathf.LinearToDb(Volume);
        player.Play();
    }
}
