using App.Core.Input;
using App.Core.Platform;

namespace App.Platform.Sim;

public sealed class SimWindow
{
    public required WindowHandle Handle { get; init; }
    public required int Pid { get; init; }
    public required string ClassName { get; init; }
    public required string Title { get; init; }
    public int Width { get; init; } = 1920;
    public int Height { get; init; } = 1080;
    /// <summary>How often this window takes focus back after losing it.</summary>
    public int StealsLeft { get; set; }
    /// <summary>A window that exists and can hold the keyboard, and that nobody can see.</summary>
    public bool Hidden { get; set; }
}

/// <summary>
/// A small deterministic stand-in for Windows: processes, a z-ordered window list, foreground, Steam's running game,
/// the shell and the network. Time comes from a TimeProvider, so tests can run hours in milliseconds.
/// </summary>
public sealed class SimWorld(TimeProvider time)
{
    private readonly Lock _gate = new();
    private readonly List<(DateTimeOffset Due, long Order, Action Run)> _schedule = [];
    private readonly Dictionary<int, ProcessInfo> _processes = [];
    private readonly List<SimWindow> _windows = []; // front to back
    // Far above real PIDs, so a simulated process can never be mistaken for our own.
    private int _nextPid = 10_000_000;
    private long _nextHandle = 0x1000, _order;

    public TimeProvider Time => time;
    public WindowHandle Foreground { get; private set; }
    public uint RunningAppId { get; set; }
    /// <summary>Where the simulated Steam client is installed; null for a PC without Steam.</summary>
    public string? SteamFolder { get; set; }
    public bool SteamClientRunning { get; set; }
    /// <summary>Every steam:// address and start option the simulated client received, in order.</summary>
    public List<string> SteamReceived { get; } = [];
    /// <summary>Set to false to make the client's own program refuse, as if steam.exe were missing or blocked.</summary>
    public bool SteamExeWorks { get; set; } = true;
    public event Action<string>? SteamAsked;
    internal void AskSteam(string what) { SteamReceived.Add(what); SteamAsked?.Invoke(what); }
    public bool Online { get; set; } = true;
    public bool ShellRunning { get; set; } = true;
    /// <summary>The shell refuses to go. On a session desktop this stands for a desktop that Windows would not show.</summary>
    public bool ShellStays { get; set; }
    public bool TaskbarVisible { get; set; } = true;
    /// <summary>Brightness, Wi-Fi and Bluetooth as the quick menu sees them. Null parts are what a PC without them has.</summary>
    public QuickFacts Quick { get; set; } = new(0.6, true, true);
    /// <summary>What the frame meter says about a running game. Null is a PC where nothing can measure it.</summary>
    public double? FrameRate { get; set; } = 118;
    /// <summary>While set and not signalled, asking for the volume does not return: a device that hangs.</summary>
    public ManualResetEventSlim? AudioHeld { get; set; }
    /// <summary>Windows takes no limited power plan, as where a policy forbids it.</summary>
    public bool PowerRefuses { get; set; }
    /// <summary>A PC with a single power plan, as most have now: nothing to choose.</summary>
    public bool OnePowerPlan { get; set; }
    /// <summary>The display takes no change, as a driver does that refuses a mode.</summary>
    public bool DisplayRefuses { get; set; }
    /// <summary>While true, window changes happen without any event, as if the guard had missed them.</summary>
    public bool MuteEvents { get; set; }
    public event Action<WindowEvent>? WindowChanged;
    public event Action<InputSignal>? Signaled;
    /// <summary>What the session asked the input guard for, or null while it is stopped.</summary>
    public InputGuardOptions? InputGuard { get; set; }
    /// <summary>Whether the controller currently drives the mouse pointer.</summary>
    public bool PointerMode { get; set; }

