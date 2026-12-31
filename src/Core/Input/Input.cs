namespace App.Core.Input;

/// <summary>Controller buttons, with the bit values that XInput uses.</summary>
[Flags]
public enum PadButtons : ushort
{
    None = 0,
    DpadUp = 0x0001, DpadDown = 0x0002, DpadLeft = 0x0004, DpadRight = 0x0008,
    Start = 0x0010, Back = 0x0020, LeftThumb = 0x0040, RightThumb = 0x0080,
    LeftShoulder = 0x0100, RightShoulder = 0x0200,
    /// <summary>The button in the middle with the maker's sign. XInput's documented state never has it; only the UI reports it.</summary>
    Guide = 0x0400,
    A = 0x1000, B = 0x2000, X = 0x4000, Y = 0x8000,
}

public enum InputSignal
{
    /// <summary>Open or close the quick menu.</summary>
    Menu,
    /// <summary>Leave the session and return to the desktop, now.</summary>
    Exit,
    /// <summary>Switch the controller-as-mouse mode on or off.</summary>
    Pointer,
    /// <summary>The user wants to write into the window in front, which is not ours and has no keyboard for a controller.</summary>
    Type,
}

[Flags]
public enum KeyModifiers { None = 0, Alt = 1, Control = 2, Shift = 4, Win = 8 }

/// <summary>A keyboard shortcut as modifiers plus one Windows virtual-key code.</summary>
public sealed record Shortcut(KeyModifiers Modifiers, int VirtualKey)
{
    private static readonly Dictionary<string, int> Keys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["backspace"] = 0x08, ["tab"] = 0x09, ["enter"] = 0x0D, ["pause"] = 0x13, ["escape"] = 0x1B, ["esc"] = 0x1B,
        ["space"] = 0x20, ["pageup"] = 0x21, ["pagedown"] = 0x22, ["end"] = 0x23, ["home"] = 0x24,
        ["insert"] = 0x2D, ["delete"] = 0x2E, ["del"] = 0x2E,
    };

    /// <summary>Reads text like "ctrl+alt+backspace". Null when it is not a usable shortcut.</summary>
    public static Shortcut? Parse(string text)
    {
        var modifiers = KeyModifiers.None;
        int? key = null;
        foreach (var part in text.Split('+', StringSplitOptions.TrimEntries))
        {
            switch (part.ToLowerInvariant())
            {
                case "ctrl" or "control": modifiers |= KeyModifiers.Control; continue;
                case "alt": modifiers |= KeyModifiers.Alt; continue;
                case "shift": modifiers |= KeyModifiers.Shift; continue;
                case "win": modifiers |= KeyModifiers.Win; continue;
            }
            if (key is not null) return null;
            if (Keys.TryGetValue(part, out var named)) key = named;
            else if (part.Length == 1 && char.IsAsciiLetterOrDigit(part[0])) key = char.ToUpperInvariant(part[0]);
            else if (part.Length is 2 or 3 && part[0] is 'f' or 'F' && int.TryParse(part[1..], out var f) && f is >= 1 and <= 24) key = 0x70 + f - 1;
            else return null;
        }
        // A shortcut without a modifier would take a plain key away from every game.
        return key is { } vk && modifiers != KeyModifiers.None ? new(modifiers, vk) : null;
    }

    /// <summary>Reads text like "back+start". Null when a name is unknown or nothing is named.</summary>
    public static PadButtons? ParseButtons(string text)
    {
        var buttons = PadButtons.None;
        foreach (var part in text.Split('+', StringSplitOptions.TrimEntries))
        {
            // Guide is no part of a combination: the Host cannot read it from an XInput controller by itself.
            if (!Enum.TryParse<PadButtons>(part, ignoreCase: true, out var button) || button is PadButtons.None or PadButtons.Guide || int.TryParse(part, out _)) return null;
            buttons |= button;
        }
        return buttons == PadButtons.None ? null : buttons;
    }
}

