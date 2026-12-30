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
    private InputGuardOptions? _options;
    private Thread? _thread;
    private uint _threadId;
    private Timer? _timer;
    private DateTimeOffset _nextRefresh;
    private bool _winDown, _winUsedAsModifier;
    private volatile bool _hotkey;
    private int _polling;

    public InputGuard() => _hookCallback = OnKey; // The field keeps the delegate alive while the hook exists.

    public event Action<InputSignal>? Signaled;
    public IReadOnlyList<string> Active { get { lock (_active) return [.. _active]; } }
    /// <summary>Keys the hook kept away from Windows since the start. For tests and diagnostics.</summary>
    public int BlockedKeys { get; private set; }

    public void Start(InputGuardOptions options)
    {
        if (_thread is not null) return;
        _options = options;
        lock (_active) _active.Clear();
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() => Run(options, ready)) { IsBackground = true, Name = "input-guard", Priority = ThreadPriority.Highest };
        _thread.Start();
        ready.Wait();

        for (var i = 0; i < _pads.Length; i++) _pads[i] = new(options.Combo, options.MenuHold, options.ExitHold);
        _nextRefresh = DateTimeOffset.UtcNow + HookRefresh;
        _timer = new(_ => Poll(), null, PadPoll, PadPoll);
        lock (_active) _active.Add("controller");
    }

    public void Stop()
    {
        if (_thread is null) return;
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
                if (detector.Update((PadButtons)(ushort)state.Gamepad.wButtons, now) is { } signal) Signaled?.Invoke(signal);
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
}
