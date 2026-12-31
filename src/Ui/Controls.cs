using App.Ui.Logic;
using Godot;

namespace App.Ui;

/// <summary>
/// What each button and key means, in one place. The engine's own "ui_accept" and "ui_cancel" know only keys, not
/// controller buttons (only the directions come with the D-pad and the stick), so nothing here relies on them.
/// Every action listens to all controllers: whichever one is picked up works.
/// </summary>
public static class Controls
{
    public static readonly StringName Accept = "gm_accept", Cancel = "gm_cancel", X = "gm_x", Y = "gm_y", Menu = "gm_menu", Guide = "gm_guide",
        Left = "gm_left", Right = "gm_right", Upper = "gm_up", Lower = "gm_down",
        Previous = "gm_prev", Next = "gm_next", PageBack = "gm_page_prev", PageOn = "gm_page_next";

    /// <summary>The same action from controllers alone. Used while the keyboard writes text, when a key is a letter and not a command.</summary>
    public static StringName PadOnly(StringName action) => action + "_pad";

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
            // The button in the middle. Not one of the user's choosable buttons: it means the quick menu and nothing else.
            ["gm_guide"] = ([], [JoyButton.Guide], null),
            ["gm_left"] = ([Key.Left], [JoyButton.DpadLeft], (JoyAxis.LeftX, -1)),
            ["gm_right"] = ([Key.Right], [JoyButton.DpadRight], (JoyAxis.LeftX, 1)),
            ["gm_up"] = ([Key.Up], [JoyButton.DpadUp], (JoyAxis.LeftY, -1)),
            ["gm_down"] = ([Key.Down], [JoyButton.DpadDown], (JoyAxis.LeftY, 1)),
            ["gm_prev"] = ([Key.Q], [JoyButton.LeftShoulder], null),
            ["gm_next"] = ([Key.E], [JoyButton.RightShoulder], null),
            ["gm_page_prev"] = ([Key.Pageup], [], (JoyAxis.TriggerLeft, 1)),
            ["gm_page_next"] = ([Key.Pagedown], [], (JoyAxis.TriggerRight, 1)),
        };

    /// <summary>Which of the user's choosable actions each engine action is.</summary>
    private static readonly Dictionary<string, string> Choosable = new()
    {
        ["gm_accept"] = ButtonMap.Accept, ["gm_cancel"] = ButtonMap.Cancel, ["gm_x"] = ButtonMap.X, ["gm_y"] = ButtonMap.Y,
        ["gm_menu"] = ButtonMap.Menu, ["gm_prev"] = ButtonMap.Previous, ["gm_next"] = ButtonMap.Next,
    };

    private static IReadOnlyDictionary<string, int> _chosen = ButtonMap.Defaults;

    /// <param name="chosen">The user's own buttons, as <see cref="ButtonMap"/> writes them. Empty for the usual ones.</param>
    public static void Install(string chosen = "")
    {
        _chosen = ButtonMap.Parse(chosen);
        foreach (var (name, (keys, usual, stick)) in Map)
        {
            var buttons = Choosable.TryGetValue(name, out var action) ? [(JoyButton)_chosen[action]] : usual;
            if (InputMap.HasAction(name)) InputMap.EraseAction(name);
            InputMap.AddAction(name, StickThreshold);
            foreach (var key in keys) InputMap.ActionAddEvent(name, new InputEventKey { Keycode = key });
            // Device -1 means every controller.
            foreach (var button in buttons) InputMap.ActionAddEvent(name, new InputEventJoypadButton { ButtonIndex = button, Device = -1 });
            if (stick is { } s) InputMap.ActionAddEvent(name, new InputEventJoypadMotion { Axis = s.Axis, AxisValue = s.Way, Device = -1 });

            var pad = name + "_pad";
            if (InputMap.HasAction(pad)) InputMap.EraseAction(pad);
            InputMap.AddAction(pad, StickThreshold);
            foreach (var button in buttons) InputMap.ActionAddEvent(pad, new InputEventJoypadButton { ButtonIndex = button, Device = -1 });
            if (stick is { } t) InputMap.ActionAddEvent(pad, new InputEventJoypadMotion { Axis = t.Axis, AxisValue = t.Way, Device = -1 });
            // A button that is down while its meaning changes would otherwise stay "down" for its old action for good.
            Input.ActionRelease(name);
            Input.ActionRelease(pad);
        }
    }

    public static bool Down(StringName action) => Input.IsActionPressed(action);

    /// <summary>The action's keys alone, whatever the controllers do.</summary>
    public static bool KeyDown(StringName action)
    {
        if (!Map.TryGetValue(action.ToString(), out var entry)) return false;
        foreach (var key in entry.Keys) if (Input.IsKeyPressed(key)) return true;
        return false;
    }

    /// <summary>What the buttons are called on the device that spoke last, for the hints.</summary>
    public readonly record struct Names(bool Pad)
    {
        public string A => Pad ? Button(ButtonMap.Accept) : "Enter";
        public string B => Pad ? Button(ButtonMap.Cancel) : "Esc";
        public string X => Pad ? Button(ButtonMap.X) : "X";
        public string Y => Pad ? Button(ButtonMap.Y) : "Y";
        public string Menu => Pad ? Button(ButtonMap.Menu) : "Tab";
        public string Previous => Pad ? Button(ButtonMap.Previous) : "Q";
        public string Next => Pad ? Button(ButtonMap.Next) : "E";
        private static string Button(string action) => ButtonMap.NameOf(_chosen[action]);
        public string PageBack => Pad ? "LT" : "PgUp";
        public string PageOn => Pad ? "RT" : "PgDn";
    }
}
