using System.Runtime.InteropServices;
using App.Core.Input;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using Windows.Win32.UI.Input.XboxController;
using Windows.Win32.UI.WindowsAndMessaging;

namespace App.Platform.Windows;

/// <summary>
/// The Host's reserved input on Windows, from three independent sources:
/// a registered hotkey for the exit shortcut, which needs nothing else to work
/// (https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-registerhotkey);
/// a low-level keyboard hook that keeps system keys away from Windows, which runs in this process only
/// (https://learn.microsoft.com/windows/win32/winmsg/lowlevelkeyboardproc);
/// and XInput polling for the controller combination
/// (https://learn.microsoft.com/windows/win32/api/xinput/nf-xinput-xinputgetstate).
/// In pointer mode the controller also drives the mouse pointer, through ordinary system input
/// (https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-sendinput). That input goes to whatever window
/// is under the pointer, the way a mouse would; nothing is sent into a process. Windows drops it for windows that
/// run with higher rights than this program.
/// </summary>
public sealed class InputGuard : IInputGuard, IDisposable
{
    private const int HotkeyId = 1;
    private const uint RefreshMessage = PInvoke.WM_APP + 1;
    private static readonly TimeSpan PadPoll = TimeSpan.FromMilliseconds(100);
    // Windows drops a hook whose callback was too slow once, and tells nobody. Installing it afresh now and then heals that.
    private static readonly TimeSpan HookRefresh = TimeSpan.FromSeconds(30);

    private readonly HOOKPROC _hookCallback;
    private readonly List<string> _active = [];
    private readonly HoldDetector?[] _pads = new HoldDetector?[4];
    private readonly DateTimeOffset[] _padRetryAt = new DateTimeOffset[4];
    // Controllers that XInput does not know, as the UI sees them.
    private readonly ReportedPad _reported = new();
    private HoldDetector? _reportedHold;
    private InputGuardOptions? _options;
    private Thread? _thread;
    private uint _threadId;
    private Timer? _timer;
    private DateTimeOffset _nextRefresh;
    private bool _winDown, _winUsedAsModifier;
    private volatile bool _hotkey;
    private int _polling;
    private PadButtons _comboSeen;
    private volatile bool _pointerMode;
    private Thread? _pointerThread;
    private bool _relativeMove;

    public InputGuard() => _hookCallback = OnKey; // The field keeps the delegate alive while the hook exists.

    public event Action<InputSignal>? Signaled;
    public IReadOnlyList<string> Active { get { lock (_active) return [.. _active]; } }
    /// <summary>Keys the hook kept away from Windows since the start. For tests and diagnostics.</summary>
    public int BlockedKeys { get; private set; }

    public bool PointerMode
    {
        get => _pointerMode;
        set
        {
            if (value == _pointerMode || (value && _thread is null)) return;
            _pointerMode = value;
            if (value)
            {
                _pointerThread = new Thread(PointerLoop) { IsBackground = true, Name = "pad-pointer" };
                _pointerThread.Start();
            }
            else
            {
                _pointerThread?.Join(500);
                _pointerThread = null;
            }
        }
    }

    public void Start(InputGuardOptions options)
    {
        if (_thread is not null) return;
        _options = options;
        _relativeMove = options.PointerMove == "relative";
        lock (_active) _active.Clear();
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() => Run(options, ready)) { IsBackground = true, Name = "input-guard", Priority = ThreadPriority.Highest };
        _thread.Start();
        ready.Wait();

