namespace App.Ui.Logic;

/// <summary>
/// The small motions that make the screen feel alive and not merely animated: things that rest still breathe,
/// things that move lean into it, and neighbors follow a little late. All of it is small enough not to be noticed
/// as such, and all of it is left out with reduced motion.
/// </summary>
public static class Organic
{
    /// <summary>One breath of the focused card, in seconds. A resting person's is about this long.</summary>
    public const float BreathSeconds = 4.6f;

    /// <summary>
    /// The focused card's breath, from -1 to 1. It begins only after the focus has rested a moment and grows in
    /// slowly, so that moving along the row is never mixed with it.
    /// </summary>
    /// <param name="rested">Seconds since the focus last moved.</param>
    public static float Breath(float time, float rested)
    {
        var grown = Math.Clamp((rested - 0.9f) / 2.2f, 0f, 1f);
        // Not a plain sine: breathing in is a little quicker than breathing out.
        var phase = time / BreathSeconds * MathF.Tau;
        return grown * grown * (3 - 2 * grown) * MathF.Sin(phase + 0.35f * MathF.Sin(phase));
    }

    /// <summary>How far a card leans into its own movement, in radians. A card at rest stands straight.</summary>
    /// <param name="velocity">Units a second along the row.</param>
    public static float Lean(float velocity)
    {
        const float most = 0.030f;
        // Soft at both ends: slow movement barely leans, and no speed leans further than a hint.
        return most * MathF.Tanh(velocity / 2600f);
    }

    /// <summary>
    /// The spring of a card that many places from the focus. Cards further out answer a little later and softer,
    /// so a move runs through the row like a pull on a string of beads, not like a ruler being shifted.
    /// </summary>
    public static SpringTuning Follow(SpringTuning focus, int distance)
    {
        var far = Math.Min(Math.Abs(distance), 6);
        return new(focus.Frequency * (1 - far * 0.045f), Math.Max(0.6f, focus.Damping - far * 0.012f));
    }

    /// <summary>How far a card that rests floats above or below its place, in units. Each card has its own time.</summary>
    public static float Float(float time, int index, float rested)
    {
        var grown = Math.Clamp((rested - 1.5f) / 3f, 0f, 1f);
        return grown * 2.2f * MathF.Sin(time * 0.55f + index * 1.9f);
    }

    /// <summary>
    /// The light that passes over a card once when it takes the focus: where it is, from 0 to 1 across the card, or
    /// a value outside that range when it is not there.
    /// </summary>
    /// <param name="since">Seconds since the card took the focus.</param>
    public static float Sheen(float since)
    {
        const float wait = 0.12f, length = 0.75f;
        if (since < wait || since > wait + length) return -1;
        var k = (since - wait) / length;
        // Quick at first, slowing as it leaves.
        return 1 - (1 - k) * (1 - k);
    }

    /// <summary>How far the text of a list's row is drawn toward the highlight, 0 to 1, by its distance from it in rows.</summary>
    public static float Pull(float rowsAway)
    {
        var near = MathF.Max(0, 1 - MathF.Abs(rowsAway));
        return near * near * (3 - 2 * near);
    }
}
