using System.Collections.Concurrent;
using App.Core.Config;
using App.Core.Diagnostics;
using App.Core.Focus;
using App.Core.Games;
using App.Core.Input;
using App.Core.Platform;
using App.Core.Safety;
using App.Core.Stores;

namespace App.Core.Session;

public enum LaunchChoice { KeepWaiting, ShowWindows, Cancel }

public sealed record AttentionItem(string Id, string Process, string Title, string Reason);

/// <summary>What the UI needs to know about the session. Replaced as a whole whenever something changes.</summary>
/// <param name="Guarded">False in safe mode, and when the session had to stop changing the system.</param>
/// <param name="Notices">Things the user should know about the running game, such as "game-elevated".</param>
public sealed record SessionView(
    SessionState State, string? GameId, GamePhase? Phase, bool LaunchTimedOut,
    bool Online, IReadOnlyList<AttentionItem> Attention, string? LastError, bool Guarded, IReadOnlyList<string> Notices)
{
    public bool SameAs(SessionView o) => this with { Attention = o.Attention, Notices = o.Notices } == o
        && Attention.SequenceEqual(o.Attention) && Notices.SequenceEqual(o.Notices);
}

/// <param name="SafeMode">Never close Explorer or change system settings.</param>
public sealed record SessionOptions(string SessionId, bool SafeMode = false);

/// <summary>
/// The heart of the host. All state is owned by the thread that calls <see cref="Step"/>; every other thread only
/// enqueues work. It uses nothing but the platform interfaces and a TimeProvider, so the simulator and the tests run
/// exactly the code that Windows runs.
/// </summary>
public sealed class SessionEngine : IDisposable
{
    private static readonly TimeSpan LaunchPoll = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan GamePoll = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan SafetyPoll = TimeSpan.FromSeconds(2);

    private readonly PlatformServices _os;
    private readonly FeatureFlags _flags;
    private readonly WindowClassifier _classifier;
    private readonly TimeProvider _time;
    private readonly ILog _log;
    private readonly ISafetyNet _safety;
    private readonly SessionOptions _options;
    private readonly string _closeMethod;
    private DisplayState? _displayBeforeGame;
    private int? _framesPid;
    private readonly int _recloseLimit;
    private readonly FocusPolicy _policy;
    private readonly string[] _takeMethods;
    private readonly ConcurrentQueue<Action> _commands = new();
    private readonly ConcurrentQueue<WindowEvent> _windowEvents = new();
    private readonly HashSet<int> _ownPids;
    private int _uiPid;
    private readonly Dictionary<WindowHandle, AttentionItem> _attention = [];
    private readonly SortedSet<string> _notices = [];
    private readonly InputGuardOptions _input;
    private readonly TimeSpan _focusPoll;
    private readonly bool _adopt;
    private WindowHandle _lastForeground;
    private DateTimeOffset _nextFocusPoll;
    private string _helperState = "none";
    private readonly bool _surface, _pointerAutoEnabled;
    private readonly TimeSpan _surfaceAfter;
    private bool _pointerAuto, _pointerManual;
    private WindowHandle _pointerManualFor, _pointerDeclinedFor;
    /// <summary>The window in front should not have the input and still has it: the next look takes it back.</summary>
    private bool _retake;
    /// <summary>Windows has the keyboard somewhere else, and yet nothing the user could see stands before our own screen.</summary>
    private bool _uiAlone;
    private int _retakes;
    /// <summary>The window the user asked to write into, while the on-screen keyboard is up for it.</summary>
    private WindowHandle _typeFor;
    private bool _typeFromGame;
    /// <summary>Text on its way to a window: sent once that window is in front, dropped when it does not get there.</summary>
    private (WindowHandle Window, string Text, DateTimeOffset NotBefore, DateTimeOffset Until)? _typing;
    private static readonly TimeSpan TypeSettle = TimeSpan.FromMilliseconds(150), TypeWait = TimeSpan.FromSeconds(2);

    private DateTimeOffset _welcomeUntil;
    private static readonly TimeSpan WelcomeFor = TimeSpan.FromSeconds(15);

    /// <summary>
    /// The user just asked for something that opens a window of another program, such as a page of Windows' settings.
    /// The next window nobody knows that comes to the front soon may stay there, as if the user had chosen to see it.
    /// </summary>
    public void WelcomeNextWindow() => Post(() => _welcomeUntil = Now + WelcomeFor);

    private sealed record Invitation(System.Text.RegularExpressions.Regex Process, string? Title, DateTimeOffset At, HashSet<WindowHandle> Before)
    {
        public DateTimeOffset Until { get; set; }
        public bool Taken { get; set; }
    }

    private Invitation? _invited;
    /// <summary>The window an invitation brought forward last, for a program that answers the next request with the same window.</summary>
    private WindowHandle _invitedLast;
    /// <summary>The windows that came in by an invitation. What the user opens from one of them comes in too.</summary>
    private readonly HashSet<WindowHandle> _invitedWindows = [];
    private static readonly TimeSpan InviteFor = TimeSpan.FromSeconds(15), InviteLook = TimeSpan.FromMilliseconds(400),
        InviteOld = TimeSpan.FromMilliseconds(1500), InviteAfter = TimeSpan.FromSeconds(3);

    /// <summary>
    /// The user just asked a program we know for one of its windows, such as Steam for a chat. A rule would send
    /// that program's windows behind our screen, and Windows does not let a program in the background put its
    /// window in front. So for a moment a window of that program may stay in front when it comes there, and one
    /// that opens behind our screen is fetched: a new one first, then one whose title says what was asked for, then
    /// the one that was fetched the last time. The controller becomes its mouse, and the menu button leads back.
    /// </summary>
    /// <param name="process">Matches the program's name without ".exe".</param>
    /// <param name="title">Part of the title the window is expected to have, where that is known.</param>
    public void InviteWindow(string process, string? title = null) => Post(() =>
    {
        if (!UiHasTheScreen) return;
        var pattern = new System.Text.RegularExpressions.Regex(process, System.Text.RegularExpressions.RegexOptions.IgnoreCase
            | System.Text.RegularExpressions.RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(50));
        _invited = new(pattern, string.IsNullOrWhiteSpace(title) ? null : title.Trim(), Now,
            [.. _os.Foreground.EnumerateWindows().Where(w => pattern.IsMatch(w.ProcessName)).Select(w => w.Handle)]) { Until = Now + InviteFor };
        _log.Info("focus.invite", ("process", process));
    });

    private bool Invited(WindowInfo window) =>
        _invited is { } invited && Now <= invited.Until && UiHasTheScreen && !_ownPids.Contains(window.Pid) && window is { Visible: true, IsToolWindow: false }
        && invited.Process.IsMatch(window.ProcessName);

