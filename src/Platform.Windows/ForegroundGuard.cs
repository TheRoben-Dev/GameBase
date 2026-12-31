using System.Runtime.InteropServices;
using App.Core.Platform;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.Accessibility;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using Windows.Win32.UI.WindowsAndMessaging;

namespace App.Platform.Windows;

/// <summary>
/// Watches windows with out-of-context WinEvent hooks, which run in this process and never load code into others:
/// https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-setwineventhook
/// </summary>
public sealed class ForegroundGuard : IForegroundGuard, IDisposable
{
    private readonly WINEVENTPROC _callback;
    private readonly HashSet<HWND> _reported = []; // Only touched by the hook thread.
    private readonly FocusHelperClient? _helper;
    private Thread? _thread;
    private uint _threadId;

    /// <param name="helper">The optional program with uiAccess, for the "uiaccess" way of taking focus.</param>
    public ForegroundGuard(FocusHelperClient? helper = null)
    {
        _callback = OnEvent; // The field keeps the delegate alive while the hook exists.
        _helper = helper;
    }

    public string HelperState => _helper?.State ?? "none";

    public event Action<WindowEvent>? WindowChanged;

    public unsafe WindowHandle Foreground => new((nint)PInvoke.GetForegroundWindow().Value);

    public void Start()
    {
        if (_thread is not null) return;
        using var ready = new ManualResetEventSlim();
        Exception? failure = null;
        // The hook delivers events through the message queue of the thread that installed it.
        _thread = new Thread(() =>
        {
            _threadId = PInvoke.GetCurrentThreadId();
            var foreground = Hook(PInvoke.EVENT_SYSTEM_FOREGROUND, PInvoke.EVENT_SYSTEM_FOREGROUND);
            var lifetime = Hook(PInvoke.EVENT_OBJECT_DESTROY, PInvoke.EVENT_OBJECT_SHOW);
            if (foreground.IsNull || lifetime.IsNull) failure = new InvalidOperationException("SetWinEventHook failed");
            ready.Set();
            while (failure is null && PInvoke.GetMessage(out var message, default, 0, 0).Value > 0)
            {
                PInvoke.TranslateMessage(message);
                PInvoke.DispatchMessage(message);
            }
            if (!foreground.IsNull) PInvoke.UnhookWinEvent(foreground);
            if (!lifetime.IsNull) PInvoke.UnhookWinEvent(lifetime);
        }) { IsBackground = true, Name = "foreground-guard", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
        ready.Wait();
        if (failure is not null)
        {
            _thread = null;
            throw failure;
        }
        _helper?.StartInBackground();
    }

    public void Stop()
    {
        if (_thread is null) return;
        PInvoke.PostThreadMessage(_threadId, PInvoke.WM_QUIT, default, default);
        _thread.Join(2000);
        _thread = null;
        _helper?.Dispose();
    }

    public void Dispose() => Stop();

    private HWINEVENTHOOK Hook(uint first, uint last) =>
        PInvoke.SetWinEventHook(first, last, HMODULE.Null, _callback, 0, 0, PInvoke.WINEVENT_OUTOFCONTEXT);

    private unsafe void OnEvent(HWINEVENTHOOK hook, uint evt, HWND window, int objectId, int childId, uint thread, uint time)
    {
        if (window.IsNull || objectId != (int)OBJECT_IDENTIFIER.OBJID_WINDOW || childId != 0) return;
        var kind = evt switch
        {
            PInvoke.EVENT_SYSTEM_FOREGROUND => WindowEventKind.Foreground,
            PInvoke.EVENT_OBJECT_SHOW => WindowEventKind.Shown,
            PInvoke.EVENT_OBJECT_DESTROY => WindowEventKind.Destroyed,
            _ => (WindowEventKind?)null,
        };
        if (kind is null) return;
        // Child windows appear and disappear constantly, and a destroyed window can't be asked what it was.
        // So only top-level windows are reported, and a destruction only for a window that was reported before.
        if (kind == WindowEventKind.Destroyed) { if (!_reported.Remove(window)) return; }
        else if (PInvoke.GetAncestor(window, GET_ANCESTOR_FLAGS.GA_ROOT) != window) return;
        else _reported.Add(window);
        WindowChanged?.Invoke(new(kind.Value, new((nint)window.Value), DateTimeOffset.UtcNow));
    }

    public WindowInfo? Describe(WindowHandle handle) => Describe(ToHwnd(handle));

    public IReadOnlyList<WindowInfo> EnumerateWindows()
    {
        var found = new List<WindowInfo>();
        PInvoke.EnumWindows((window, _) =>
        {
            if (PInvoke.IsWindowVisible(window) && Describe(window) is { } info) found.Add(info);
            return true;
        }, 0);
        return found;
    }

    private static unsafe WindowInfo? Describe(HWND window)
    {
        if (!PInvoke.IsWindow(window)) return null;
        uint pid;
        if (PInvoke.GetWindowThreadProcessId(window, &pid) == 0) return null;

        Span<char> buffer = stackalloc char[512];
        var className = new string(buffer[..PInvoke.GetClassName(window, buffer)]);
        // For windows of other processes this reads the stored caption and can't hang on a frozen app.
        var title = new string(buffer[..PInvoke.GetWindowText(window, buffer)]);

        PInvoke.GetWindowRect(window, out var rect);
        uint cloaked = 0;
        PInvoke.DwmGetWindowAttribute(window, DWMWINDOWATTRIBUTE.DWMWA_CLOAKED, &cloaked, sizeof(uint));
        var style = (WINDOW_EX_STYLE)PInvoke.GetWindowLong(window, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);

        var monitor = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
        var covers = PInvoke.GetMonitorInfo(PInvoke.MonitorFromWindow(window, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONEAREST), ref monitor)
            && rect.left <= monitor.rcMonitor.left && rect.top <= monitor.rcMonitor.top
            && rect.right >= monitor.rcMonitor.right && rect.bottom >= monitor.rcMonitor.bottom;

        var offScreen = PInvoke.IsIconic(window) || PInvoke.MonitorFromWindow(window, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONULL).IsNull;
        return new(new((nint)window.Value), (int)pid, ProcessTracker.NameOf(pid), className, title,
            PInvoke.IsWindowVisible(window) && cloaked == 0, style.HasFlag(WINDOW_EX_STYLE.WS_EX_TOOLWINDOW), covers,
            rect.right - rect.left, rect.bottom - rect.top, offScreen);
    }

    /// <summary>
    /// Windows only lets some processes change the foreground window. The rules are listed here:
    /// https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-setforegroundwindow
    /// </summary>
    public FocusAttempt TakeFocus(WindowHandle handle, IReadOnlyList<string> methods)
    {
        var window = ToHwnd(handle);
        var tried = new List<string>();
        if (!PInvoke.IsWindow(window)) return new(false, null, tried);
        // Async, because the call would otherwise wait for a game that isn't pumping messages.
        if (PInvoke.IsIconic(window)) PInvoke.ShowWindowAsync(window, SHOW_WINDOW_CMD.SW_RESTORE);

        foreach (var method in methods)
        {
            switch (method)
            {
                case "direct": PInvoke.SetForegroundWindow(window); break;
                case "uiaccess" when _helper is { Ready: true }: _helper.Focus(window); break;
                case "input": TakeWithInput(window); break;
                case "attach": TakeAttached(window); break;
                default: continue; // Not available in this build or configuration.
            }
            tried.Add(method);
            if (BecameForeground(window)) return new(true, method, tried);
        }
        return new(false, null, tried);
    }

    /// <summary>
    /// The process that received the last input event may set the foreground window. An empty mouse event counts
    /// as input from this process but moves nothing and presses nothing, so no game can react to it.
    /// </summary>
    private static void TakeWithInput(HWND window)
    {
        Span<INPUT> input = stackalloc INPUT[1];
        input[0].type = INPUT_TYPE.INPUT_MOUSE;
        PInvoke.SendInput(input, Marshal.SizeOf<INPUT>());
        PInvoke.SetForegroundWindow(window);
    }

    /// <summary>Shares input state with the current foreground thread for a moment. Can stall if that thread hangs, so it comes last.</summary>
    private static unsafe void TakeAttached(HWND window)
    {
        var front = PInvoke.GetForegroundWindow();
        var other = front.IsNull ? 0 : PInvoke.GetWindowThreadProcessId(front, null);
        var own = PInvoke.GetCurrentThreadId();
        var attached = other != 0 && other != own && PInvoke.AttachThreadInput(own, other, true);
        try
        {
            PInvoke.BringWindowToTop(window);
            PInvoke.SetForegroundWindow(window);
        }
        finally { if (attached) PInvoke.AttachThreadInput(own, other, false); }
    }

    // SetForegroundWindow reports success even when Windows only flashes the taskbar button, so check the result.
    private static bool BecameForeground(HWND window)
    {
        for (var i = 0; i < 10; i++)
        {
            if (PInvoke.GetForegroundWindow() == window) return true;
            Thread.Sleep(5);
        }
        return false;
    }

    // HWND_BOTTOM is the pseudo-handle 1.
    public bool SendBehind(WindowHandle handle) =>
        PInvoke.SetWindowPos(ToHwnd(handle), new HWND(1), 0, 0, 0, 0, SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE |
            SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_ASYNCWINDOWPOS);

    public bool PlaceBehind(WindowHandle handle, WindowHandle reference) =>
        PInvoke.SetWindowPos(ToHwnd(handle), ToHwnd(reference), 0, 0, 0, 0, SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE |
            SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_ASYNCWINDOWPOS);

    private static HWND ToHwnd(WindowHandle handle) => new((nint)handle.Value);
}
