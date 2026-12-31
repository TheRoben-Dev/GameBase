namespace App.Ui.Logic;

/// <summary>
/// The sound of the home screen while nothing plays: a few long loops, computed instead of recorded, like the
/// UI's other sounds. They are the app's own, weigh nothing in the download, and repeat without a seam:
/// every tone and every slow change fits a whole number of times into the loop, and the noise is folded over
/// its own end.
/// </summary>
public static class AmbienceSynth
{
    /// <summary>Half the rate of the UI's short sounds. Nothing in these loops needs the highest octave, and a loop is long.</summary>
    public const int SampleRate = 22050;
    public const float Seconds = 32;
    private const float Fold = 2;

    public static bool Has(string kind) => kind is "drift" or "deep" or "tide" or "rain";

    /// <returns>Stereo samples, left and right in turn, 16 bits each. Empty for a kind that is not computed.</returns>
    public static short[] Render(string kind)
    {
        var frames = (int)(Seconds * SampleRate);
        float[] left = new float[frames], right = new float[frames];
        switch (kind)
        {
            case "drift": Drift(left, right); break;
            case "deep": Deep(left, right); break;
            case "tide": Tide(left, right); break;
            case "rain": Rain(left, right); break;
            default: return [];
        }
        // One level for all of them, so that the volume setting means the same whichever is chosen.
        var peak = 0.0001f;
        for (var i = 0; i < frames; i++) peak = MathF.Max(peak, MathF.Max(MathF.Abs(left[i]), MathF.Abs(right[i])));
        var gain = 0.6f / peak * short.MaxValue;
        var samples = new short[frames * 2];
        for (var i = 0; i < frames; i++)
        {
            samples[i * 2] = (short)(left[i] * gain);
            samples[i * 2 + 1] = (short)(right[i] * gain);
        }
        return samples;
    }

    /// <summary>A warm chord that never quite stands still: each note swells and fades in its own time and wanders between the speakers.</summary>
    private static void Drift(float[] left, float[] right)
    {
        // D, A, D, F sharp, A, E: an open chord with one bright note on top.
        (float Hz, float Level, int Swells, float Phase)[] notes =
        [
            (73.42f, 0.50f, 1, 0.0f), (110.00f, 0.42f, 2, 0.31f), (146.83f, 0.36f, 3, 0.62f),
            (185.00f, 0.26f, 2, 0.85f), (220.00f, 0.22f, 5, 0.17f), (329.63f, 0.12f, 3, 0.48f),
        ];
        foreach (var (hz, level, swells, phase) in notes)
        {
            float a = Whole(hz), b = a + 2 / Seconds, octave = Whole(hz * 2);
            for (var i = 0; i < left.Length; i++)
            {
                var t = (float)i / SampleRate;
                var swell = 0.55f + 0.45f * MathF.Sin(MathF.Tau * (swells * t / Seconds + phase));
                // Two tones a hair apart beat slowly against each other, which is what makes a pad breathe.
                var tone = MathF.Sin(MathF.Tau * a * t) + MathF.Sin(MathF.Tau * b * t + phase * 5) + 0.18f * MathF.Sin(MathF.Tau * octave * t);
                var pan = 0.5f + 0.35f * MathF.Sin(MathF.Tau * ((swells + 1) * t / Seconds + phase * 3));
                var value = tone * swell * swell * level;
                left[i] += value * (1 - pan);
                right[i] += value * pan;
            }
        }
        AddNoise(left, right, seed: 11, level: 0.05f, low: 0.03f, high: 0f, swells: 3);
    }

    /// <summary>Far below, two low tones lean on each other; far above, single notes come and go.</summary>
    private static void Deep(float[] left, float[] right)
    {
        float a = Whole(55f), b = a + 3 / Seconds, c = Whole(82.41f), d = c + 2 / Seconds;
        for (var i = 0; i < left.Length; i++)
        {
            var t = (float)i / SampleRate;
            var slow = 0.6f + 0.4f * MathF.Sin(MathF.Tau * t / Seconds);
            var low = 0.5f * (MathF.Sin(MathF.Tau * a * t) + MathF.Sin(MathF.Tau * b * t)) + 0.28f * slow * (MathF.Sin(MathF.Tau * c * t) + MathF.Sin(MathF.Tau * d * t));
            left[i] += low;
            right[i] += low;
        }
        var random = new Lcg(77);
        float[] scale = [587.33f, 659.25f, 880f, 987.77f, 1174.66f, 1318.51f];
        for (var n = 0; n < 14; n++)
        {
            var at = random.Next() * Seconds;
            var hz = scale[(int)(random.Next() * scale.Length) % scale.Length];
            var pan = 0.15f + random.Next() * 0.7f;
            AddNote(left, right, at, hz, 0.10f + random.Next() * 0.08f, pan, attack: 0.9f, decay: 2.2f);
        }
        AddNoise(left, right, seed: 23, level: 0.07f, low: 0.012f, high: 0f, swells: 2);
    }