    private void Accept(WindowInfo window, string how)
    {
        // Whatever the program puts in front right after belongs to the same answer. Later only what is opened from
        // a window that came in this way does, see OpenedFromInvited.
        if (_invited is { } invited) (invited.Taken, invited.Until) = (true, Now + InviteAfter < invited.Until ? Now + InviteAfter : invited.Until);
        _invitedLast = window.Handle;
        _invitedWindows.Add(window.Handle);
        _attention.Remove(window.Handle);
        _policy.Allow(window.Handle);
        _log.Info("focus.invited", ("process", window.ProcessName), ("how", how));
    }

    /// <summary>
    /// The user is in a window that was invited, with the controller as its mouse, and the same program puts another
    /// window in front of it: a chat opened from the friends list, a store page from a chat. That is the user's doing
    /// and no interruption, however long ago the invitation was. A window that comes while our own screen is in
    /// front gets nothing from this.
    /// </summary>
    private bool OpenedFromInvited(WindowInfo window, WindowHandle before) =>
        UiHasTheScreen && before != window.Handle && _invitedWindows.Contains(before) && !_ownPids.Contains(window.Pid)
        && window is { Visible: true, IsToolWindow: false } && _os.Foreground.Describe(before) is { } opener
        && string.Equals(opener.ProcessName, window.ProcessName, StringComparison.OrdinalIgnoreCase);

    /// <summary>Fetches the invited window when it did not come to the front by itself.</summary>
    private void CheckInvited()
    {
        if (_invited is not { } invited) return;
        if (Now > invited.Until || !UiHasTheScreen) { _invited = null; return; }
        if (invited.Taken || Now < invited.At + InviteLook) return;
        // A minimized window is small, so its size says nothing about it.
        var all = _os.Foreground.EnumerateWindows().Where(w => Invited(w) && (w.IsRealWindow || w.OffScreen)).ToList();
        bool Named(WindowInfo w) => invited.Title is { } title && w.Title.Contains(title, StringComparison.OrdinalIgnoreCase);
        var fresh = all.Where(w => !invited.Before.Contains(w.Handle) && w.IsRealWindow).ToList();
        var (pick, how) = (fresh.FirstOrDefault(Named) ?? fresh.FirstOrDefault(), "new");
        if (pick is null && Now >= invited.At + InviteOld)
        {
            (pick, how) = (all.FirstOrDefault(Named), "title");
            if (pick is null) (pick, how) = (all.FirstOrDefault(w => w.Handle == _invitedLast), "again");
            if (pick is null && all.Count == 1) (pick, how) = (all[0], "only");
        }
        if (pick is null) return;
        Accept(pick, how);
        Take(pick.Handle, "invited");
    }

    /// <summary>What the window is called that the user is writing for. Null when nobody is.</summary>
    public string? TypeTitle { get; private set; }

    private WindowHandle _uiWindow;
    private SessionState _state = SessionState.Desktop;
    private string? _error;
    private Launch? _launch;
    private DateTimeOffset _nextPoll, _nextSafetyCheck;
    private bool _guarded;      // The safety net is armed, so this session may change the shell.
    private bool _shellClosed;  // The session wants Explorer closed.
    private bool _keepingShell; // The running game needs Explorer.
    private int _recloses;

    private sealed class Launch(Game game, Task<LaunchSession> task, CancellationTokenSource cancel, GameLifetime lifetime)
    {
        public Game Game => game;
        public Task<LaunchSession> Task => task;
        public CancellationTokenSource Cancel => cancel;
        public GameLifetime Lifetime => lifetime;
        public LaunchSession? Session;
        public GameProcessMatcher? Matcher;
        public IReadOnlyList<ProcessInfo> Processes = [];
        public HashSet<int> Pids = [];
        public DateTimeOffset StartedAt;
        public WindowInfo? Window;
        public bool ShowWindows;
        /// <summary>Windows that came forward during the launch and were sent behind, with the time of the first attempt.</summary>
        public readonly Dictionary<WindowHandle, DateTimeOffset> Waiting = [];
        /// <summary>Windows that were brought to the front because they kept waiting.</summary>
        public readonly HashSet<WindowHandle> Surfaced = [];
        /// <summary>The user is dealing with a launcher. Further launcher windows of this launch come through at once.</summary>
        public bool Interactive;
    }

    public SessionEngine(PlatformServices os, ISafetyNet safety, SessionOptions options, FeatureFlags flags,
        WindowClassifier classifier, TimeProvider time, ILog log, FocusTimeline? timeline = null)
    {
        (_os, _safety, _flags, _classifier, _time, _log) = (os, safety, flags, classifier, time, log);
        _options = options with { SafeMode = options.SafeMode || flags.IsOn(FeatureFlags.SafeMode) };
        _closeMethod = flags.Get(FeatureFlags.ExplorerClose);
        _recloseLimit = flags.GetInt(FeatureFlags.ExplorerRecloseLimit);
        _focusPoll = flags.GetMs(FeatureFlags.FocusPollMs);
        _adopt = flags.IsOn(FeatureFlags.AdoptFullscreen);
        _input = new(
            BlockSystemKeys: !_options.SafeMode && flags.IsOn(FeatureFlags.BlockKeys),
            Combo: Shortcut.ParseButtons(flags.Get(FeatureFlags.PadCombo))
                ?? Unreadable(FeatureFlags.PadCombo, Shortcut.ParseButtons(FeatureFlags.PadCombo.Default)!.Value),
            MenuHold: flags.GetMs(FeatureFlags.MenuHoldMs), ExitHold: flags.GetMs(FeatureFlags.ExitHoldMs),
            ExitShortcut: Shortcut.Parse(flags.Get(FeatureFlags.ExitShortcut))
                ?? Unreadable(FeatureFlags.ExitShortcut, Shortcut.Parse(FeatureFlags.ExitShortcut.Default)!),
            GuideMenu: flags.IsOn(FeatureFlags.GuideMenu),
            PointerCombo: Shortcut.ParseButtons(flags.Get(FeatureFlags.PointerCombo)) ?? PadButtons.None,
            PointerMove: flags.Get(FeatureFlags.PointerMove));
        _surface = flags.IsOn(FeatureFlags.SurfaceWindows);
        _surfaceAfter = flags.GetMs(FeatureFlags.SurfaceAfterMs);
        _pointerAutoEnabled = flags.IsOn(FeatureFlags.PointerAuto);
        os.Input.Signaled += OnSignal;
        _policy = new(flags);
        _takeMethods = flags.GetList(FeatureFlags.TakeMethods);
        Timeline = timeline ?? new();
        _ownPids = [Environment.ProcessId];
        View = Snapshot();
        os.Foreground.WindowChanged += OnWindowChanged;
    }

