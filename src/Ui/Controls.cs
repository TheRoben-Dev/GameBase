using Godot;

namespace App.Ui;

/// <summary>
/// What each button and key means, in one place. The engine's own "ui_accept" and "ui_cancel" know only keys, not
/// controller buttons (only the directions come with the D-pad and the stick), so nothing here relies on them.
/// Every action listens to all controllers: whichever one is picked up works.
/// </summary>
public static class Controls
{
    public static readonly StringName Accept = "gm_accept", Cancel = "gm_cancel", X = "gm_x", Y = "gm_y", Menu = "gm_menu",
        Left = "gm_left", Right = "gm_right", Upper = "gm_up", Lower = "gm_down";

    private const float StickThreshold = 0.5f;

    /// <summary>The buttons are named by where they sit: A is the lower face button on every controller.</summary>
    public static readonly IReadOnlyDictionary<string, (Key[] Keys, JoyButton[] Buttons, (JoyAxis Axis, float Way)? Stick)> Map =
        new Dictionary<string, (Key[], JoyButton[], (JoyAxis, float)?)>
        {
            ["gm_accept"] = ([Key.Enter, Key.KpEnter, Key.Space], [JoyButton.A], null),
            ["gm_cancel"] = ([Key.Escape], [JoyButton.B], null),
            ["gm_x"] = ([Key.X], [JoyButton.X], null),
            ["gm_y"] = ([Key.Y], [JoyButton.Y], null),
            ["gm_menu"] = ([Key.Tab], [JoyButton.Start], null),
            ["gm_left"] = ([Key.Left], [JoyButton.DpadLeft], (JoyAxis.LeftX, -1)),
            ["gm_right"] = ([Key.Right], [JoyButton.DpadRight], (JoyAxis.LeftX, 1)),
            ["gm_up"] = ([Key.Up], [JoyButton.DpadUp], (JoyAxis.LeftY, -1)),
            ["gm_down"] = ([Key.Down], [JoyButton.DpadDown], (JoyAxis.LeftY, 1)),
        };

    public static void Install()
    {
        foreach (var (name, (keys, buttons, stick)) in Map)
        {
            if (InputMap.HasAction(name)) InputMap.EraseAction(name);
            InputMap.AddAction(name, StickThreshold);
            foreach (var key in keys) InputMap.ActionAddEvent(name, new InputEventKey { Keycode = key });
            // Device -1 means every controller.
            foreach (var button in buttons) InputMap.ActionAddEvent(name, new InputEventJoypadButton { ButtonIndex = button, Device = -1 });
            if (stick is { } s) InputMap.ActionAddEvent(name, new InputEventJoypadMotion { Axis = s.Axis, AxisValue = s.Way, Device = -1 });
        }
    }

    public static bool Down(StringName action) => Input.IsActionPressed(action);
}
