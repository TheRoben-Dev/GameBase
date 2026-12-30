namespace App.Ui.Logic;

public readonly record struct Rgb(float R, float G, float B)
{
    public static Rgb Lerp(Rgb a, Rgb b, float t) => new(a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t);
    public Rgb Scale(float f) => new(R * f, G * f, B * f);

    /// <param name="h">Hue in degrees.</param>
    public static Rgb FromHsl(float h, float s, float l)
    {
        h = ((h % 360) + 360) % 360 / 60f;
        var c = (1 - MathF.Abs(2 * l - 1)) * s;
        var x = c * (1 - MathF.Abs(h % 2 - 1));
        var (r, g, b) = (int)h switch
        {
            0 => (c, x, 0f), 1 => (x, c, 0f), 2 => (0f, c, x), 3 => (0f, x, c), 4 => (x, 0f, c), _ => (c, 0f, x),
        };
        var m = l - c / 2;
        return new(r + m, g + m, b + m);
    }
}

/// <summary>The colors a game brings to the screen: its cover, the backdrop behind the home row, the focus glow.</summary>
/// <param name="Deep">Darkest tone, for the far background.</param>
/// <param name="Accent">The one bright tone, for the focus glow and small highlights.</param>
public readonly record struct Palette(Rgb Deep, Rgb Primary, Rgb Secondary, Rgb Accent)
{
    /// <summary>
    /// The colors of a real picture, brought into the same ranges of lightness as the painted covers' palettes,
    /// so that the background behind a game takes its mood from the game's own cover and text stays readable.
    /// </summary>
    /// <param name="rgba">Four bytes a pixel, rows from the top.</param>
    public static Palette FromPicture(ReadOnlySpan<byte> rgba, int width, int height)
    {
        if (width <= 0 || height <= 0 || rgba.Length < (long)width * height * 4) return Neutral;
        // Vivid pixels decide the hue; grey ones would only wash it out. The upper and lower halves give two tones.
        Span<double> sums = stackalloc double[8];
        int stepX = Math.Max(1, width / 48), stepY = Math.Max(1, height / 48);
        for (var y = 0; y < height; y += stepY)
            for (var x = 0; x < width; x += stepX)
            {
                var i = (y * width + x) * 4;
                float r = rgba[i] / 255f, g = rgba[i + 1] / 255f, b = rgba[i + 2] / 255f;
                float max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
                var weight = 0.02 + (max - min) * (0.25 + max);
                var o = y * 2 < height ? 0 : 4;
                sums[o] += r * weight; sums[o + 1] += g * weight; sums[o + 2] += b * weight; sums[o + 3] += weight;
            }
        var top = Mean(sums[..4]);
        var bottom = Mean(sums[4..]);
        var (h1, s1, _) = ToHsl(top);
        var (h2, s2, _) = ToHsl(bottom);
        // A picture without any color to speak of gets a quiet, slightly cool grey.
        if (s1 < 0.08f && s2 < 0.08f) (h1, h2, s1, s2) = (220, 235, 0.10f, 0.10f);
        else if (s1 < 0.08f) (h1, s1) = (h2, s2 * 0.6f);
        else if (s2 < 0.08f) (h2, s2) = (h1, s1 * 0.6f);
        s1 = Math.Clamp(s1 * 1.15f, 0.10f, 0.80f);
        s2 = Math.Clamp(s2 * 1.15f, 0.10f, 0.80f);
        return new(Rgb.FromHsl(h1 + 8, s1 * 0.7f, 0.07f), Rgb.FromHsl(h1, s1, 0.40f), Rgb.FromHsl(h2, s2 * 0.9f, 0.54f), Rgb.FromHsl(h2 + 20, Math.Max(s2, 0.5f), 0.72f));
    }

    private static Rgb Mean(ReadOnlySpan<double> sum) => sum[3] <= 0 ? new(0, 0, 0) : new((float)(sum[0] / sum[3]), (float)(sum[1] / sum[3]), (float)(sum[2] / sum[3]));

    /// <summary>Hue in degrees, saturation and lightness from 0 to 1.</summary>
    public static (float H, float S, float L) ToHsl(Rgb c)
    {
        float max = Math.Max(c.R, Math.Max(c.G, c.B)), min = Math.Min(c.R, Math.Min(c.G, c.B)), l = (max + min) / 2, d = max - min;
        if (d < 1e-5f) return (0, 0, l);
        var s = d / (1 - Math.Abs(2 * l - 1));
        var h = max == c.R ? (c.G - c.B) / d % 6 : max == c.G ? (c.B - c.R) / d + 2 : (c.R - c.G) / d + 4;
        h *= 60;
        return (h < 0 ? h + 360 : h, Math.Clamp(s, 0, 1), l);
    }

    /// <summary>The app's own colors, shown before any game has focus.</summary>
    public static readonly Palette Neutral = new(new(0.02f, 0.03f, 0.06f), new(0.10f, 0.16f, 0.32f), new(0.20f, 0.12f, 0.34f), new(0.55f, 0.75f, 1f));
}

public enum CoverMotif { Rings, Bands, Dunes, Orbs, Horizon, Shards }

/// <summary>
/// Everything that decides how a generated cover looks. Derived from the game's ID alone, so a game looks the
/// same on every start and on every PC, with no stored state.
/// </summary>
public sealed record CoverDesign(Palette Palette, CoverMotif Motif, float Angle, float Density, uint Seed)
{
    public static CoverDesign For(string gameId)
    {
        var seed = Hash(gameId);
        var random = new Lcg(seed);
        var hue = random.Next() * 360;
        // The second hue sits a clear step away, never opposite: neighbors on the color wheel look designed, opposites look loud.
        var other = hue + (random.Next() < 0.5f ? 1 : -1) * (28 + random.Next() * 70);
        var saturation = 0.55f + random.Next() * 0.3f;
        var palette = new Palette(
            Rgb.FromHsl(hue + 8, saturation * 0.7f, 0.07f),
            Rgb.FromHsl(hue, saturation, 0.36f + random.Next() * 0.10f),
            Rgb.FromHsl(other, saturation * 0.9f, 0.50f + random.Next() * 0.10f),
            Rgb.FromHsl(other + 20, 0.9f, 0.72f));
        var motif = (CoverMotif)(int)(random.Next() * 6 % 6);
        return new(palette, motif, random.Next() * MathF.Tau, 0.6f + random.Next() * 0.8f, seed);
    }

    /// <summary>FNV-1a. string.GetHashCode differs from run to run, which would give every start new covers.</summary>
    public static uint Hash(string text)
    {
        var hash = 2166136261u;
        foreach (var c in text)
        {
            hash ^= c;
            hash *= 16777619u;
        }
        return hash;
    }
}

/// <summary>A tiny repeatable random source.</summary>
public struct Lcg(uint seed)
{
    private uint _state = seed == 0 ? 0x9E3779B9u : seed;

    /// <returns>A number from 0 up to, but not including, 1.</returns>
    public float Next()
    {
        // xorshift32
        _state ^= _state << 13;
        _state ^= _state >> 17;
        _state ^= _state << 5;
        return (_state >> 8) / 16777216f;
    }
}