    // The exit signals are a safety feature, so a value that can't be read falls back to the default instead of to nothing.
    private T Unreadable<T>(FlagDefinition flag, T fallback)
    {
        _log.Warn("config.flag-unreadable", ("flag", flag.Name), ("value", _flags.Get(flag)));
        return fallback;
    }

    public SessionView View { get; private set; }
    public FocusTimeline Timeline { get; }
    /// <summary>Raised on the stepping thread.</summary>
    public event Action<SessionView>? Changed;
    /// <summary>Raised on the stepping thread, after the session reacted to the signal.</summary>
    public event Action<InputSignal>? Signal;
    /// <summary>Raised on any thread when there is work, so that the owner can step early instead of polling fast.</summary>
    public event Action? WorkAvailable;

    private DateTimeOffset Now => _time.GetUtcNow();

    // Commands. Callable from any thread.

    public void SetUiWindow(WindowHandle window, int pid) => Post(() =>
    {
        // A restarted UI has a new process. The old number may be given to another program later.
        if (_uiPid != 0 && _uiPid != pid) _ownPids.Remove(_uiPid);
        _uiPid = pid;
        _ownPids.Add(pid);
        _uiWindow = window;
        if (_state is not SessionState.Desktop and not SessionState.InGame) Take(window, "ui-ready");
    });

    /// <summary>
    /// The UI calls this once its fullscreen window is showing, so the desktop never flashes when Explorer goes.
    /// </summary>
    public void Enter() => Post(() =>
    {
        if (!Move(SessionTrigger.Enter)) return;
        _policy.Reset();
        _error = null;
        (_guarded, _shellClosed, _keepingShell, _recloses) = (false, false, false, 0);
        try { _os.Foreground.Start(); }
        catch (Exception e) { _log.Error("guard.start-failed", ("error", e)); }
        try
        {
            _os.Input.Start(_input);
            _log.Info("input.started", ("active", string.Join(",", _os.Input.Active)));
        }
        catch (Exception e) { _log.Error("input.start-failed", ("error", e)); }

        var unguarded = _options.SafeMode ? "safe-mode" : _os.Elevated ? "elevated" : null;
        if (unguarded is null)
        {
            if (_os.Foreground.Describe(_uiWindow) is not { Visible: true }) _log.Warn("enter.ui-not-visible");
            // Order matters: the snapshot is on disk and the guard is confirmed alive before anything changes.
            var snapshot = SessionSnapshot.Capture(_options.SessionId, _os, Now,
                (what, e) => _log.Warn("snapshot.capture-failed", ("what", what), ("error", e)));
            if (_safety.Arm(snapshot))
            {
                _guarded = true;
                if (!CloseShell("enter") && _os.SessionDesktop)
                {
                    // The screen stayed on the user's own desktop, where nothing of this session can be seen.
                    // A session nobody sees must not go on: everything goes back, and whoever started us is told.
                    ExitNow("session-desktop-not-shown");
                    _error = "strict-failed";
                    return;
                }
            }
            else unguarded = "watchdog-failed";
        }
        if (unguarded is not null)
        {
            _log.Warn("session.unguarded", ("reason", unguarded));
            if (!_options.SafeMode) _error = unguarded;
        }
        Move(SessionTrigger.Entered);
        _nextSafetyCheck = Now + SafetyPoll;
        Take(_uiWindow, "enter");
    });

    public void Exit(string reason) => Post(() => ExitNow(reason));

    /// <summary>Ends the session on the calling thread. Only for use after the stepping thread has stopped.</summary>
    public void Shutdown(string reason)
    {
        ExitNow(reason);
        Publish();
    }

    private void ExitNow(string reason)
    {
        if (_state == SessionState.Desktop) return;
        _log.Info("session.exit", ("reason", reason));
        Move(SessionTrigger.Exit);
        _launch?.Cancel.Cancel();
        _launch = null;
        _attention.Clear();
        _notices.Clear();
        (_pointerAuto, _pointerManual, _pointerDeclinedFor) = (false, false, default);
        (_retake, _uiAlone, _retakes) = (false, false, 0);
        (_typeFor, _typeFromGame, _typing, TypeTitle, _welcomeUntil) = (default, false, null, null, default);
        (_invited, _invitedLast) = (null, default);
        _invitedWindows.Clear();
        // Said at once: what follows can take seconds, and the UI shows that the way out has begun.
        Publish();
        try { _os.Input.PointerMode = false; }
        catch (Exception e) { _log.Error("input.pointer-failed", ("error", e)); }
        try { _os.Foreground.Stop(); }
        catch (Exception e) { _log.Error("guard.stop-failed", ("error", e)); }
        try { _os.Input.Stop(); }
        catch (Exception e) { _log.Error("input.stop-failed", ("error", e)); }
        _displayBeforeGame = null; // The snapshot puts the display back, together with everything else.
        if (_guarded)
        {
            RestoreReport report;
            try { report = _safety.Disarm(); }
            catch (Exception e)
            {
                _log.Error("safety.disarm-failed", ("error", e));
                report = SystemRestorer.Restore(null, _os.Shell, _os.Display, _os.Power, _log);
            }
            _log.Write(report.Complete ? LogLevel.Info : LogLevel.Error, "session.restored",
                ("shell", report.Shell), ("display", report.Display), ("power", report.Power));
            if (!report.Complete) _error = "restore-incomplete";
        }
        (_guarded, _shellClosed, _keepingShell) = (false, false, false);
        Move(SessionTrigger.Exited);
    }

    private bool CloseShell(string reason)
    {
        _shellClosed = true;
        var result = _safety.CloseShell(_closeMethod);
        _log.Write(result.Closed ? LogLevel.Info : LogLevel.Warn, "shell.close",
            ("reason", reason), ("closed", result.Closed), ("method", result.Method), ("error", result.Error));
        return result.Closed;
    }

