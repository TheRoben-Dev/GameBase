using App.Protocol;
using App.Ui.Logic;
using Godot;

namespace App.Ui;

/// <summary>
/// Passes on to the Host what controllers do that the Host cannot read itself. The Host reads XInput controllers
/// on its own, which keeps the way out independent of this program. Every other kind (PlayStation, Switch Pro,
/// controllers in their own modes) is known to the engine's controller database, so this program reads those
/// and reports them, also while a game is in front. The Host then counts them for the held combination that
/// leaves the session and for the controller-as-mouse mode.
///
/// The Guide button is the exception: the Host's documented way of reading XInput controllers does not have it, so
/// it is reported for every controller, and the Host opens the quick menu on it.
/// </summary>
public sealed class PadRelay
{
    private static readonly (JoyButton Button, int Bit)[] Buttons =
    [
        (JoyButton.DpadUp, 0x0001), (JoyButton.DpadDown, 0x0002), (JoyButton.DpadLeft, 0x0004), (JoyButton.DpadRight, 0x0008),
        (JoyButton.Start, 0x0010), (JoyButton.Back, 0x0020), (JoyButton.LeftStick, 0x0040), (JoyButton.RightStick, 0x0080),
        (JoyButton.LeftShoulder, 0x0100), (JoyButton.RightShoulder, 0x0200),
        (JoyButton.A, 0x1000), (JoyButton.B, 0x2000), (JoyButton.X, 0x4000), (JoyButton.Y, 0x8000),
    ];

    private readonly PadRelayPolicy _policy = new();
    private const int Guide = 0x0400;
    private readonly List<int> _mine = [], _all = [];
    private bool _listed;

    /// <summary>For the scripted run: a controller that exists only as events handed to the engine.</summary>
    public int? Pretend { get => _pretend; set => (_pretend, _listed) = (value, false); }
    private int? _pretend;

    /// <summary>How many connected controllers the Host cannot read itself.</summary>
    public int Count { get { List(); return _mine.Count; } }

    public PadRelay() => Input.JoyConnectionChanged += (_, _) => _listed = false;

    private void List()
    {
        if (_listed) return;
        _listed = true;
        _mine.Clear();
        _all.Clear();
        foreach (var device in Input.GetConnectedJoypads())
        {
            _all.Add(device);
            // On Windows the engine says which controllers are XInput devices. Those are the Host's.
            if (!Input.GetJoyInfo(device).ContainsKey("xinput_index")) _mine.Add(device);
        }
        if (Pretend is { } pretend && !_mine.Contains(pretend)) _mine.Add(pretend);
        if (Pretend is { } also && !_all.Contains(also)) _all.Add(also);
    }

    /// <summary>Called every frame, also while idle behind a game. Does nothing at all while every such controller is at rest.</summary>
    public void Step(HostLink link, double nowMs)
    {
        List();
        var all = default(RelayedPad);
        foreach (var device in _mine)
        {
            var buttons = 0;
            foreach (var (button, bit) in Buttons) if (Input.IsJoyButtonPressed(device, button)) buttons |= bit;
            // The engine counts down as positive. The Host, like XInput, counts up as positive.
            all = all.With(new(buttons, Input.GetJoyAxis(device, JoyAxis.LeftX), -Input.GetJoyAxis(device, JoyAxis.LeftY),
                Input.GetJoyAxis(device, JoyAxis.RightX), -Input.GetJoyAxis(device, JoyAxis.RightY)));
        }
        foreach (var device in _all)
            if (Input.IsJoyButtonPressed(device, JoyButton.Guide)) all = all with { Buttons = all.Buttons | Guide };
        if (_policy.Next(all, nowMs) is { } send && !link.Lost)
            link.Send(new ReportPad(send.Buttons, send.LeftX, send.LeftY, send.RightX, send.RightY));
    }
}