    /// <summary>Water coming in and going out, in a slow rhythm that the two speakers do not quite share.</summary>
    private static void Tide(float[] left, float[] right)
    {
        var wash = new float[left.Length];
        var hiss = new float[left.Length];
        Noise(wash, seed: 5, low: 0.05f, high: 0f);
        Noise(hiss, seed: 6, low: 0.35f, high: 0.02f);
        for (var i = 0; i < left.Length; i++)
        {
            var t = (float)i / SampleRate;
            // Four waves in a loop. Each rises fast and runs out slowly, as water does on sand.
            float l = Wave(t / Seconds * 4), r = Wave(t / Seconds * 4 + 0.08f);
            left[i] += wash[i] * (0.25f + l) + hiss[i] * 0.30f * l * l;
            right[i] += wash[i] * (0.25f + r) + hiss[i] * 0.30f * r * r;
        }

        static float Wave(float turns)
        {
            var x = turns - MathF.Floor(turns);
            return x < 0.3f ? MathF.Sin(x / 0.3f * MathF.PI / 2) : MathF.Pow(MathF.Cos((x - 0.3f) / 0.7f * MathF.PI / 2), 1.6f);
        }
    }

    /// <summary>Steady rain on a roof, with single drops close by.</summary>
    private static void Rain(float[] left, float[] right)
    {
        float[] l = new float[left.Length], r = new float[left.Length];
        Noise(l, seed: 31, low: 0.55f, high: 0.08f);
        Noise(r, seed: 32, low: 0.55f, high: 0.08f);
        for (var i = 0; i < left.Length; i++)
        {
            var t = (float)i / SampleRate;
            var gust = 0.8f + 0.2f * MathF.Sin(MathF.Tau * 3 * t / Seconds);
            left[i] += l[i] * 0.5f * gust;
            right[i] += r[i] * 0.5f * gust;
        }
        AddNoise(left, right, seed: 33, level: 0.5f, low: 0.02f, high: 0f, swells: 2);
        var random = new Lcg(909);
        for (var n = 0; n < 150; n++)
        {
            var at = random.Next() * Seconds;
            var hz = 1400 + random.Next() * 2600;
            AddNote(left, right, at, hz, 0.05f + random.Next() * 0.10f, random.Next(), attack: 0.002f, decay: 0.012f + random.Next() * 0.02f);
        }
    }

    /// <summary>The nearest frequency that fits the loop a whole number of times.</summary>
    private static float Whole(float hz) => MathF.Round(hz * Seconds) / Seconds;

    /// <summary>One soft note. A note that runs past the end of the loop carries on at its start.</summary>
    private static void AddNote(float[] left, float[] right, float at, float hz, float level, float pan, float attack, float decay)
    {
        var length = (int)((attack + decay * 6) * SampleRate);
        var start = (int)(at * SampleRate);
        for (var i = 0; i < length; i++)
        {
            var t = (float)i / SampleRate;
            var envelope = t < attack ? t / attack : MathF.Exp(-(t - attack) / decay);
            // The last part fades to nothing, so that the note ends without a step.
            envelope *= Math.Clamp((length - i) / (0.1f * length), 0f, 1f);
            var value = MathF.Sin(MathF.Tau * hz * t) * envelope * level;
            var to = (start + i) % left.Length;
            left[to] += value * (1 - pan);
            right[to] += value * pan;
        }
    }

    private static void AddNoise(float[] left, float[] right, uint seed, float level, float low, float high, int swells)
    {
        float[] l = new float[left.Length], r = new float[left.Length];
        Noise(l, seed, low, high);
        Noise(r, seed + 1000, low, high);
        for (var i = 0; i < left.Length; i++)
        {
            var swell = 0.7f + 0.3f * MathF.Sin(MathF.Tau * swells * i / left.Length);
            left[i] += l[i] * level * swell;
            right[i] += r[i] * level * swell;
        }
    }

    /// <summary>
    /// Noise with its top taken off, and its bottom too where asked, at a level of about 1. It is made a little
    /// longer than the loop and its end is faded into its start, so the loop's two ends meet without a click.
    /// </summary>
    /// <param name="low">How much of each new sample the low-pass lets in: small is dull, 1 is plain noise.</param>
    /// <param name="high">The same for a high-pass that follows. 0 leaves the bottom in.</param>
    private static void Noise(float[] into, uint seed, float low, float high)
    {
        var fold = (int)(Fold * SampleRate);
        var raw = new float[into.Length + fold];
        var random = new Lcg(seed);
        float smooth = 0, slow = 0, sum = 0;
        for (var i = 0; i < raw.Length; i++)
        {
            smooth += (random.Next() * 2 - 1 - smooth) * low;
            slow += (smooth - slow) * high;
            raw[i] = high > 0 ? smooth - slow : smooth;
            sum += raw[i] * raw[i];
        }
        var level = 1 / MathF.Max(MathF.Sqrt(sum / raw.Length), 1e-6f);
        for (var i = 0; i < into.Length; i++)
        {
            var value = raw[i];
            if (i < fold)
            {
                // Equal power: the two parts are unrelated noise, so their levels add as squares.
                var k = (float)i / fold;
                value = value * MathF.Sin(k * MathF.PI / 2) + raw[into.Length + i] * MathF.Cos(k * MathF.PI / 2);
            }
            into[i] = value * level;
        }
    }
}