    private void CheckSafety()
    {
        if (!_guarded || Now < _nextSafetyCheck || _state is SessionState.Desktop or SessionState.Entering or SessionState.Exiting) return;
        _nextSafetyCheck = Now + SafetyPoll;
        if (!_safety.Armed)
        {
            // Someone ran the restore command. The system is theirs again, so stop changing it.
            Unguard("restored-externally");
            return;
        }
        if (!_safety.Heartbeat())
        {
            _log.Warn("watchdog.lost");
            if (!_safety.Rearm())
            {
                // Without a guard nothing may stay changed. Put everything back and carry on as in safe mode.
                _safety.Disarm();
                Unguard("watchdog-lost");
                return;
            }
            _log.Info("watchdog.replaced");
        }
        if (_os.Shell.State != ShellState.Running) return;
        // Explorer comes back when an app opens a folder. Close it again, but never fight it in a loop.
        if (_shellClosed && !_keepingShell && _recloses < _recloseLimit)
        {
            _recloses++;
            CloseShell("returned");
        }
        // On a desktop of its own, a session that the screen keeps leaving can't be seen and can't be left with a
        // button either. It ends, which is where the user already is.
        else if (_os.SessionDesktop) ExitNow("session-desktop-left");
        else _os.Shell.SetTaskbarVisible(false);
    }

    private void Unguard(string reason)
    {
        (_guarded, _shellClosed, _keepingShell) = (false, false, false);
        _error = reason;
        _log.Warn("session.unguarded", ("reason", reason));
    }

    public void StartGame(Game game, Func<CancellationToken, Task<LaunchSession>> launch) => Post(() =>
    {
        if (!Move(SessionTrigger.Launch)) return;
        _error = null;
        _policy.Reset();
        _recloses = 0;
        // On a desktop of its own there is no shell to keep: Explorer was never closed, it is just not shown.
        if (_guarded && game.KeepExplorer && !_os.SessionDesktop)
        {
            // Packaged apps and some launchers need the shell. It runs for this game, with the taskbar hidden.
            _keepingShell = true;
            if (_os.Shell.State != ShellState.Running && !_safety.RestoreShell()) _log.Warn("shell.restore-for-game-failed");
            _os.Shell.SetTaskbarVisible(false);
        }
        // Before the game starts, so that it opens on the display it is meant for. Never in safe mode, which changes nothing.
        if (_guarded && game.Display is { Empty: false } wish) ApplyGameDisplay(wish);
        var cancel = new CancellationTokenSource();
        // Task.Run keeps a slow or throwing store away from the session thread.
        var task = Task.Run(() => launch(cancel.Token), cancel.Token);
        // The store's answer is looked at in the very next step, not at the next poll.
        _ = task.ContinueWith(_ => Post(() => _nextPoll = Now), TaskScheduler.Default);
        _launch = new(game, task, cancel, new(_flags, Now)) { StartedAt = Now };
        _nextPoll = Now;
    });

    public void Choose(LaunchChoice choice) => Post(() =>
    {
        if (_state != SessionState.Launching || _launch is not { } launch) return;
        _log.Info("launch.choice", ("choice", choice));
        switch (choice)
        {
            case LaunchChoice.KeepWaiting:
                launch.Lifetime.KeepWaiting(Now);
                break;
            case LaunchChoice.ShowWindows:
                launch.ShowWindows = true;
                launch.Lifetime.KeepWaiting(Now);
                foreach (var w in _os.Foreground.EnumerateWindows().Where(w => w.IsRealWindow && !_ownPids.Contains(w.Pid)))
                    AddAttention(w, "launch-timeout");
                var candidate = _os.Foreground.EnumerateWindows()
                    .FirstOrDefault(w => w.IsRealWindow && _attention.ContainsKey(w.Handle));
                if (candidate is not null) Take(candidate.Handle, "show-windows");
                break;
            case LaunchChoice.Cancel:
                launch.Cancel.Cancel();
                if (launch.Processes.Count > 0) _os.Processes.RequestClose(Keys(launch));
                EndGame("cancelled");
                break;
        }
    });

    public void OpenUi() => Post(() => { if (Move(SessionTrigger.OpenUi)) Take(_uiWindow, "open-ui"); });

    public void ReturnToGame() => Post(() =>
    {
        // Without a game window there is nothing to return to, and the UI stays where the user can act.
        if (GameWindow() is { } window && Move(SessionTrigger.ReturnToGame)) Take(window.Handle, "return-to-game");
    });

    /// <param name="force">Ends the processes. The UI only sends this after the user confirmed it.</param>
    public void CloseGame(bool force) => Post(() =>
    {
        if (_launch is not { Processes.Count: > 0 } launch) return;
        _log.Info("game.close", ("force", force));
        if (force) _os.Processes.Terminate(Keys(launch)); else _os.Processes.RequestClose(Keys(launch));
    });

    public void ResolveAttention(string id, bool show) => Post(() =>
    {
        var (handle, item) = _attention.FirstOrDefault(a => a.Value.Id == id);
        if (item is null) return;
        _attention.Remove(handle);
        if (!show) return;
        _policy.Allow(handle);
        Take(handle, "attention");
    });

    private void Post(Action command)
    {
        _commands.Enqueue(command);
        WorkAvailable?.Invoke();
    }

    private void OnWindowChanged(WindowEvent e)
    {
        _windowEvents.Enqueue(e);
        WorkAvailable?.Invoke();
    }

    /// <summary>Processes everything that is due. Never blocks for long and never throws for a failing store.</summary>
    public void Step()
    {
        while (_commands.TryDequeue(out var command)) Guarded("command", command);
        while (_windowEvents.TryDequeue(out var e)) Guarded("window-event", () => HandleWindow(e));
        Guarded("launch", UpdateLaunch);
        Guarded("focus", CheckFocus);
        Guarded("safety", CheckSafety);
        Guarded("typing", CheckTyping);
        Guarded("frames", WatchFrames);
        Publish();
    }

    // One failing step must not take the session thread down with it: the exit commands run on this thread.
    private void Guarded(string what, Action step)
    {
        try { step(); }
        catch (Exception e) { _log.Error("engine.step-failed", ("what", what), ("error", e.ToString())); }
    }

    private void Publish()
    {
        var view = Snapshot();
        if (view.SameAs(View)) return;
        View = view;
        Changed?.Invoke(view);
    }

