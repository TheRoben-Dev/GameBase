namespace App.Ui.Logic;

/// <summary>
/// Turns a held direction into steps: one at once, then, after a pause, more and faster. The first step never
/// waits, so a tap is answered in the frame it arrives.
/// </summary>
public sealed class NavRepeat
{
    public float InitialDelay { get; init; } = 0.30f;
    public float StartInterval { get; init; } = 0.115f;
    public float MinInterval { get; init; } = 0.055f;
    /// <summary>Each repeat is this much shorter than the one before.</summary>
    public float Acceleration { get; init; } = 0.88f;

    private int _direction;
    private float _wait, _interval;

    /// <param name="direction">-1, 0 or +1.</param>
    /// <returns>How many steps to take in that direction this frame.</returns>
    public int Update(int direction, float dt)
    {
        direction = Math.Sign(direction);
        if (direction != _direction)
        {
            _direction = direction;
            (_wait, _interval) = (InitialDelay, StartInterval);
            return direction == 0 ? 0 : 1;
        }
        if (direction == 0) return 0;

        var steps = 0;
        _wait -= dt;
        // A long frame may owe more than one step, but never a burst that the user did not ask for.
        while (_wait <= 0 && steps < 3)
        {
            steps++;
            _wait += _interval;
            _interval = MathF.Max(MinInterval, _interval * Acceleration);
        }
        if (_wait < 0) _wait = 0;
        return steps;
    }

    public void Reset() => _direction = 0;
}
