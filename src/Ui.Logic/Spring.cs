namespace App.Ui.Logic;

/// <summary>How a spring moves: how fast it answers, and whether it overshoots.</summary>
/// <param name="Frequency">Oscillations per second if nothing damped it. Higher is snappier.</param>
/// <param name="Damping">1 arrives without overshoot. Below 1 overshoots a little and feels alive.</param>
public readonly record struct SpringTuning(float Frequency, float Damping)
{
    /// <summary>Focus moves: quick, with a trace of overshoot.</summary>
    public static readonly SpringTuning Snappy = new(4.2f, 0.82f);
    /// <summary>Large surfaces such as the launch transition: calmer, no visible bounce.</summary>
    public static readonly SpringTuning Smooth = new(2.4f, 0.95f);
    /// <summary>A cover growing into the full screen and back: about half a second, with weight, and no bounce.</summary>
    public static readonly SpringTuning Launch = new(1.45f, 0.96f);
    /// <summary>Colors and backgrounds: slow, never overshoots.</summary>
    public static readonly SpringTuning Gentle = new(1.3f, 1f);
}

/// <summary>
/// A value that follows a target like a mass on a damped spring. The target can change at any moment and the
/// value carries on from where it is, at the speed it has: that is what makes motion interruptible.
///
/// Each step is the exact solution of the spring equation for that time span, not an approximation. A long frame
/// or a stall therefore can't make it explode or behave differently at 60 and 240 Hz.
/// </summary>
public struct Spring(float value)
{
    public float Value = value;
    public float Velocity = 0;

    public void SnapTo(float value) => (Value, Velocity) = (value, 0);

    public float Step(float target, float dt, SpringTuning tuning)
    {
        if (dt <= 0) return Value;
        var w = MathF.Tau * MathF.Max(tuning.Frequency, 0.01f);
        var z = MathF.Max(tuning.Damping, 0.01f);
        var x0 = Value - target;
        var v0 = Velocity;
        float x, v;
        if (z < 0.999f)
        {
            var wd = w * MathF.Sqrt(1 - z * z);
            var decay = MathF.Exp(-z * w * dt);
            var (sin, cos) = MathF.SinCos(wd * dt);
            var b = (v0 + z * w * x0) / wd;
            x = decay * (x0 * cos + b * sin);
            v = decay * (v0 * cos - (z * w * b + x0 * wd) * sin);
        }
        else if (z <= 1.001f)
        {
            var decay = MathF.Exp(-w * dt);
            var c = v0 + w * x0;
            x = decay * (x0 + c * dt);
            v = decay * (v0 - w * c * dt);
        }
        else
        {
            var root = w * MathF.Sqrt(z * z - 1);
            float r1 = -z * w + root, r2 = -z * w - root;
            var c2 = (v0 - r1 * x0) / (r2 - r1);
            var c1 = x0 - c2;
            float e1 = MathF.Exp(r1 * dt), e2 = MathF.Exp(r2 * dt);
            x = c1 * e1 + c2 * e2;
            v = c1 * r1 * e1 + c2 * r2 * e2;
        }
        (Value, Velocity) = (target + x, v);
        return Value;
    }

    /// <summary>True when the value is at the target and at rest, closely enough that nobody could see the difference.</summary>
    public readonly bool IsSettled(float target, float tolerance = 0.001f) =>
        MathF.Abs(Value - target) < tolerance && MathF.Abs(Velocity) < tolerance * 10;
}