    private void UpdateLaunch()
    {
        if (_launch is not { } launch || Now < _nextPoll) return;
        _nextPoll = Now + (_state == SessionState.Launching ? LaunchPoll : GamePoll);

        if (launch.Session is null)
        {
            if (launch.Task.IsFaulted || launch.Task.IsCanceled)
            {
                _error = "launch-failed";
                _log.Error("launch.failed", ("game", launch.Game.Id), ("error", launch.Task.Exception?.GetBaseException()));
                EndGame("launch-failed");
                return;
            }
            if (launch.Task.IsCompletedSuccessfully)
            {
                launch.Session = launch.Task.Result;
                launch.Matcher = new(launch.Session);
            }
        }
        RefreshGame(launch);

        var steam = launch.Session?.SteamAppId is { } app && _os.Steam.RunningAppId is { } running ? running == app : (bool?)null;
        var before = launch.Lifetime.Phase;
        var phase = launch.Lifetime.Observe(new(launch.Processes.Count > 0, launch.Window is not null, steam), Now);
        if (phase != before)
            _log.Info("game.phase", ("game", launch.Game.Id), ("phase", phase), ("evidence", launch.Lifetime.Evidence),
                ("processes", string.Join(",", launch.Processes.Select(p => p.Name))));

        switch (phase)
        {
            case GamePhase.Running when _state == SessionState.Launching:
                foreach (var stale in _attention.Keys.Where(h => _os.Foreground.Describe(h) is null).ToList()) _attention.Remove(stale);
                // The launcher has done its part. From here on its windows are ordinary noise again.
                foreach (var handle in launch.Surfaced) _policy.Revoke(handle);
                launch.Surfaced.Clear();
                launch.Waiting.Clear();
                launch.Interactive = false;
                Move(SessionTrigger.GameReady);
                Take(launch.Window!.Handle, "game-ready");
                break;
            case GamePhase.Running when before == GamePhase.ExitPending && _state == SessionState.InGame && launch.Window is { } back:
                Take(back.Handle, "game-restarted");
                break;
            case GamePhase.ExitPending when before != GamePhase.ExitPending && _state == SessionState.InGame:
                // Don't wait for the grace period: an empty desktop must never show.
                Take(_uiWindow, "game-gone");
                break;
            case GamePhase.Exited:
                if (launch.Lifetime.FailedToStart) _error = "game-ended-early";
                EndGame("exited");
                break;
        }
    }

    private void RefreshGame(Launch launch)
    {
        if (launch.Matcher is null) return;
        launch.Processes = launch.Matcher.Match(_os.Processes.Snapshot());
        launch.Pids = [.. launch.Processes.Select(p => p.Pid)];
        launch.Window = launch.Pids.Count == 0 ? null : _os.Foreground.EnumerateWindows()
            .Where(w => w.IsRealWindow && launch.Pids.Contains(w.Pid)).MaxBy(w => (long)w.Width * w.Height);
        // Windows keeps a normal process away from one that runs as administrator: no path, no start time, no close request.
        if (launch.Processes.Any(p => p.Key.StartedTicks == 0 && p.Path is null)) _notices.Add("game-elevated");
    }

    /// <summary>
    /// Sets the main display the way one game wants it. The state from before is kept and put back when the game
    /// ends; the session's snapshot holds it too, for every way a session can end.
    /// </summary>
    private void ApplyGameDisplay(GameDisplay wish)
    {
        try
        {
            var displays = _os.Display.Capture();
            if ((displays.FirstOrDefault(d => d.Primary) ?? displays.FirstOrDefault()) is not { } now) return;
            var wanted = wish.On(now);
            if (wanted == now) return;
            // Only what Windows itself lists for this display is ever asked for.
            if ((wanted.Width, wanted.Height, wanted.RefreshHz) != (now.Width, now.Height, now.RefreshHz)
                && !_os.Display.Modes(now.Device).Contains(new(wanted.Width, wanted.Height, wanted.RefreshHz)))
            {
                _log.Warn("display.for-game", ("applied", false), ("reason", "not-listed"), ("width", wanted.Width), ("height", wanted.Height), ("hz", wanted.RefreshHz));
                _notices.Add("display-not-set");
                return;
            }
            _displayBeforeGame = now;
            var ok = _os.Display.Apply(wanted);
            _log.Write(ok ? LogLevel.Info : LogLevel.Warn, "display.for-game", ("applied", ok), ("width", wanted.Width), ("height", wanted.Height), ("hz", wanted.RefreshHz), ("hdr", wanted.Hdr));
            if (ok) return;
            // Whatever part of it Windows took is taken back, so that a half-set display does not stay.
            _notices.Add("display-not-set");
            RestoreGameDisplay();
        }
        catch (Exception e) { _log.Error("display.for-game-failed", ("error", e)); }
    }

    private void RestoreGameDisplay()
    {
        if (_displayBeforeGame is not { } before) return;
        _displayBeforeGame = null;
        try
        {
            var ok = _os.Display.Capture().FirstOrDefault(d => d.Device == before.Device) is not { } now || now == before || _os.Display.Apply(before);
            _log.Write(ok ? LogLevel.Info : LogLevel.Warn, "display.after-game", ("restored", ok));
        }
        catch (Exception e) { _log.Error("display.after-game-failed", ("error", e)); }
    }

    private void EndGame(string reason)
    {
        _log.Info("game.ended", ("game", _launch?.Game.Id), ("reason", reason));
        RestoreGameDisplay();
        _launch = null;
        _notices.Clear();
        (_pointerManual, _pointerDeclinedFor) = (false, default);
        Move(SessionTrigger.GameEnded);
        if (_keepingShell)
        {
            _keepingShell = false;
            if (_guarded) CloseShell("game-ended");
        }
        Take(_uiWindow, "game-ended");
    }

    private void HandleWindow(WindowEvent e)
    {
        if (e.Kind == WindowEventKind.Destroyed) _attention.Remove(e.Handle);
        else if (e.Kind == WindowEventKind.Foreground) HandleForeground(e.Handle, e.At);
        else if (e.Kind == WindowEventKind.Shown) HandleShown(e.Handle);
    }

