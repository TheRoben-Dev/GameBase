namespace App.Ui.Logic;

/// <summary>
/// Counts frames that took longer than the screen's refresh interval allows. The UI keeps this running, so
/// "smooth" is a number in the log and not an impression.
/// </summary>
public sealed class FrameStats(double refreshHz)
{
    private readonly double _interval = 1.0 / Math.Clamp(refreshHz, 24, 1000);

    public int Frames { get; private set; }
    /// <summary>Frames that were on screen for at least one refresh longer than they should have been.</summary>
    public int Missed { get; private set; }
    public double WorstFrameMs { get; private set; }
    /// <summary>The longest time the UI's own code took within one frame.</summary>
    public double WorstWorkMs { get; private set; }
    public double TotalWorkMs { get; private set; }
    public double AverageWorkMs => Frames == 0 ? 0 : TotalWorkMs / Frames;
    public double RefreshHz { get; } = Math.Clamp(refreshHz, 24, 1000);

    /// <param name="delta">Time since the previous frame, in seconds.</param>
    /// <param name="workMs">Time the UI's own code took in this frame.</param>
    public void Add(double delta, double workMs)
    {
        Frames++;
        // Half an interval of slack: timers jitter, and a frame is only missed when a whole refresh went by without it.
        if (delta > _interval * 1.5) Missed += Math.Max(1, (int)Math.Round(delta / _interval) - 1);
        WorstFrameMs = Math.Max(WorstFrameMs, delta * 1000);
        WorstWorkMs = Math.Max(WorstWorkMs, workMs);
        TotalWorkMs += workMs;
    }

    public void Reset() => (Frames, Missed, WorstFrameMs, WorstWorkMs, TotalWorkMs) = (0, 0, 0, 0, 0);

    public override string ToString() =>
        FormattableString.Invariant($"{Frames} frames, {Missed} missed, worst frame {WorstFrameMs:0.0} ms, own work worst {WorstWorkMs:0.00} ms, average {(Frames == 0 ? 0 : TotalWorkMs / Frames):0.000} ms");
}
