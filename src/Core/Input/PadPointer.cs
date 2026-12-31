namespace App.Core.Input;

/// <summary>One reading of a controller. Sticks run from -1 to 1, with up and right positive.</summary>
public readonly record struct PadState(PadButtons Buttons, float LeftX, float LeftY, float RightX, float RightY);

[Flags]
public enum MouseButtons { None = 0, Left = 1, Right = 2 }

/// <summary>What the pointer should do after one controller reading.</summary>
/// <param name="MoveX">Pixels to the right.</param>
/// <param name="MoveY">Pixels down.</param>
/// <param name="Wheel">Wheel steps in Windows' unit: 120 is one notch, positive scrolls up.</param>
/// <param name="Keys">Virtual keys to press and release once.</param>
/// <param name="AskText">The user pressed the button that asks for the on-screen keyboard. Not input for Windows: the session engine acts on it.</param>
public readonly record struct PointerActions(int MoveX, int MoveY, int Wheel, MouseButtons Press, MouseButtons Release, IReadOnlyList<int> Keys, bool AskText = false)
{
    /// <summary>Nothing to send to Windows.</summary>
    public bool IsNothing => MoveX == 0 && MoveY == 0 && Wheel == 0 && Press == 0 && Release == 0 && Keys.Count == 0;
}

/// <summary>
/// One button asks for the on-screen keyboard while the controller is a mouse. It counts when it is pressed and let
/// go alone: the same button is part of the combination that switches the mouse mode, and that must not ask.
/// </summary>
public sealed class TextButton
{
    public const PadButtons Button = PadButtons.RightThumb;
    private bool _down, _alone;

    /// <returns>True once, when the button is let go after a press that no other button joined.</returns>
    public bool Update(PadButtons held)
    {
        var down = held.HasFlag(Button);
        var others = (held & ~Button) != PadButtons.None;
        var asked = false;
        if (down && !_down) _alone = !others;
        else if (down && others) _alone = false;
        else if (!down && _down) asked = _alone && !others;
        _down = down;
        return asked;
    }

    /// <summary>What is held now does not count: only a new press does.</summary>
    public void Begin(PadButtons held) => (_down, _alone) = (held.HasFlag(Button), false);
}

/// <summary>
/// Lets a controller drive the mouse pointer, for the launcher or dialog that stands between the user and a game:
/// left stick moves, A clicks (hold to drag), X is the right button, the right stick scrolls, the D-pad sends arrow
/// keys, B is Escape, Y is Enter, the left bumper is Backspace and the right bumper is Tab. Pressing the right stick
/// asks for the on-screen keyboard. Pure arithmetic; the platform layer turns the result into input events.
/// </summary>
public sealed class PadPointer
{
    private const int Backspace = 0x08, Tab = 0x09, Escape = 0x1B, Enter = 0x0D, Left = 0x25, Up = 0x26, Right = 0x27, Down = 0x28;
    private readonly TextButton _text = new();
    private static readonly (PadButtons Button, int Key)[] KeyButtons =
    [
        (PadButtons.B, Escape), (PadButtons.Y, Enter), (PadButtons.LeftShoulder, Backspace), (PadButtons.RightShoulder, Tab),
        (PadButtons.DpadLeft, Left), (PadButtons.DpadUp, Up), (PadButtons.DpadRight, Right), (PadButtons.DpadDown, Down),
    ];

    /// <summary>Stick movement below this is wear and resting thumbs, not intent. XInput's own figure is about 0.24.</summary>
    public float DeadZone { get; init; } = 0.24f;
    /// <summary>Pixels per second with the stick fully pushed.</summary>
    public float MaxSpeed { get; init; } = 1500;
    /// <summary>Above 1, small stick movements become finer than large ones, which is what lets one stick both aim and travel.</summary>
    public float Curve { get; init; } = 2.2f;
    public float WheelNotchesPerSecond { get; init; } = 14;
    public float KeyRepeatDelay { get; init; } = 0.4f;
    public float KeyRepeatInterval { get; init; } = 0.09f;

    private readonly List<int> _keys = [];
    private PadButtons _previous;
    private float _restX, _restY, _restWheel, _keyHeld;
    private int _repeatKey;

    public PointerActions Update(PadState pad, float dt)
    {
        var (dx, dy) = Shape(pad.LeftX, pad.LeftY);
        // Whole pixels go out, the fractions wait for the next reading, so slow movement stays smooth.
        _restX += dx * MaxSpeed * dt;
        _restY -= dy * MaxSpeed * dt;
        var (moveX, moveY) = ((int)_restX, (int)_restY);
        (_restX, _restY) = (_restX - moveX, _restY - moveY);

        var (_, scroll) = Shape(0, pad.RightY);
        _restWheel += scroll * WheelNotchesPerSecond * 120 * dt;
        var wheel = (int)(_restWheel / 30) * 30;
        _restWheel -= wheel;

        var pressed = pad.Buttons & ~_previous;
        var released = _previous & ~pad.Buttons;
        _previous = pad.Buttons;
        var press = (pressed.HasFlag(PadButtons.A) ? MouseButtons.Left : 0) | (pressed.HasFlag(PadButtons.X) ? MouseButtons.Right : 0);
        var release = (released.HasFlag(PadButtons.A) ? MouseButtons.Left : 0) | (released.HasFlag(PadButtons.X) ? MouseButtons.Right : 0);

        _keys.Clear();
        var held = 0;
        foreach (var (button, key) in KeyButtons)
        {
            if (pressed.HasFlag(button)) { _keys.Add(key); (_repeatKey, _keyHeld) = (key, 0); }
            if (pad.Buttons.HasFlag(button) && key == _repeatKey) held = key;
        }
        // Arrow keys and Backspace repeat while held, as on a keyboard. Escape, Enter and Tab never do.
        if (held is (>= Left and <= Down) or Backspace)
        {
            var before = _keyHeld;
            _keyHeld += dt;
            if (_keyHeld >= KeyRepeatDelay && Ticks(_keyHeld) > Ticks(before) && !_keys.Contains(held)) _keys.Add(held);
        }
        else if (held == 0) _repeatKey = 0;

        return new(moveX, moveY, wheel, press, release, _keys.Count == 0 ? [] : [.. _keys], _text.Update(pad.Buttons));
    }

    private int Ticks(float heldFor) => heldFor < KeyRepeatDelay ? -1 : (int)((heldFor - KeyRepeatDelay) / KeyRepeatInterval);

    /// <summary>Lets go of everything. Called when the mode ends, so that no button stays down in whatever comes next.</summary>
    public PointerActions Release()
    {
        var release = (_previous.HasFlag(PadButtons.A) ? MouseButtons.Left : 0) | (_previous.HasFlag(PadButtons.X) ? MouseButtons.Right : 0);
        (_previous, _restX, _restY, _restWheel, _repeatKey) = (PadButtons.None, 0, 0, 0, 0);
        return new(0, 0, 0, MouseButtons.None, release, []);
    }

    /// <summary>
    /// Buttons that were already down when the mode began must not click. This marks them as seen, so only a new
    /// press counts.
    /// </summary>
    public void Begin(PadButtons heldNow)
    {
        _previous = heldNow;
        _text.Begin(heldNow);
    }

    private (float X, float Y) Shape(float x, float y)
    {
        var length = MathF.Sqrt(x * x + y * y);
        if (length <= DeadZone) return (0, 0);
        // Measured from the edge of the dead zone, so that movement starts at zero and not with a jump.
        var amount = MathF.Pow(MathF.Min((length - DeadZone) / (1 - DeadZone), 1), Curve);
        return (x / length * amount, y / length * amount);
    }
}