    private void HandleForeground(WindowHandle handle, DateTimeOffset at)
    {
        if (_state is SessionState.Desktop or SessionState.Exiting) return;
        // Events can arrive late. Only the window that is in front now matters.
        if (_os.Foreground.Foreground != handle || _os.Foreground.Describe(handle) is not { } window) return;
        var before = _lastForeground;
        _lastForeground = handle;

        var started = _time.GetTimestamp();
        var own = _ownPids.Contains(window.Pid);
        // A game that has just started may come to the front before the next poll finds its process.
        if (_launch is { } launch && !own && !launch.Pids.Contains(window.Pid)) RefreshGame(launch);
        var classification = _classifier.Classify(window, new(_launch?.Game.Id, _launch?.Pids ?? [], _ownPids));
        if (classification.Class == WindowClass.Unknown && TryAdopt(window)) classification = new(WindowClass.Game, "adopted-fullscreen");
        if (Now <= _welcomeUntil && !own && classification.Class == WindowClass.Unknown && window.IsRealWindow && _state is SessionState.Home or SessionState.Overlay)
        {
            _welcomeUntil = default;
            _policy.Allow(window.Handle);
            _log.Info("focus.welcomed", ("process", window.ProcessName));
        }
        if (!own && classification.Class != WindowClass.Game && window.IsRealWindow)
        {
            if (Invited(window)) Accept(window, "front");
            else if (!_policy.IsAllowed(handle) && OpenedFromInvited(window, before)) Accept(window, "from-invited");
        }
        var decision = _policy.Decide(window, classification, Now);
        var overridden = classification.Class is not (WindowClass.Own or WindowClass.Game) && _policy.IsAllowed(window.Handle) ? "user-allowed" : null;
        if (_launch is { ShowWindows: true } && _state == SessionState.Launching)
            (decision, overridden) = (decision with { Action = FocusAction.Allow }, "show-windows");
        else if (_launch is { Window: null } starting && _state == SessionState.Launching && _surface && MayBeLauncher(window, classification))
        {
            // Before the game shows, a window like this is most likely its launcher. If it only passes by, it may do
            // so behind the splash. If it stays, it waits for the user, and CheckWaiting brings it forward.
            if (starting.Surfaced.Contains(window.Handle)) overridden = "launcher-surfaced";
            else if (decision.Action == FocusAction.Correct)
            {
                if (starting.Interactive || _surfaceAfter <= TimeSpan.Zero)
                {
                    Surface(starting, window);
                    (decision, overridden) = (decision with { Action = FocusAction.Allow, NeedsAttention = false }, "launcher-surfaced");
                }
                else starting.Waiting.TryAdd(window.Handle, Now);
            }
        }

        if (classification.Class == WindowClass.Game && _state is SessionState.InGame or SessionState.Launching)
        {
            // With the UI directly behind the game, Windows falls back to the UI when the game's window closes.
            _os.Foreground.PlaceBehind(_uiWindow, window.Handle);
        }
        else if (own && _state == SessionState.InGame && GameWindow() is not null)
        {
            // Windows activates our UI when a popup over the game closes. Hand focus on to the game.
            if (_policy.TryConsume(window, Now)) (decision, overridden) = (decision with { Action = FocusAction.Correct }, "hand-to-game");
            // The game keeps giving focus away. Stay in the UI, where the user can choose.
            else
            {
                overridden = "quick-menu";
                Move(SessionTrigger.OpenUi);
            }
        }

        // A window nobody can see has nothing to ask of the user. While our own screen is what they look at, it may
        // not keep the keyboard: not by winning a fight for it, and not by being a kind of window that is left alone.
        var unseen = !own && UiHasTheScreen && classification.Class != WindowClass.Game && !window.CanBeSeen && !_policy.IsAllowed(window.Handle);
        if (unseen && decision.Action != FocusAction.Correct) overridden = "unseen";

        FocusAttempt? attempt = null;
        if (decision.Action == FocusAction.Correct)
        {
            if (!own) _os.Foreground.SendBehind(window.Handle);
            attempt = Take(FocusTarget(), "guard");
        }
        if (decision.NeedsAttention && !unseen)
            AddAttention(window, decision.Action == FocusAction.Yield ? "focus-fight" : classification.Class == WindowClass.Required ? "required" : "unknown");

        // A window that stays in front and is neither ours nor the game needs a mouse. The controller becomes one.
        _pointerAuto = !own && !unseen && classification.Class != WindowClass.Game && decision.Action != FocusAction.Correct && handle != _pointerDeclinedFor;
        if (_pointerManual && handle != _pointerManualFor) _pointerManual = false;
        ApplyPointer();
        // What was pushed away and is still in front, and what cannot be seen, is tried again at every look.
        _retake = UiHasTheScreen && !own && (unseen || (decision.Action == FocusAction.Correct && attempt is not { Success: true }));
        _uiAlone = unseen;
        if (!_retake) _retakes = 0;

        Timeline.Add(new()
        {
            At = at, State = _state.ToString(), GameId = _launch?.Game.Id, Window = window,
            Relation = own ? "own" : classification.Class == WindowClass.Game ? "game" : "other",
            Class = classification.Class, Rule = classification.Rule, Action = decision.Action, Override = overridden,
            Method = attempt?.Method, Restored = attempt?.Success, TookMs = _time.GetElapsedTime(started).TotalMilliseconds,
        });
    }

    /// <summary>
    /// Some games can't be tied to their launch: they live in another launcher's folder and are started by a service.
    /// Pushing their window behind would look like a game that never starts. So while a launch is active, a new
    /// program's fullscreen window that no rule knows is taken to be the game.
    /// </summary>
    private bool TryAdopt(WindowInfo window)
    {
        if (!_adopt || _launch is not { Matcher: { } matcher } launch || _state is not (SessionState.Launching or SessionState.InGame)) return false;
        if (!window.IsRealWindow || !window.CoversMonitor) return false;
        var process = _os.Processes.Snapshot().FirstOrDefault(p => p.Pid == window.Pid);
        // Only a program that started after the launch can be its game. A start time of 0 means Windows won't say.
        if (process is null || (process.Key.StartedTicks != 0 && process.Key.StartedTicks < launch.StartedAt.UtcTicks)) return false;
        matcher.Adopt(process.Key);
        RefreshGame(launch);
        _log.Info("game.adopted", ("game", launch.Game.Id), ("process", process.Name), ("title", window.Title));
        return launch.Pids.Contains(window.Pid);
    }

    /// <summary>A window nobody knows, or one that a rule marks as a launcher's. Overlays, updaters and other known noise never qualify.</summary>
    private static bool MayBeLauncher(WindowInfo window, Classification classification) =>
        window.IsRealWindow && (classification.Class == WindowClass.Unknown || classification is { Class: WindowClass.Noise, Launcher: true });

    /// <summary>
    /// Windows does not let a background program put its new window in front, so a launcher's window can open
    /// behind the splash without ever asking for focus. Shown windows are therefore looked at as well.
    /// </summary>
    private void HandleShown(WindowHandle handle)
    {
        if (_launch is not { } launch || _state is not (SessionState.Launching or SessionState.InGame) || handle == _uiWindow) return;
        if (_os.Foreground.Describe(handle) is not { IsRealWindow: true } window || _ownPids.Contains(window.Pid)) return;
        var classification = _classifier.Classify(window, new(launch.Game.Id, launch.Pids, _ownPids));
        var starting = _state == SessionState.Launching && launch.Window is null && _surface;
        if (classification.Class == WindowClass.Required)
        {
            AddAttention(window, "required");
            // Something the user has to answer before the game can start. It gets the screen at once.
            if (starting && _os.Foreground.Foreground != handle) Take(handle, "required-shown");
        }
        else if (starting && MayBeLauncher(window, classification)) launch.Waiting.TryAdd(handle, Now);
    }