    private HoldDetector? _reportedHold;
    private InputGuardOptions? _reportedFor;
    private PadButtons _comboSeen;
    private readonly TextButton _textButton = new();
    private bool _textButtonLive;
    /// <summary>What was typed, and which window was in front when it was.</summary>
    public List<(WindowHandle Window, string Text)> Typed { get; } = [];
    /// <summary>Addresses that were handed to Windows to open.</summary>
    public List<string> OpenedUris { get; } = [];

    /// <summary>An address of Windows' settings opens the Settings app, as a window of its own that comes to the front.</summary>
    public void OpenUri(string uri)
    {
        lock (OpenedUris) OpenedUris.Add(uri);
        if (!uri.StartsWith("ms-settings:", StringComparison.Ordinal)) return;
        After(300, () =>
        {
            var settings = Processes.FirstOrDefault(p => p.Name == "systemsettings") ?? StartProcess("systemsettings", @"C:\Windows\ImmersiveControlPanel\SystemSettings.exe");
            OpenWindow(settings.Pid, "Settings", "ApplicationFrameWindow", activate: true, width: 1200, height: 800);
        });
    }

    /// <summary>A window that Windows will not bring to the front, whatever is tried.</summary>
    public WindowHandle RefuseFocusFor { get; set; }
    /// <summary>Windows takes no typed text, as with a window that runs as administrator.</summary>
    public bool TypingRefused { get; set; }
    /// <summary>The last controller state the UI passed on, for tests to look at.</summary>
    public PadState? ReportedPad { get; private set; }

    /// <summary>A controller as the UI saw it. The simulated guard has no controllers of its own, so this is its only one.</summary>
    public void ReportPad(PadState state)
    {
        InputSignal? signal = null;
        var (pointer, text) = (false, false);
        lock (_gate)
        {
            ReportedPad = state;
            if (InputGuard is not { } options) return;
            // As the pointer does on Windows: one press of its button asks for the keyboard.
            if (PointerMode && !_textButtonLive) _textButton.Begin(state.Buttons);
            _textButtonLive = PointerMode;
            text = PointerMode && _textButton.Update(state.Buttons);
            if (!ReferenceEquals(options, _reportedFor)) (_reportedFor, _reportedHold) = (options, new(options.Combo, options.MenuHold, options.ExitHold, options.GuideMenu));
            signal = _reportedHold!.Update(state.Buttons, time.GetUtcNow());
            if (options.PointerCombo != PadButtons.None)
            {
                var all = (state.Buttons & options.PointerCombo) == options.PointerCombo;
                pointer = all && _comboSeen != options.PointerCombo;
                _comboSeen = all ? options.PointerCombo : PadButtons.None;
            }
        }
        if (signal is { } s) Signaled?.Invoke(s);
        if (pointer) Signaled?.Invoke(InputSignal.Pointer);
        if (text) Signaled?.Invoke(InputSignal.Type);
    }

    /// <summary>The user holds the controller combination or presses the exit shortcut.</summary>
    public void Signal(InputSignal signal)
    {
        if (InputGuard is not null) Signaled?.Invoke(signal);
    }

    public IReadOnlyList<ProcessInfo> Processes { get { lock (_gate) return [.. _processes.Values]; } }
    public IReadOnlyList<SimWindow> Windows { get { lock (_gate) return [.. _windows]; } }

    /// <summary>Runs the action once the condition holds, checked at every step. For scripts that wait on what the session does.</summary>
    public void When(Func<bool> condition, Action run, double checkEveryMs = 50)
    {
        After(checkEveryMs, () =>
        {
            if (condition()) run();
            else When(condition, run, checkEveryMs);
        });
    }

    public void After(double ms, Action run)
    {
        lock (_gate) _schedule.Add((time.GetUtcNow().AddMilliseconds(ms), _order++, run));
    }

    /// <summary>Runs all scheduled actions that are due, in order.</summary>
    public void Step()
    {
        while (true)
        {
            (DateTimeOffset, long, Action Run) next;
            lock (_gate)
            {
                var due = _schedule.Where(s => s.Due <= time.GetUtcNow()).OrderBy(s => s.Due).ThenBy(s => s.Order).ToList();
                if (due.Count == 0) return;
                next = due[0];
                _schedule.Remove(due[0]);
            }
            next.Run();
        }
    }

