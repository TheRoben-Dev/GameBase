namespace App.Ui.Logic;

public enum UiSound { Move, Edge, Launch, Back, MenuOpen, MenuClose, Return }

/// <summary>
/// The UI's sounds, computed instead of recorded: a handful of short tones made from sine sweeps and filtered
/// noise. They are the app's own, weigh nothing in the download, and can be retuned in code.
/// </summary>
public static class SoundSynth
{
    public const int SampleRate = 44100;

    /// <param name="set">Which of the sound styles in <see cref="Atmosphere.SoundSets"/>. Anything else gives the soft one.</param>
    /// <returns>Mono samples, 16 bits each.</returns>
    public static short[] Render(UiSound sound, string set = "soft") => set switch
    {
        "glass" => Glass(sound),
        "retro" => Retro(sound),
        _ => Soft(sound),
    };

    /// <summary>The same gestures as the soft set, struck on glass: a clear tone with a second one above it that is not quite in tune, and a longer ring.</summary>
    private static short[] Glass(UiSound sound) => sound switch
    {
        UiSound.Move => Mix(0.11f, t => 0.20f * Bell(t, 1320, 0.035f)),
        UiSound.Edge => Mix(0.20f, t => 0.24f * Bell(t, 330, 0.06f)),
        UiSound.Launch => Mix(1.1f, t =>
            0.30f * Tone(t, 82, 55, 0.5f) * Pluck(t, 0.004f, 0.18f)
            + 0.16f * Bell(t, 523.25f, 0.30f) + 0.15f * Bell(t - 0.12f, 783.99f, 0.30f)
            + 0.14f * Bell(t - 0.24f, 1046.5f, 0.28f) + 0.12f * Bell(t - 0.36f, 1567.98f, 0.24f)),
        UiSound.Back => Mix(0.20f, t => 0.18f * Bell(t, 880, 0.05f) + 0.10f * Bell(t - 0.04f, 660, 0.05f)),
        UiSound.MenuOpen => Mix(0.34f, t => 0.17f * Bell(t, 783.99f, 0.07f) + 0.17f * Bell(t - 0.08f, 1174.66f, 0.08f)),
        UiSound.MenuClose => Mix(0.34f, t => 0.17f * Bell(t, 1174.66f, 0.07f) + 0.15f * Bell(t - 0.08f, 783.99f, 0.08f)),
        UiSound.Return => Mix(0.6f, t => 0.15f * Bell(t, 1046.5f, 0.12f) + 0.13f * Bell(t - 0.10f, 783.99f, 0.14f) + 0.12f * Bell(t - 0.20f, 523.25f, 0.16f)),
        _ => [],
    };

    /// <summary>Square waves and steps of pitch, as a sound chip of the eighties would have made them. Quieter than it looks: a square is loud.</summary>
    private static short[] Retro(UiSound sound) => sound switch
    {
        UiSound.Move => Mix(0.045f, t => 0.09f * Square(t, 880) * Gate(t, 0.040f)),
        UiSound.Edge => Mix(0.12f, t => 0.11f * Square(t, t < 0.05f ? 147 : 110) * Gate(t, 0.11f)),
        UiSound.Launch => Mix(0.80f, t => 0.10f * Square(t, Steps(t, 0.07f, 262, 330, 392, 523, 659, 784, 1047)) * Gate(t, 0.70f)
            + 0.08f * Square(t, Steps(t, 0.14f, 65, 98, 131, 131)) * Gate(t, 0.56f)),
        UiSound.Back => Mix(0.12f, t => 0.09f * Square(t, Steps(t, 0.05f, 659, 440)) * Gate(t, 0.10f)),
        UiSound.MenuOpen => Mix(0.20f, t => 0.09f * Square(t, Steps(t, 0.06f, 523, 659, 784)) * Gate(t, 0.18f)),
        UiSound.MenuClose => Mix(0.20f, t => 0.09f * Square(t, Steps(t, 0.06f, 784, 659, 523)) * Gate(t, 0.18f)),
        UiSound.Return => Mix(0.40f, t => 0.09f * Square(t, Steps(t, 0.07f, 1047, 784, 659, 523, 392)) * Gate(t, 0.35f)),
        _ => [],
    };