    private void Surface(Launch launch, WindowInfo window)
    {
        launch.Interactive = true;
        launch.Surfaced.Add(window.Handle);
        launch.Waiting.Remove(window.Handle);
        _attention.Remove(window.Handle);
        _policy.Allow(window.Handle);
        _log.Info("launch.window-surfaced", ("game", launch.Game.Id), ("process", window.ProcessName), ("title", window.Title));
    }

    /// <summary>
    /// A game's launcher can stop and wait for a click: an update notice, a choice of versions, a Play button. Behind
    /// the splash nobody would see it, and the launch would hang. So a window that came forward during a launch and
    /// is still there after a moment is brought to the front and left there.
    /// </summary>
    private void CheckWaiting()
    {
        if (_launch is not { Window: null, Waiting.Count: > 0 } launch || _state != SessionState.Launching) return;
        WindowInfo? longest = null;
        foreach (var (handle, since) in launch.Waiting.ToList())
        {
            if (_os.Foreground.Describe(handle) is not { Visible: true } window) launch.Waiting.Remove(handle);
            else if (Now - since >= _surfaceAfter && (longest is null || since < launch.Waiting[longest.Handle])) longest = window;
        }
        if (longest is null) return;
        Surface(launch, longest);
        Take(longest.Handle, "launcher-surfaced");
    }

    private void ApplyPointer()
    {
        var wanted = (_pointerAuto && _pointerAutoEnabled) || _pointerManual;
        if (_os.Input.PointerMode == wanted) return;
        _os.Input.PointerMode = wanted;
        _log.Info("input.pointer", ("on", wanted), ("by", _pointerManual ? "user" : "window"), ("active", string.Join(",", _os.Input.Active)));
    }

    /// <summary>Catches what the event stream missed: a dropped event, or a game window that came back without taking focus.</summary>
    private void CheckFocus()
    {
        CheckWaiting();
        // The helper starts in the background. Its outcome belongs in the log, where a remote diagnosis looks for it.
        if (_state != SessionState.Desktop && _os.Foreground.HelperState is var helper && helper != _helperState && helper != "starting")
        {
            _helperState = helper;
            _log.Info("focus.helper", ("state", helper));
        }
        if (_focusPoll <= TimeSpan.Zero || Now < _nextFocusPoll || _state is SessionState.Desktop or SessionState.Entering or SessionState.Exiting) return;
        _nextFocusPoll = Now + _focusPoll;
        CheckInvited();
        var front = _os.Foreground.Foreground;
        if (front.IsNone)
        {
            // Nothing has focus, which Windows allows for a moment. Don't leave it that way.
            if (_lastForeground.IsNone) Retake("nothing-focused");
            _lastForeground = WindowHandle.None;
            _uiAlone = UiHasTheScreen;
        }
        else if (front != _lastForeground || (front == _uiWindow && _state == SessionState.InGame && GameWindow() is not null))
            HandleForeground(front, Now);
        else if (front == _uiWindow)
        {
            (_retake, _uiAlone) = (false, false);
            // Quiet for a while: whatever kept coming back has stopped, and the next one is met at once again.
            if (Now - _retookAt > RetakeCalm) _retakeWait = TimeSpan.Zero;
        }
        else if (UiHasTheScreen)
        {
            // The same window as at the last look, and it is not ours. It may have gone out of sight since, or it
            // was told to go and stayed: then the home screen would sit there with the keyboard somewhere else.
            if (_os.Foreground.Describe(front) is not { } window) Retake("front-gone");
            else if (!_ownPids.Contains(window.Pid) && (_retake || (!window.CanBeSeen && !_policy.IsAllowed(front))))
            {
                (_retake, _uiAlone) = (true, _uiAlone || !window.CanBeSeen);
                if (!window.CanBeSeen && _pointerAuto) { _pointerAuto = false; ApplyPointer(); }
                Retake(window.CanBeSeen ? "guard-again" : "unseen");
            }
        }
        else if (!UiHasTheScreen) (_retake, _uiAlone, _retakes) = (false, false, 0);
    }

    /// <summary>The home screen or the menu over a game is up: our own window is what the user looks at and steers.</summary>
    private bool UiHasTheScreen => _state is SessionState.Home or SessionState.Overlay;

    /// <summary>
    /// Takes focus for what should have it, again and again for as long as it is owed. The first tries are logged,
    /// then every twentieth, so that a window that never lets go cannot fill the log.
    /// </summary>
    private void Retake(string reason)
    {
        var target = FocusTarget();
        if (target.IsNone || _os.Foreground.Foreground == target || Now < _retookAt + _retakeWait) return;
        var attempt = _os.Foreground.TakeFocus(target, _takeMethods);
        _retakes++;
        if (attempt.Success || _retakes <= 3 || _retakes % 20 == 0)
            _log.Write(attempt.Success ? LogLevel.Info : LogLevel.Warn, "focus.take", ("reason", reason), ("window", target),
                ("method", attempt.Method), ("tried", string.Join(",", attempt.Tried)), ("attempt", _retakes));
        if (!attempt.Success) return;
        // A window that takes the keyboard back every time is met less and less often, up to a limit. The UI hears
        // the controller in between all the same.
        (_retake, _retakes, _retookAt) = (false, 0, Now);
        _retakeWait = _retakeWait == TimeSpan.Zero ? _focusPoll : _retakeWait * 2 < RetakeSlowest ? _retakeWait * 2 : RetakeSlowest;
    }

    private static readonly TimeSpan RetakeSlowest = TimeSpan.FromSeconds(8), RetakeCalm = TimeSpan.FromSeconds(30);
    private DateTimeOffset _retookAt;
    private TimeSpan _retakeWait;

    /// <summary>The frame meter follows the game's window: its process is measured while the game is on, and nothing otherwise.</summary>
    private void WatchFrames()
    {
        if (_os.Frames is not { } frames) return;
        var pid = _state is SessionState.InGame or SessionState.Overlay && _launch is { Lifetime.Phase: GamePhase.Running, Window: { } game } ? game.Pid : (int?)null;
        if (pid == _framesPid) return;
        frames.Watch(_framesPid = pid);
    }

    private WindowInfo? GameWindow() =>
        _launch is { Lifetime.Phase: GamePhase.Running, Window: { } game } && _os.Foreground.Describe(game.Handle) is not null ? game : null;