    /// <param name="elevated">Runs as administrator: Windows then hides its path and start time from us.</param>
    public ProcessInfo StartProcess(string name, string? path = null, int parent = 0, string? job = null, bool elevated = false)
    {
        lock (_gate)
        {
            // Children inherit the job, as on Windows.
            if (_processes.TryGetValue(parent, out var p)) job ??= p.JobId;
            var info = new ProcessInfo(new(_nextPid++, elevated ? 0 : time.GetUtcNow().UtcTicks), parent, name, elevated ? null : path, job);
            return _processes[info.Pid] = info;
        }
    }

    public void EndProcess(int pid)
    {
        List<SimWindow> windows;
        lock (_gate)
        {
            if (!_processes.Remove(pid)) return;
            windows = [.. _windows.Where(w => w.Pid == pid)];
        }
        foreach (var w in windows) CloseWindow(w.Handle);
    }

    public SimWindow OpenWindow(int pid, string title, string className = "SimWindow", bool activate = true, int steals = 0, int width = 1920, int height = 1080, bool hidden = false)
    {
        SimWindow window;
        lock (_gate)
        {
            window = new() { Handle = new(_nextHandle++), Pid = pid, ClassName = className, Title = title, StealsLeft = steals, Width = width, Height = height, Hidden = hidden };
            _windows.Add(window);
        }
        Raise(WindowEventKind.Shown, window.Handle);
        if (activate) Activate(window.Handle);
        return window;
    }

    public void CloseWindow(WindowHandle handle)
    {
        WindowHandle next = default;
        lock (_gate)
        {
            if (_windows.RemoveAll(w => w.Handle == handle) == 0) return;
            if (Foreground == handle)
            {
                // Windows gives focus to the next window in the z-order.
                next = _windows.Count > 0 ? _windows[0].Handle : WindowHandle.None;
                Foreground = next;
            }
        }
        Raise(WindowEventKind.Destroyed, handle);
        if (!next.IsNone) Raise(WindowEventKind.Foreground, next);
    }

    /// <summary>Nothing has the keyboard, as after the window that had it went away and Windows chose no other. No event tells of it.</summary>
    public void LoseForeground()
    {
        lock (_gate) Foreground = WindowHandle.None;
    }

    public bool Activate(WindowHandle handle)
    {
        if (handle == RefuseFocusFor) return false;
        SimWindow? loser;
        lock (_gate)
        {
            var window = _windows.Find(w => w.Handle == handle);
            if (window is null) return false;
            if (Foreground == handle) return true;
            loser = _windows.Find(w => w.Handle == Foreground);
            _windows.Remove(window);
            _windows.Insert(0, window);
            Foreground = handle;
        }
        Raise(WindowEventKind.Foreground, handle);
        if (loser is { StealsLeft: > 0 })
        {
            loser.StealsLeft--;
            After(100, () => Activate(loser.Handle));
        }
        return true;
    }

    public bool SendBehind(WindowHandle handle)
    {
        lock (_gate)
        {
            var window = _windows.Find(w => w.Handle == handle);
            if (window is null) return false;
            _windows.Remove(window);
            _windows.Add(window);
            return true;
        }
    }

    public bool PlaceBehind(WindowHandle handle, WindowHandle reference)
    {
        lock (_gate)
        {
            var window = _windows.Find(w => w.Handle == handle);
            if (window is null || handle == reference || _windows.FindIndex(w => w.Handle == reference) < 0) return false;
            _windows.Remove(window);
            _windows.Insert(_windows.FindIndex(w => w.Handle == reference) + 1, window);
            return true;
        }
    }

    private void Raise(WindowEventKind kind, WindowHandle handle)
    {
        if (!MuteEvents) WindowChanged?.Invoke(new(kind, handle, time.GetUtcNow()));
    }
}
