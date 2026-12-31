namespace App.Ui.Logic;

/// <summary>
/// Tells keys that a person pressed from keys that another program made out of a controller. Steam does that while
/// it runs: outside its own games it turns controller buttons into keys and mouse clicks (its "desktop layout"),
/// and it sends them to whatever is in front. For this UI every button would then count twice, and not always as
/// the same thing: a button that means one thing here can arrive as a key that means another.
///
/// The rule: while a controller button is down, and for a moment after one went down or up, keys do not count.
/// Nobody presses a button and a key within a fraction of a second and means both.
/// </summary>
public sealed class PadEcho
{
    /// <summary>How long after a controller button moved a key still counts as its echo.</summary>
    public const double Quiet = 0.3;

    private readonly HashSet<(int Device, int Button)> _down = [];
    private double _movedAt = double.NegativeInfinity;

    public void Button(int device, int button, bool pressed, double now)
    {
        if (pressed) _down.Add((device, button));
        else _down.Remove((device, button));
        _movedAt = now;
    }

    /// <summary>A controller that was taken away can't report letting go any more.</summary>
    public void Gone(int device) => _down.RemoveWhere(b => b.Device == device);

    /// <summary>True while a key is to be taken for a controller's echo.</summary>
    public bool Covers(double now) => _down.Count > 0 || now - _movedAt < Quiet;
}
