namespace App.Ui.Logic;

/// <summary>
/// Paints artwork for games that have none: a cover (portrait) or a hero image (landscape) in the game's own
/// colors and motif. Pure arithmetic on a byte array, so it runs on any worker thread and needs no engine.
/// </summary>
public static class CoverPainter
{
    /// <returns>Pixels as RGBA, 8 bits each, row by row from the top.</returns>
    public static byte[] Paint(CoverDesign design, int width, int height)
    {
        var pixels = new byte[width * height * 4];
        var p = design.Palette;
        var random = new Lcg(design.Seed ^ 0xA5A5A5A5u);
        // A few numbers that stay fixed for the whole image.
        float cx = 0.25f + random.Next() * 0.5f, cy = 0.2f + random.Next() * 0.35f;
        float phase = random.Next() * MathF.Tau, phase2 = random.Next() * MathF.Tau;
        var (sinA, cosA) = MathF.SinCos(design.Angle);
        var aspect = (float)width / height;
        var grain = new Lcg(design.Seed | 1);

        for (var y = 0; y < height; y++)
        {
            var v = (y + 0.5f) / height;
            for (var x = 0; x < width; x++)
            {
                var u = (x + 0.5f) / width;
                // Square coordinates around the motif's center, so circles stay round on any image shape.
                float sx = (u - cx) * aspect, sy = v - cy;
                var color = Rgb.Lerp(p.Primary, p.Deep, Smooth(0.0f, 1.05f, v * 0.85f + 0.1f * MathF.Sin(u * 3 + phase)));

                switch (design.Motif)
                {
                    case CoverMotif.Rings:
                    {
                        var d = MathF.Sqrt(sx * sx + sy * sy);
                        var ring = 0.5f + 0.5f * MathF.Cos(d * (18 + 14 * design.Density) + phase);
                        var fade = 1 - Smooth(0.1f, 0.95f, d);
                        color = Rgb.Lerp(color, p.Secondary, Smooth(0.55f, 0.95f, ring) * fade * 0.75f);
                        color = Rgb.Lerp(color, p.Accent, Smooth(0.12f, 0.0f, d) * 0.9f);
                        break;
                    }
                    case CoverMotif.Bands:
                    {
                        var t = (sx * cosA + sy * sinA) * (3.2f + 2.4f * design.Density) + phase;
                        var band = t - MathF.Floor(t);
                        var index = (int)MathF.Floor(t);
                        var width01 = 0.25f + 0.5f * Hash01((uint)index * 2654435761u ^ design.Seed);
                        var edge = Smooth(0, 0.02f, band) * Smooth(width01, width01 - 0.02f, band);
                        var tone = Hash01((uint)index * 40503u ^ design.Seed) < 0.3f ? p.Accent : p.Secondary;
                        color = Rgb.Lerp(color, tone, edge * (0.35f + 0.45f * (1 - v)));
                        break;
                    }
                    case CoverMotif.Dunes:
                    {
                        // A sun, then ridges from far to near, each darker than the one behind.
                        var d = MathF.Sqrt(sx * sx + sy * sy);
                        color = Rgb.Lerp(color, p.Accent, Smooth(0.16f, 0.145f, d) * 0.9f);
                        color = Rgb.Lerp(color, p.Secondary, Smooth(0.45f, 0.15f, d) * 0.35f);
                        for (var layer = 0; layer < 5; layer++)
                        {
                            var baseline = 0.48f + layer * 0.11f;
                            var ridge = baseline + 0.05f * MathF.Sin(u * (3 + layer * 1.7f) * design.Density * 2 + phase + layer * 1.9f)
                                + 0.025f * MathF.Sin(u * (9 + layer * 3) + phase2 * (layer + 1));
                            var tone = Rgb.Lerp(p.Secondary, p.Deep, (layer + 1) / 5.5f);
                            color = Rgb.Lerp(color, tone, Smooth(ridge - 0.004f, ridge + 0.004f, v));
                        }
                        break;
                    }
                    case CoverMotif.Orbs:
                    {
                        var orbs = new Lcg(design.Seed ^ 0x51ED270Bu);
                        for (var i = 0; i < 4; i++)
                        {
                            float ox = orbs.Next(), oy = orbs.Next() * 0.8f, radius = 0.16f + orbs.Next() * 0.3f;
                            float dx = (u - ox) * aspect, dy = v - oy;
                            var d = MathF.Sqrt(dx * dx + dy * dy);
                            var tone = i % 2 == 0 ? p.Secondary : p.Accent;
                            color = Rgb.Lerp(color, tone, Smooth(radius, radius * 0.2f, d) * (i % 2 == 0 ? 0.6f : 0.35f));
                        }
                        break;
                    }
                    case CoverMotif.Horizon:
                    {
                        const float horizon = 0.56f;
                        var d = MathF.Sqrt((u - 0.5f) * aspect * (u - 0.5f) * aspect + (v - horizon + 0.06f) * (v - horizon + 0.06f));
                        if (v < horizon)
                        {
                            // The sun is cut by a few dark slats, as on an old poster.
                            var slats = v > horizon - 0.16f ? Smooth(0.35f, 0.45f, Frac((v - horizon) * 26)) : 1;
                            color = Rgb.Lerp(color, p.Accent, Smooth(0.2f, 0.19f, d) * slats);
                            color = Rgb.Lerp(color, p.Secondary, Smooth(0.5f, 0.2f, d) * 0.3f);
                        }
                        else
                        {
                            // A floor of lines running to the horizon.
                            var depth = (v - horizon) / (1 - horizon);
                            var across = (u - 0.5f) / (0.08f + depth);
                            var lineX = MathF.Abs(Frac(across * 1.4f * design.Density + 0.5f) - 0.5f);
                            var lineY = MathF.Abs(Frac(1.6f / (0.12f + depth) + phase) - 0.5f);
                            var line = MathF.Max(Smooth(0.035f, 0.0f, lineX), Smooth(0.06f, 0.0f, lineY));
                            color = Rgb.Lerp(p.Deep, p.Secondary, line * (0.25f + 0.6f * depth));
                        }
                        break;
                    }
                    case CoverMotif.Shards:
                    {
                        // Angular cells: the nearest of a few scattered points decides the tone.
                        float rx = sx * cosA - sy * sinA, ry = sx * sinA + sy * cosA;
                        float scale = 2.6f + 2 * design.Density, gx = rx * scale, gy = ry * scale;
                        int ix = (int)MathF.Floor(gx), iy = (int)MathF.Floor(gy);
                        float best = 9, second = 9;
                        uint bestCell = 0;
                        for (var oy = -1; oy <= 1; oy++)
                        for (var ox = -1; ox <= 1; ox++)
                        {
                            var cell = (uint)(ix + ox) * 73856093u ^ (uint)(iy + oy) * 19349663u ^ design.Seed;
                            float px = ix + ox + Hash01(cell), py = iy + oy + Hash01(cell * 31 + 7);
                            var d = MathF.Abs(gx - px) + MathF.Abs(gy - py);
                            if (d < best) (second, best, bestCell) = (best, d, cell);
                            else if (d < second) second = d;
                        }
                        var tone = Hash01(bestCell * 17 + 3);
                        color = Rgb.Lerp(color, tone < 0.2f ? p.Accent : p.Secondary, (0.15f + 0.5f * tone) * (1 - 0.6f * v));
                        color = color.Scale(0.65f + 0.35f * Smooth(0.0f, 0.06f, second - best));
                        break;
                    }
                }

                // Darker toward the bottom, where a title has to stay readable, and toward the corners.
                var corner = ((u - 0.5f) * (u - 0.5f) + (v - 0.5f) * (v - 0.5f)) * 0.9f;
                var shade = (1 - corner) * (1 - 0.45f * Smooth(0.55f, 1f, v));
                var noise = (grain.Next() - 0.5f) * 0.035f;
                var i4 = (y * width + x) * 4;
                pixels[i4] = ToByte(color.R * shade + noise);
                pixels[i4 + 1] = ToByte(color.G * shade + noise);
                pixels[i4 + 2] = ToByte(color.B * shade + noise);
                pixels[i4 + 3] = 255;
            }
        }
        return pixels;
    }

    private static byte ToByte(float value) => (byte)(Math.Clamp(value, 0f, 1f) * 255f + 0.5f);
    private static float Frac(float value) => value - MathF.Floor(value);

    /// <summary>0 below the first edge, 1 above the second, smooth in between. The edges may be given in falling order.</summary>
    private static float Smooth(float edge0, float edge1, float x)
    {
        var t = Math.Clamp((x - edge0) / (edge1 - edge0), 0f, 1f);
        return t * t * (3 - 2 * t);
    }

    private static float Hash01(uint n)
    {
        n ^= n >> 16; n *= 0x7FEB352Du; n ^= n >> 15; n *= 0x846CA68Bu; n ^= n >> 16;
        return (n >> 8) / 16777216f;
    }
}