        for (var i = 0; i < _pads.Length; i++) _pads[i] = new(options.Combo, options.MenuHold, options.ExitHold);
        _reportedHold = new(options.Combo, options.MenuHold, options.ExitHold);
        _nextRefresh = DateTimeOffset.UtcNow + HookRefresh;
        _timer = new(_ => Poll(), null, PadPoll, PadPoll);
        lock (_active) _active.Add("controller");
    }

    public void Stop()
    {
        if (_thread is null) return;
        PointerMode = false;
        _timer?.Dispose();
        _timer = null;
        PInvoke.PostThreadMessage(_threadId, PInvoke.WM_QUIT, default, default);
        _thread.Join(2000);
        _thread = null;
        lock (_active) _active.Clear();
    }

    public void Dispose() => Stop();

    // Hotkeys and hooks belong to the thread that created them, and both arrive through its message queue.
    private void Run(InputGuardOptions options, ManualResetEventSlim ready)
    {
        _threadId = PInvoke.GetCurrentThreadId();
        var hotkey = _hotkey = false;
        if (options.ExitShortcut is { } shortcut)
        {
            var modifiers = HOT_KEY_MODIFIERS.MOD_NOREPEAT
                | (shortcut.Modifiers.HasFlag(KeyModifiers.Alt) ? HOT_KEY_MODIFIERS.MOD_ALT : 0)
                | (shortcut.Modifiers.HasFlag(KeyModifiers.Control) ? HOT_KEY_MODIFIERS.MOD_CONTROL : 0)
                | (shortcut.Modifiers.HasFlag(KeyModifiers.Shift) ? HOT_KEY_MODIFIERS.MOD_SHIFT : 0)
                | (shortcut.Modifiers.HasFlag(KeyModifiers.Win) ? HOT_KEY_MODIFIERS.MOD_WIN : 0);
            hotkey = _hotkey = PInvoke.RegisterHotKey(HWND.Null, HotkeyId, modifiers, (uint)shortcut.VirtualKey);
            if (hotkey) lock (_active) _active.Add("hotkey");
        }
        var hook = options.BlockSystemKeys ? InstallHook() : null;
        if (hook is not null) lock (_active) _active.Add("key-block");
        ready.Set();

        while (PInvoke.GetMessage(out var message, default, 0, 0).Value > 0)
        {
            if (message.message == PInvoke.WM_HOTKEY && (int)message.wParam.Value == HotkeyId) Signaled?.Invoke(InputSignal.Exit);
            else if (message.message == RefreshMessage && hook is not null)
            {
                hook.Dispose();
                hook = InstallHook();
            }
        }
        hook?.Dispose();
        if (hotkey) PInvoke.UnregisterHotKey(HWND.Null, HotkeyId);
    }

    private UnhookWindowsHookExSafeHandle? InstallHook()
    {
        var hook = PInvoke.SetWindowsHookEx(WINDOWS_HOOK_ID.WH_KEYBOARD_LL, _hookCallback, PInvoke.GetModuleHandle((string?)null), 0);
        return hook.IsInvalid ? null : hook;
    }

    /// <summary>Runs for every key on the PC, so it only looks and returns. A slow callback would get the hook removed.</summary>
    private LRESULT OnKey(int code, WPARAM wParam, LPARAM lParam)
    {
        if (code == PInvoke.HC_ACTION)
        {
            var key = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            var down = (uint)wParam.Value is PInvoke.WM_KEYDOWN or PInvoke.WM_SYSKEYDOWN;
            var alt = key.flags.HasFlag(KBDLLHOOKSTRUCT_FLAGS.LLKHF_ALTDOWN);
            var vk = (VIRTUAL_KEY)key.vkCode;
            var block = false;
            if (vk is VIRTUAL_KEY.VK_LWIN or VIRTUAL_KEY.VK_RWIN)
            {
                block = true;
                if (down && !_winDown) (_winDown, _winUsedAsModifier) = (true, false);
                else if (!down)
                {
                    // The Windows key on its own opens our quick menu instead of the Start menu.
                    if (_winDown && !_winUsedAsModifier) Signaled?.Invoke(InputSignal.Menu);
                    _winDown = false;
                }
            }
            else
            {
                if (_winDown && down) _winUsedAsModifier = true;
                // Alt+Tab and Alt+Esc switch windows, Ctrl+Esc opens Start. Ctrl+Shift+Esc is Task Manager and must pass.
                block = vk == VIRTUAL_KEY.VK_TAB && alt
                    || vk == VIRTUAL_KEY.VK_ESCAPE && (alt || (IsDown(VIRTUAL_KEY.VK_CONTROL) && !IsDown(VIRTUAL_KEY.VK_SHIFT)))
                    // With the Windows key held back, its combinations would arrive as plain keys. Hold those back too,
                    // but only the presses: a release that is swallowed would leave a key stuck in the game.
                    || (_winDown && down);
                // If the hotkey could not be registered, this hook is the second way to catch the exit shortcut.
                if (!_hotkey && down && _options?.ExitShortcut is { } exit && (int)key.vkCode == exit.VirtualKey && ModifiersAre(exit.Modifiers))
                    Signaled?.Invoke(InputSignal.Exit);
            }
            if (block)
            {
                BlockedKeys++;
                return (LRESULT)1;
            }
        }
        return PInvoke.CallNextHookEx(null, code, wParam, lParam);
    }

    private static bool IsDown(VIRTUAL_KEY key) => PInvoke.GetAsyncKeyState((int)key) < 0;

    private bool ModifiersAre(KeyModifiers wanted) =>
        IsDown(VIRTUAL_KEY.VK_CONTROL) == wanted.HasFlag(KeyModifiers.Control) && IsDown(VIRTUAL_KEY.VK_MENU) == wanted.HasFlag(KeyModifiers.Alt)
        && IsDown(VIRTUAL_KEY.VK_SHIFT) == wanted.HasFlag(KeyModifiers.Shift) && _winDown == wanted.HasFlag(KeyModifiers.Win);

    private void Poll()
    {
        // The timer may fire again while a slow driver still answers.
        if (Interlocked.Exchange(ref _polling, 1) == 1) return;
        try
        {
            var now = DateTimeOffset.UtcNow;
            if (now >= _nextRefresh)
            {
                _nextRefresh = now + HookRefresh;
                PInvoke.PostThreadMessage(_threadId, RefreshMessage, default, default);
            }
            var held = PadButtons.None;
            for (uint i = 0; i < _pads.Length; i++)
            {
                // Asking for a controller that isn't there is slow, so empty slots are asked rarely.
                if (now < _padRetryAt[i] || _pads[i] is not { } detector) continue;
                if (PInvoke.XInputGetState(i, out var state) != (uint)WIN32_ERROR.ERROR_SUCCESS)
                {
                    _padRetryAt[i] = now + TimeSpan.FromSeconds(2);
                    detector.Update(PadButtons.None, now);
                    continue;
                }
                var buttons = (PadButtons)(ushort)state.Gamepad.wButtons;
                held |= buttons;
                if (detector.Update(buttons, now) is { } signal) Signaled?.Invoke(signal);
            }
            var reported = _reported.Held;
            held |= reported;
            if (_reportedHold?.Update(reported, now) is { } fromUi) Signaled?.Invoke(fromUi);
            // The pointer switch acts on the press, once, and not again until a button of it was let go.
            if (_options is { PointerCombo: not PadButtons.None and var combo })
            {
                var all = (held & combo) == combo;
                if (all && _comboSeen != combo) Signaled?.Invoke(InputSignal.Pointer);
                _comboSeen = all ? combo : PadButtons.None;
            }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            // No XInput on this system. Keyboard signals keep working.
            _timer?.Change(Timeout.Infinite, Timeout.Infinite);
            lock (_active) _active.Remove("controller");
        }
        finally { Volatile.Write(ref _polling, 0); }
    }

    /// <summary>Reads the controllers about 120 times a second while pointer mode is on, and moves the pointer accordingly.</summary>
    private void PointerLoop()
    {
        var pointer = new PadPointer();
        var retryAt = new long[4];
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var (last, fresh) = (0.0, true);
        lock (_active) _active.Add(_relativeMove ? "pointer-relative" : "pointer-cursor");
        try
        {
            while (_pointerMode)
            {
                Thread.Sleep(8);
                var now = clock.Elapsed.TotalSeconds;
                var dt = (float)Math.Min(now - last, 0.05);
                last = now;
                if (Merge(ReadPads(retryAt, clock.ElapsedMilliseconds), _reported.Read()) is not { } pad)
                {
                    Send(pointer.Release());
                    fresh = true;
                    continue;
                }
                // What is held while the mode begins, such as the buttons that switched it on, must not click.
                if (fresh) pointer.Begin(pad.Buttons);
                fresh = false;
                var actions = pointer.Update(pad, dt);
                Send(actions);
                if (actions.AskText) Signaled?.Invoke(InputSignal.Type);
            }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
        finally
        {
            Send(pointer.Release());
            lock (_active) _active.RemoveAll(a => a.StartsWith("pointer-", StringComparison.Ordinal));
        }
    }

    public void Report(PadState state) => _reported.Report(state);

    private static PadState? Merge(PadState? first, PadState? second) =>
        first is not { } a ? second : second is not { } b ? first : new(a.Buttons | b.Buttons,
            Math.Clamp(a.LeftX + b.LeftX, -1, 1), Math.Clamp(a.LeftY + b.LeftY, -1, 1),
            Math.Clamp(a.RightX + b.RightX, -1, 1), Math.Clamp(a.RightY + b.RightY, -1, 1));

    /// <summary>All connected controllers act as one: whichever the user picks up works.</summary>
    private static PadState? ReadPads(long[] retryAt, long nowMs)
    {
        PadState? all = null;
        for (uint i = 0; i < retryAt.Length; i++)
        {
            if (nowMs < retryAt[i]) continue;
            if (PInvoke.XInputGetState(i, out var state) != (uint)WIN32_ERROR.ERROR_SUCCESS)
            {
                retryAt[i] = nowMs + 2000;
                continue;
            }
            var pad = state.Gamepad;
            var one = new PadState((PadButtons)(ushort)pad.wButtons, Axis(pad.sThumbLX), Axis(pad.sThumbLY), Axis(pad.sThumbRX), Axis(pad.sThumbRY));
            all = Merge(all, one);
        }
        return all;

        static float Axis(short value) => Math.Max(value / 32767f, -1);
    }

    /// <summary>
    /// SendInput with KEYEVENTF_UNICODE: each UTF-16 unit goes out as a key press and release that carries the
    /// character itself, so the keyboard layout plays no part. Windows hands them to whatever has the keyboard. A
    /// window that runs with higher rights does not get them, and Windows does not say so.
    /// </summary>
    public bool Type(string text)
    {
        if (text.Length == 0) return true;
        var all = true;
        // In pieces, so that one call never holds more than a line's worth of events.
        foreach (var piece in text.Chunk(32))
        {
            var inputs = new INPUT[piece.Length * 2];
            for (var i = 0; i < piece.Length; i++)
            {
                inputs[i * 2].type = inputs[i * 2 + 1].type = INPUT_TYPE.INPUT_KEYBOARD;
                inputs[i * 2].Anonymous.ki = new() { wScan = piece[i], dwFlags = KEYBD_EVENT_FLAGS.KEYEVENTF_UNICODE };
                inputs[i * 2 + 1].Anonymous.ki = new() { wScan = piece[i], dwFlags = KEYBD_EVENT_FLAGS.KEYEVENTF_UNICODE | KEYBD_EVENT_FLAGS.KEYEVENTF_KEYUP };
            }
            all &= PInvoke.SendInput(inputs, Marshal.SizeOf<INPUT>()) == inputs.Length;
        }
        return all;
    }

    /// <summary>Turns pointer actions into system input. Public so that a test can check the real output path without a controller.</summary>
    public void Send(PointerActions actions)
    {
        if (actions.IsNothing) return;
        Span<INPUT> inputs = stackalloc INPUT[6 + actions.Keys.Count * 2];
        var count = 0;
        if (actions.MoveX != 0 || actions.MoveY != 0)
        {
            // Setting the position moves by exact pixels. Sent movement would pass through the user's mouse speed and
            // acceleration settings first, so it is the fallback.
            if (_relativeMove || !PInvoke.GetCursorPos(out var at) || !PInvoke.SetCursorPos(at.X + actions.MoveX, at.Y + actions.MoveY))
                inputs[count++] = Mouse(MOUSE_EVENT_FLAGS.MOUSEEVENTF_MOVE, actions.MoveX, actions.MoveY);
        }
        if (actions.Release.HasFlag(MouseButtons.Left)) inputs[count++] = Mouse(MOUSE_EVENT_FLAGS.MOUSEEVENTF_LEFTUP);
        if (actions.Release.HasFlag(MouseButtons.Right)) inputs[count++] = Mouse(MOUSE_EVENT_FLAGS.MOUSEEVENTF_RIGHTUP);
        if (actions.Press.HasFlag(MouseButtons.Left)) inputs[count++] = Mouse(MOUSE_EVENT_FLAGS.MOUSEEVENTF_LEFTDOWN);
        if (actions.Press.HasFlag(MouseButtons.Right)) inputs[count++] = Mouse(MOUSE_EVENT_FLAGS.MOUSEEVENTF_RIGHTDOWN);
        if (actions.Wheel != 0) inputs[count++] = Mouse(MOUSE_EVENT_FLAGS.MOUSEEVENTF_WHEEL, data: actions.Wheel);
        foreach (var key in actions.Keys)
        {
            inputs[count].type = INPUT_TYPE.INPUT_KEYBOARD;
            inputs[count++].Anonymous.ki.wVk = (VIRTUAL_KEY)key;
            inputs[count].type = INPUT_TYPE.INPUT_KEYBOARD;
            inputs[count].Anonymous.ki.wVk = (VIRTUAL_KEY)key;
            inputs[count++].Anonymous.ki.dwFlags = KEYBD_EVENT_FLAGS.KEYEVENTF_KEYUP;
        }
        if (count > 0) PInvoke.SendInput(inputs[..count], Marshal.SizeOf<INPUT>());

        static INPUT Mouse(MOUSE_EVENT_FLAGS flags, int x = 0, int y = 0, int data = 0)
        {
            var input = new INPUT { type = INPUT_TYPE.INPUT_MOUSE };
            input.Anonymous.mi = new() { dx = x, dy = y, mouseData = unchecked((uint)data), dwFlags = flags };
            return input;
        }
    }
}