/// <summary>
/// Turns "these buttons are held on one controller" into signals: the menu after a short hold, the exit when the
/// hold goes on. Each fires once per press. With <paramref name="guide"/>, a press of the Guide button is the menu
/// signal too, at once.
/// </summary>
public sealed class HoldDetector(PadButtons combo, TimeSpan menuHold, TimeSpan exitHold, bool guide = false)
{
    private DateTimeOffset? _since;
    private bool _menuFired, _exitFired, _guideDown;

    public InputSignal? Update(PadButtons held, DateTimeOffset now)
    {
        var guideDown = guide && (held & PadButtons.Guide) != 0;
        InputSignal? pressed = guideDown && !_guideDown ? InputSignal.Menu : null;
        _guideDown = guideDown;
        // The combination comes first: the way out must never wait behind anything.
        return Combination(held, now) ?? pressed;
    }

    private InputSignal? Combination(PadButtons held, DateTimeOffset now)
    {
        if (combo == PadButtons.None || (held & combo) != combo)
        {
            (_since, _menuFired, _exitFired) = (null, false, false);
            return null;
        }
        _since ??= now;
        var heldFor = now - _since.Value;
        if (!_exitFired && exitHold > TimeSpan.Zero && heldFor >= exitHold)
        {
            _exitFired = _menuFired = true;
            return InputSignal.Exit;
        }
        if (!_menuFired && menuHold > TimeSpan.Zero && heldFor >= menuHold)
        {
            _menuFired = true;
            return InputSignal.Menu;
        }
        return null;
    }
}

/// <summary>
/// Decides, key by key, what the session keeps away from Windows: the Windows key and its combinations, Alt+Tab,
/// Alt+Esc and Ctrl+Esc. Ctrl+Shift+Esc is Task Manager and always passes. It also sees the exit shortcut go by,
/// as a second way beside the registered hotkey. Pure, so that the rules can be tested without a keyboard.
/// </summary>
public sealed class SystemKeyFilter(Shortcut? exit)
{
    public const int LeftWin = 0x5B, RightWin = 0x5C, Tab = 0x09, Escape = 0x1B;
    private bool _winDown, _winUsedAsModifier;

    /// <param name="alt">Alt is held.</param>
    /// <returns>Whether the key is kept from Windows, and what it asks of the session, if anything.</returns>
    public (bool Block, InputSignal? Signal) Key(int key, bool down, bool alt, bool control, bool shift)
    {
        if (key is LeftWin or RightWin)
        {
            if (down)
            {
                if (!_winDown) (_winDown, _winUsedAsModifier) = (true, false);
                return (true, null);
            }
            // A release whose press reached Windows, because it came before this filter existed, must reach Windows
            // too. Held back, the key would stay down for every program: each key after it would be a Windows
            // shortcut, and the exit shortcut would no longer be the exit shortcut.
            if (!_winDown) return (false, null);
            _winDown = false;
            // The Windows key on its own opens our quick menu instead of the Start menu.
            return (true, _winUsedAsModifier ? null : InputSignal.Menu);
        }
        if (_winDown && down) _winUsedAsModifier = true;
        var block = key == Tab && alt
            || key == Escape && (alt || (control && !shift))
            // With the Windows key held back, its combinations would arrive as plain keys. Hold those back too,
            // but only the presses: a release that is swallowed would leave a key stuck in the game.
            || (_winDown && down);
        var leaves = down && exit is not null && key == exit.VirtualKey
            && control == exit.Modifiers.HasFlag(KeyModifiers.Control) && alt == exit.Modifiers.HasFlag(KeyModifiers.Alt)
            && shift == exit.Modifiers.HasFlag(KeyModifiers.Shift) && _winDown == exit.Modifiers.HasFlag(KeyModifiers.Win);
        return (block, leaves ? InputSignal.Exit : null);
    }
}

