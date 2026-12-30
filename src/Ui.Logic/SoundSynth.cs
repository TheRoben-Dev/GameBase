namespace App.Ui.Logic;

public enum UiSound { Move, Edge, Launch, Back, MenuOpen, MenuClose, Return }

/// <summary>
/// The UI's sounds, computed instead of recorded: a handful of short tones made from sine sweeps and filtered
/// noise. They are the app's own, weigh nothing in the download, and can be retuned in code.
/// </summary>
public static class SoundSynth
{
    public const int SampleRate = 44100;

    /// <returns>Mono samples, 16 bits each.</returns>
    public static short[] Render(UiSound sound) => sound switch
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