    private static short[] Soft(UiSound sound) => sound switch
    {
        // A soft tick with a hint of pitch: heard on every move, so it has to be nearly nothing.
        UiSound.Move => Mix(0.060f, t => 0.30f * Tone(t, 720, 560, 0.060f) * Pluck(t, 0.002f, 0.022f)
            + 0.06f * Tone(t, 2160, 1900, 0.060f) * Pluck(t, 0.001f, 0.008f)),
        // The end of the row: lower and duller, like touching a wall.
        UiSound.Edge => Mix(0.14f, t => 0.42f * Tone(t, 150, 95, 0.14f) * Pluck(t, 0.003f, 0.05f)),
        // Starting a game: a low push, a rising tone and air on top.
        UiSound.Launch => Mix(0.95f, t =>
            0.40f * Tone(t, 70, 46, 0.5f) * Pluck(t, 0.004f, 0.16f)
            + 0.20f * Tone(t, 196, 392, 0.7f) * Swell(t, 0.30f, 0.95f)
            + 0.13f * Tone(t, 294, 587, 0.7f) * Swell(t, 0.38f, 0.95f)
            + 0.07f * Tone(t, 587, 1174, 0.8f) * Swell(t, 0.50f, 0.95f)),
        UiSound.Back => Mix(0.16f, t => 0.26f * Tone(t, 560, 330, 0.16f) * Pluck(t, 0.003f, 0.05f)),
        UiSound.MenuOpen => Mix(0.22f, t => 0.22f * Tone(t, 392, 392, 1) * Pluck(t, 0.003f, 0.05f)
            + 0.22f * Tone(t - 0.07f, 587, 587, 1) * Pluck(t - 0.07f, 0.003f, 0.06f)),
        UiSound.MenuClose => Mix(0.22f, t => 0.22f * Tone(t, 587, 587, 1) * Pluck(t, 0.003f, 0.05f)
            + 0.20f * Tone(t - 0.07f, 392, 392, 1) * Pluck(t - 0.07f, 0.003f, 0.06f)),
        // Coming back from a game: the launch tone in reverse, shorter.
        UiSound.Return => Mix(0.5f, t => 0.20f * Tone(t, 440, 220, 0.45f) * Pluck(t, 0.02f, 0.16f)
            + 0.10f * Tone(t, 660, 330, 0.45f) * Pluck(t, 0.02f, 0.12f)),
        _ => [],
    };

    private static short[] Mix(float seconds, Func<float, float> voice)
    {
        var samples = new short[(int)(seconds * SampleRate)];
        for (var i = 0; i < samples.Length; i++)
        {
            var t = (float)i / SampleRate;
            // The last few milliseconds always fade to silence, so that no sound ends in a click.
            var tail = Math.Clamp((seconds - t) / 0.008f, 0f, 1f);
            samples[i] = (short)(Math.Clamp(voice(t) * tail, -1f, 1f) * short.MaxValue);
        }
        return samples;
    }

    /// <summary>A sine whose pitch glides from one frequency to another over the given time.</summary>
    private static float Tone(float t, float from, float to, float glide)
    {
        if (t < 0) return 0;
        var k = Math.Clamp(t / glide, 0f, 1f);
        // The phase is the integral of the frequency, which for a linear glide is this.
        var phase = t < glide ? from * t + (to - from) * t * k / 2 : from * glide + (to - from) * glide / 2 + to * (t - glide);
        return MathF.Sin(MathF.Tau * phase);
    }

    /// <summary>A struck tone: the note, a partial a little under three times as high as bells have, and a trace above.</summary>
    private static float Bell(float t, float hz, float decay) => t < 0 ? 0
        : Tone(t, hz, hz, 1) * Pluck(t, 0.002f, decay) + 0.35f * Tone(t, hz * 2.76f, hz * 2.76f, 1) * Pluck(t, 0.001f, decay * 0.45f)
        + 0.12f * Tone(t, hz * 5.4f, hz * 5.4f, 1) * Pluck(t, 0.001f, decay * 0.2f);

    /// <summary>A square wave with its corners rounded a little, so that it does not ring harshly on TV speakers.</summary>
    private static float Square(float t, float hz)
    {
        var x = MathF.Sin(MathF.Tau * hz * t);
        return Math.Clamp(x * 6, -1f, 1f);
    }

    /// <summary>The pitch of a run of notes, each held for the same time. The last one stays.</summary>
    private static float Steps(float t, float each, params ReadOnlySpan<float> notes) => notes[Math.Clamp((int)(t / each), 0, notes.Length - 1)];

    /// <summary>On at once, off within a few milliseconds at the end: the hard edges of a sound chip, without the clicks.</summary>
    private static float Gate(float t, float length) => t < 0 || t > length ? 0 : Math.Clamp(t / 0.002f, 0f, 1f) * Math.Clamp((length - t) / 0.006f, 0f, 1f);

    /// <summary>Fast attack, exponential decay.</summary>
    private static float Pluck(float t, float attack, float decay) =>
        t < 0 ? 0 : MathF.Min(t / attack, 1f) * MathF.Exp(-MathF.Max(0, t - attack) / decay);

    /// <summary>Slow rise to a peak, then a quick fall.</summary>
    private static float Swell(float t, float peak, float end)
    {
        if (t < 0 || t > end) return 0;
        var rise = Math.Clamp(t / peak, 0f, 1f);
        var fall = t <= peak ? 1 : 1 - (t - peak) / (end - peak);
        return rise * rise * fall * fall;
    }
}
