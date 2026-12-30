using App.Core.Config;
using App.Core.Diagnostics;
using App.Core.Focus;
using App.Core.Platform;
using App.Core.Safety;
using App.Core.Session;
using App.Core.Stores;

namespace App.Platform.Sim;

/// <summary>A recorded foreground change next to what the engine did when the same window came to the front in the simulator.</summary>
/// <param name="Replayed">Null when the simulated session never got to see this window in front.</param>
public sealed record SimReplayStep(FocusRecord Recorded, FocusRecord? Replayed)
{
    public bool Same => Replayed is { } now && now.Class == Recorded.Class && now.Action == Recorded.Action;

    public override string ToString()
    {
        var w = Recorded.Window;
        var now = Same ? "" : Replayed is { } r ? $"   NOW {r.State} {r.Class}/{r.Rule} -> {r.Action}" : "   NOW not reached";
        return $"{(Same ? " " : "!")} {Recorded.At:HH:mm:ss.fff} {Recorded.State,-9} {w.ProcessName} [{w.ClassName}] \"{w.Title}\"   {Recorded.Class}/{Recorded.Rule} -> {Recorded.Action}{now}";
    }
}

/// <summary>
/// Plays a recorded focus timeline back in the simulator: the same windows come to the front at the same times, in a
/// simulated Windows, and the real session engine reacts. Where <see cref="FocusReplay"/> re-runs the rules only,
/// this re-runs everything the engine does about focus, so a timeline from a real PC becomes a regression test for it.
///
/// The recording says what happened, not why. The replay rebuilds the rest from it: a game is launched when records
/// start naming one and ends when they stop, the quick menu opens and closes when the recorded state says so, and
/// the user's recorded choices are made again.
/// </summary>
public static class SimReplay
{
    private const double StepMs = 50;
    private const int MaxSteps = 400;