/// <summary>
/// A controller's state as someone else saw it. The Host reads XInput itself. Controllers that are not XInput
/// devices (PlayStation, Switch Pro, and others in their own modes) are read by the UI, whose engine knows them,
/// and the UI passes on what it sees. A report counts for a short time only, so that a UI that stops talking can
/// never leave a button held.
/// </summary>
public sealed class ReportedPad(Func<long>? clockMs = null)
{
    public static readonly TimeSpan GoodFor = TimeSpan.FromMilliseconds(400);
    public const PadButtons Known = PadButtons.DpadUp | PadButtons.DpadDown | PadButtons.DpadLeft | PadButtons.DpadRight | PadButtons.Start | PadButtons.Back
        | PadButtons.LeftThumb | PadButtons.RightThumb | PadButtons.LeftShoulder | PadButtons.RightShoulder | PadButtons.Guide | PadButtons.A | PadButtons.B | PadButtons.X | PadButtons.Y;

    private readonly Func<long> _clock = clockMs ?? (() => Environment.TickCount64);
    private readonly Lock _lock = new();
    private PadState _state;
    private long _at = long.MinValue;

    /// <summary>True when the numbers could have come from a controller: known buttons, sticks within their range.</summary>
    public static bool IsValid(int buttons, double leftX, double leftY, double rightX, double rightY) =>
        buttons >= 0 && (buttons & ~(int)Known) == 0 && new[] { leftX, leftY, rightX, rightY }.All(v => double.IsFinite(v) && v is >= -1 and <= 1);

    public void Report(PadState state)
    {
        lock (_lock) (_state, _at) = (state, _clock());
    }

    /// <summary>What was reported last, or nothing when that is too long ago or everything was at rest.</summary>
    public PadState? Read()
    {
        lock (_lock)
        {
            if (_at == long.MinValue || _clock() - _at > GoodFor.TotalMilliseconds) return null;
            return _state;
        }
    }

    public PadButtons Held => Read()?.Buttons ?? PadButtons.None;
}

/// <param name="BlockSystemKeys">Keep the Windows key, Alt+Tab, Alt+Esc and Ctrl+Esc away from Windows.</param>
/// <param name="PointerCombo">Pressed together, these raise the Pointer signal. None turns that off.</param>
/// <param name="GuideMenu">A press of a controller's Guide button, as the UI reports it, opens or closes the quick menu.</param>
public sealed record InputGuardOptions(bool BlockSystemKeys, PadButtons Combo, TimeSpan MenuHold, TimeSpan ExitHold, Shortcut? ExitShortcut,
    PadButtons PointerCombo = PadButtons.None, string PointerMove = "cursor", bool GuideMenu = true);

/// <summary>
/// The Host's own reserved input. It works whatever has focus and whatever state the UI is in, which is what
/// makes the exit signals a safety feature.
/// </summary>
public interface IInputGuard
{
    /// <summary>Raised on an arbitrary thread.</summary>
    event Action<InputSignal>? Signaled;
    void Start(InputGuardOptions options);
    void Stop();
    /// <summary>The parts that are really running, such as "hotkey", "key-block" and "controller". For logs and the self-test.</summary>
    IReadOnlyList<string> Active { get; }
    /// <summary>
    /// Takes in what the UI saw on a controller this guard cannot read itself (see <see cref="ReportedPad"/>). It
    /// then counts like any other controller, for the held combination and for the pointer.
    /// </summary>
    void Report(PadState state);
    /// <summary>
    /// While on, the controller moves the mouse pointer and clicks (see <see cref="PadPointer"/>). Only the session
    /// engine switches it, and only while a window that is not a game needs the user.
    /// </summary>
    bool PointerMode { get; set; }
    /// <summary>
    /// Writes text as a keyboard would, into whatever has the keyboard now. The session engine calls it only when
    /// the window the user chose is in front. The text may be a password: it is never logged.
    /// </summary>
    /// <returns>False when Windows did not take all of it.</returns>
    bool Type(string text);
}

public static class TypedText
{
    public const int MaxLength = 256;

    /// <summary>Text a person could have typed on one line: no line breaks, no control characters, not endless.</summary>
    public static bool IsValid(string? text) => text is { Length: > 0 and <= MaxLength } && !text.Any(char.IsControl);
}
