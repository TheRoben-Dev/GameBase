namespace App.Ui.Logic;

/// <summary>One controller state in the Host's terms: buttons with XInput's bit values, sticks from -1 to 1, up and right positive.</summary>
public readonly record struct RelayedPad(int Buttons, float LeftX, float LeftY, float RightX, float RightY)
{
    /// <summary>Below this a stick counts as let go. Worn sticks rest a little off the middle.</summary>
    public const float Rest = 0.12f;

    public bool AtRest => Buttons == 0 && Math.Abs(LeftX) < Rest && Math.Abs(LeftY) < Rest && Math.Abs(RightX) < Rest && Math.Abs(RightY) < Rest;

    /// <summary>Several controllers act as one: whichever the user picks up works.</summary>
    public RelayedPad With(RelayedPad other) => new(Buttons | other.Buttons,
        Math.Clamp(LeftX + other.LeftX, -1, 1), Math.Clamp(LeftY + other.LeftY, -1, 1),
        Math.Clamp(RightX + other.RightX, -1, 1), Math.Clamp(RightY + other.RightY, -1, 1));
}

/// <summary>
/// Decides when the UI tells the Host what a controller is doing. Nothing is sent while every controller is at
/// rest, which is nearly always. While something is held, the Host hears of every change and at least every
/// tenth of a second, because it forgets a report after a moment (so that a UI that stops can't leave a button held).
/// </summary>
public sealed class PadRelayPolicy
{
    public const double RepeatMs = 100;
    private const float Step = 0.02f;
    private RelayedPad _sent;
    private double _sentAt = double.NegativeInfinity;
    private bool _active;

    /// <summary>Returns what to send now, or nothing.</summary>
    public RelayedPad? Next(RelayedPad now, double nowMs)
    {
        if (now.AtRest)
        {
            if (!_active) return null;
            // Once more at rest, so that the Host lets go at once instead of waiting for the report to age.
            _active = false;
            return Sent(default, nowMs);
        }
        var changed = !_active || now.Buttons != _sent.Buttons
            || Math.Abs(now.LeftX - _sent.LeftX) > Step || Math.Abs(now.LeftY - _sent.LeftY) > Step
            || Math.Abs(now.RightX - _sent.RightX) > Step || Math.Abs(now.RightY - _sent.RightY) > Step;
        if (!changed && nowMs - _sentAt < RepeatMs) return null;
        _active = true;
        return Sent(now, nowMs);
    }

    private RelayedPad Sent(RelayedPad pad, double nowMs)
    {
        (_sent, _sentAt) = (pad, nowMs);
        return pad;
    }
}
