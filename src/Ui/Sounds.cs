using System.Runtime.InteropServices;
using App.Ui.Logic;
using Godot;

namespace App.Ui;

/// <summary>Plays the UI's own sounds. They are computed once at start and held in memory, a few hundred kilobytes in all.</summary>
public partial class Sounds : Node
{
    private readonly Dictionary<UiSound, AudioStreamPlayer> _players = [];

    public float Volume { get; set; } = 0.7f;

    public override void _Ready()
    {
        foreach (var sound in Enum.GetValues<UiSound>())
        {
            var samples = SoundSynth.Render(sound);
            var stream = new AudioStreamWav
            {
                Format = AudioStreamWav.FormatEnum.Format16Bits,
                MixRate = SoundSynth.SampleRate,
                Stereo = false,
                Data = MemoryMarshal.AsBytes(samples.AsSpan()).ToArray(),
            };
            // A fast row of moves must not cut its own sounds off.
            var player = new AudioStreamPlayer { Stream = stream, MaxPolyphony = sound == UiSound.Move ? 6 : 2 };
            AddChild(player);
            _players[sound] = player;
        }
    }

    public void Play(UiSound sound)
    {
        if (Volume <= 0.001f || !_players.TryGetValue(sound, out var player)) return;
        player.VolumeDb = Mathf.LinearToDb(Volume);
        player.Play();
    }
}