    public static IReadOnlyList<SimReplayStep> Run(IReadOnlyList<FocusRecord> records, WindowClassifier classifier, FeatureFlags flags)
    {
        if (records.Count == 0) return [];
        var clock = new Clock(records[0].At - TimeSpan.FromMilliseconds(2 * StepMs));
        var world = new SimWorld(clock);
        var os = SimPlatform.Create(world);
        using var engine = new SessionEngine(os, new NoSafetyNet(), new("replay", SafeMode: true), flags, classifier, clock, NullLog.Instance);

        var ui = world.StartProcess("ui");
        var uiWindow = world.OpenWindow(ui.Pid, "UI").Handle;
        engine.SetUiWindow(uiWindow, ui.Pid);
        engine.Enter();

        var steps = new List<SimReplayStep>();
        var pids = new Dictionary<int, int>();
        var handles = new Dictionary<WindowHandle, WindowHandle>();
        var gamePids = new List<int>();
        ProcessInfo? root = null;
        var consumed = 0;
        var showedWindows = false;

        void Step(double ms = 0)
        {
            clock.Advance(ms);
            world.Step();
            engine.Step();
        }

        void EndGame()
        {
            foreach (var pid in gamePids) world.EndProcess(pid);
            gamePids.Clear();
            (root, showedWindows) = (null, false);
        }

        FocusRecord? Next(WindowHandle handle)
        {
            var all = engine.Timeline.Records.ToList();
            for (var i = consumed; i < all.Count; i++)
            {
                if (all[i].Window.Handle != handle) continue;
                consumed = i + 1;
                return all[i];
            }
            return null;
        }

        Step();
        foreach (var record in records)
        {
            // A game that the recording has moved on from must be gone before the clock moves, so its end takes the time it took.
            if (engine.View.GameId is { } running && running != record.GameId) EndGame();

            var gap = (record.At - clock.GetUtcNow()).TotalMilliseconds;
            if (gap > MaxSteps * StepMs)
            {
                // A long quiet stretch: let the engine settle, then jump.
                for (var i = 0; i < MaxSteps / 2; i++) Step(StepMs);
                clock.Advance((record.At - clock.GetUtcNow()).TotalMilliseconds - MaxSteps / 2 * StepMs);
            }
            while (clock.GetUtcNow() < record.At) Step(Math.Min(StepMs, (record.At - clock.GetUtcNow()).TotalMilliseconds));

            if (record.GameId is { } gameId && engine.View.GameId is null && engine.View.State == SessionState.Home)
            {
                var parts = gameId.Split(':', 2);
                var game = new Game { Store = parts[0], StoreGameId = parts.Length > 1 ? parts[1] : "", Title = gameId, Installed = true };
                // Stands in for whatever the store started. It has no window, and keeps the launch alive until the recording moves on.
                root = world.StartProcess("replay-launch");
                gamePids.Add(root.Pid);
                var session = new LaunchSession { Game = game, Root = root.Key };
                // The launch answer arrives from another thread, as from a real store. Wait for it, so that the replay
                // does not depend on how busy the thread pool is.
                using var answered = new ManualResetEventSlim();
                void Answered() => answered.Set();
                engine.WorkAvailable += Answered;
                engine.StartGame(game, _ => Task.FromResult(session));
                answered.Reset();
                Step();
                answered.Wait(TimeSpan.FromSeconds(5));
                engine.WorkAvailable -= Answered;
                Step();
            }

            // The recorded state is the one after the engine reacted. Only the user's own moves have to be made for it.
            if (record.Override is not "quick-menu")
            {
                if (record.State == nameof(SessionState.Overlay) && engine.View.State == SessionState.InGame) engine.OpenUi();
                else if (record.State == nameof(SessionState.InGame) && engine.View.State == SessionState.Overlay) engine.ReturnToGame();
            }
            if (record.Override == "show-windows" && !showedWindows)
            {
                showedWindows = true;
                engine.Choose(LaunchChoice.ShowWindows);
            }
            Step();

            var own = record.Relation == "own";
            if (!own && !pids.ContainsKey(record.Window.Pid))
            {
                // A window that the engine had to adopt belongs to a program it could not tie to the launch.
                var child = record.Relation == "game" && record.Rule != "adopted-fullscreen" && root is not null;
                var process = world.StartProcess(record.Window.ProcessName, parent: child ? root!.Pid : 0);
                pids[record.Window.Pid] = process.Pid;
                if (record.Relation == "game") gamePids.Add(process.Pid);
            }

            handles.TryGetValue(record.Window.Handle, out var handle);
            if (own) handle = uiWindow;
            var exists = !handle.IsNone && world.Windows.Any(w => w.Handle == handle);

            if (record.Override == "user-allowed" && exists
                && engine.View.Attention.FirstOrDefault(a => a.Process == record.Window.ProcessName && a.Title == record.Window.Title) is { } item)
            {
                engine.ResolveAttention(item.Id, show: true);
                Step();
            }

            // While a game shows a window, the engine hands focus from the UI straight back to it. A recording where
            // the UI simply stayed in front therefore says that the game's window was gone at that moment.
            if (own && record is { State: nameof(SessionState.InGame), Action: FocusAction.Allow, Override: null })
            {
                foreach (var window in world.Windows.Where(w => gamePids.Contains(w.Pid))) world.CloseWindow(window.Handle);
                Step();
            }

            var replayed = exists ? Next(handle) : null;
            if (replayed is null)
            {
                if (exists) world.Activate(handle);
                else
                {
                    var w = record.Window;
                    // The simulated screen is 1920 by 1080. What matters is whether the window covered its monitor.
                    var (width, height) = w.CoversMonitor ? (1920, 1080) : (Math.Clamp(w.Width, 1, 1900), Math.Clamp(w.Height, 1, 1060));
                    handle = world.OpenWindow(pids[w.Pid], w.Title, w.ClassName, width: width, height: height).Handle;
                    handles[w.Handle] = handle;
                }
                Step();
                replayed = Next(handle);
            }
            steps.Add(new(record, replayed));
        }
        return steps;
    }

    private sealed class Clock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;
        public override DateTimeOffset GetUtcNow() => _now;
        public override long GetTimestamp() => _now.Ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public void Advance(double ms) => _now = _now.AddMilliseconds(Math.Max(0, ms));
    }

    /// <summary>A replay changes nothing, so there is nothing to guard.</summary>
    private sealed class NoSafetyNet : ISafetyNet
    {
        public bool Arm(SessionSnapshot snapshot) => true;
        public bool Armed => false;
        public bool Heartbeat() => true;
        public bool Rearm() => true;
        public ShellCloseResult CloseShell(string method) => new(false, method, "replay");
        public bool RestoreShell() => true;
        public RestoreReport Disarm() => new(true, true, true);
        public void Dispose() { }
    }
}