    private void OnSignal(InputSignal signal) => Post(() =>
    {
        if (_state is SessionState.Desktop or SessionState.Exiting) return;
        _log.Info("input.signal", ("signal", signal), ("state", _state));
        if (signal == InputSignal.Exit)
        {
            ExitNow("exit-signal");
            return;
        }
        if (signal == InputSignal.Type)
        {
            AskForText();
            return;
        }
        if (signal == InputSignal.Pointer)
        {
            // The user's switch turns off whatever is on, and otherwise turns the mode on for the window in front.
            var front = _os.Foreground.Foreground;
            if (_os.Input.PointerMode) (_pointerAuto, _pointerManual, _pointerDeclinedFor) = (false, false, front);
            // Our own UI reads the controller itself. A pointer on top of that would act twice.
            else if (_os.Foreground.Describe(front) is { } window && !_ownPids.Contains(window.Pid))
                (_pointerManual, _pointerManualFor, _pointerDeclinedFor) = (true, front, default);
            ApplyPointer();
            Signal?.Invoke(signal);
            return;
        }
        if (_state == SessionState.InGame && Move(SessionTrigger.OpenUi)) Take(_uiWindow, "menu");
        else if (_state == SessionState.Overlay && GameWindow() is { } game && Move(SessionTrigger.ReturnToGame)) Take(game.Handle, "menu");
        // At home with another program's window in front, such as Steam's or a page of Windows' settings the user
        // asked for: the menu button is the way back to our own screen. The window stays open behind it.
        else if (_state == SessionState.Home && _os.Foreground.Foreground != _uiWindow) Take(_uiWindow, "menu-home");
        Signal?.Invoke(signal);
    });

    /// <summary>
    /// A launcher that asks for a name or a password has no keyboard a controller could use. While the controller is
    /// its mouse, one button brings our own keyboard to the front; what is written there is then typed into that
    /// window. Never into a game, and never into our own windows.
    /// </summary>
    private void AskForText()
    {
        var front = _os.Foreground.Foreground;
        if (!_os.Input.PointerMode || _os.Foreground.Describe(front) is not { } window || _ownPids.Contains(window.Pid)) return;
        if (_launch?.Window?.Handle == front || _classifier.Classify(window, new(_launch?.Game.Id, _launch?.Pids ?? [], _ownPids)).Class == WindowClass.Game) return;
        _typeFromGame = _state == SessionState.InGame;
        if (_typeFromGame && !Move(SessionTrigger.OpenUi)) return;
        _notices.Remove("text-not-typed");
        (_typeFor, _typing, TypeTitle) = (front, null, window.Title.Length > 0 ? window.Title : window.ProcessName);
        _log.Info("input.text-asked", ("window", front), ("process", window.ProcessName));
        Take(_uiWindow, "type");
        Signal?.Invoke(InputSignal.Type);
    }

    /// <summary>What the user wrote for the window they asked about, or null when they gave up. The window comes back to the front either way.</summary>
    public void TypeText(string? text) => Post(() =>
    {
        var (target, fromGame) = (_typeFor, _typeFromGame);
        (_typeFor, _typeFromGame, TypeTitle) = (default, false, null);
        if (target.IsNone || _state is SessionState.Desktop or SessionState.Exiting) return;
        if (fromGame && _state == SessionState.Overlay) Move(SessionTrigger.ReturnToGame);
        if (_os.Foreground.Describe(target) is null)
        {
            // It closed while the user wrote.
            if (text is not null) _notices.Add("text-not-typed");
            Take(FocusTarget(), "type-gone");
            return;
        }
        _policy.Allow(target);
        Take(target, "type");
        if (TypedText.IsValid(text)) _typing = (target, text!, Now + TypeSettle, Now + TypeWait);
    });

    private void CheckTyping()
    {
        if (_typing is not { } typing) return;
        if (Now >= typing.NotBefore && _os.Foreground.Foreground == typing.Window)
        {
            _typing = null;
            // Only how much was written is ever logged: it may be a password.
            var taken = _os.Input.Type(typing.Text);
            _log.Write(taken ? LogLevel.Info : LogLevel.Warn, "input.text-typed", ("characters", typing.Text.Length), ("taken", taken));
            if (!taken) _notices.Add("text-not-typed");
        }
        else if (Now >= typing.Until)
        {
            _typing = null;
            _log.Warn("input.text-dropped", ("characters", typing.Text.Length));
            _notices.Add("text-not-typed");
        }
    }

    private WindowHandle FocusTarget() =>
        _state == SessionState.InGame && _launch?.Window is { } window && _os.Foreground.Describe(window.Handle) is not null
            ? window.Handle : _uiWindow;

    private FocusAttempt? Take(WindowHandle window, string reason)
    {
        if (window.IsNone) return null;
        if (_os.Foreground.Foreground == window) return new(true, "already", []);
        var attempt = _os.Foreground.TakeFocus(window, _takeMethods);
        _log.Write(attempt.Success ? LogLevel.Info : LogLevel.Warn, "focus.take", ("reason", reason), ("window", window),
            ("method", attempt.Method), ("tried", string.Join(",", attempt.Tried)));
        return attempt;
    }

    private void AddAttention(WindowInfo window, string reason) =>
        _attention.TryAdd(window.Handle, new(window.Handle.ToString(), window.ProcessName, window.Title, reason));

    private bool Move(SessionTrigger trigger)
    {
        if (SessionMachine.Next(_state, trigger) is not { } next)
        {
            _log.Warn("state.rejected", ("state", _state), ("trigger", trigger));
            return false;
        }
        _log.Info("state", ("from", _state), ("to", next), ("trigger", trigger));
        _state = next;
        return true;
    }

    private static List<ProcessKey> Keys(Launch launch) => [.. launch.Processes.Select(p => p.Key)];

    private SessionView Snapshot() => new(_state, _launch?.Game.Id, _launch?.Lifetime.Phase, _launch?.Lifetime.TimedOut ?? false,
        _os.Network.IsOnline, [.. _attention.Values], _error, _guarded, Notices());

    private IReadOnlyList<string> Notices()
    {
        var launcher = _state == SessionState.Launching && _launch is { Interactive: true };
        var pointer = (_pointerAuto && _pointerAutoEnabled) || _pointerManual;
        // Nothing the user could see stands before our own screen. The UI then acts on the controller even while
        // Windows has the keyboard somewhere else, so that a window out of sight can never leave it deaf.
        var alone = _uiAlone && UiHasTheScreen && !pointer;
        if (!launcher && !pointer && !alone) return [.. _notices];
        var all = new SortedSet<string>(_notices);
        if (launcher) all.Add("launcher-window");
        if (pointer) all.Add("pointer");
        if (alone) all.Add("ui-alone");
        return [.. all];
    }

    public void Dispose()
    {
        _os.Foreground.WindowChanged -= OnWindowChanged;
        _os.Input.Signaled -= OnSignal;
        _os.Foreground.Stop();
    }
}
