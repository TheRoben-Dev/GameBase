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
