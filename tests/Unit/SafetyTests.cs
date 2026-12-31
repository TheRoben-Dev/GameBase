using System.Collections.Concurrent;
using App.Core.Diagnostics;
using App.Core.Platform;
using App.Core.Safety;

namespace App.Tests.Unit;

/// <summary>A shell, display and power plan that can be told to fail.</summary>
public sealed class FakeSystem : IShellController, IDisplayController, IPowerController
{
    public static readonly Guid Balanced = Guid.Parse("00000000-0000-0000-0000-00000000000b"), Performance = Guid.Parse("00000000-0000-0000-0000-00000000000f");
    public bool ShellRunning = true, TaskbarVisible = true, FailShell, ThrowOnDisplay, FailPower;
    public List<DisplayState> Displays = [new("D1", 1920, 1080, 60, false)];
    public Guid? Plan = Balanced;
    public List<string> Calls = [];

    public PlatformServices Services => new("fake", null!, null!, null!, this, this, this, null!, null!, null!, null!);

    public ShellState State => ShellRunning ? ShellState.Running : ShellState.NotRunning;
    public ShellCloseResult Close(string method)
    {
        Calls.Add("close " + method);
        if (method == "hide") { TaskbarVisible = false; return new(false, "hide"); }
        ShellRunning = false;
        return new(true, method);
    }
    public bool Restore()
    {
        Calls.Add("restore-shell");
        if (FailShell) return false;
        return ShellRunning = TaskbarVisible = true;
    }
    public void SetTaskbarVisible(bool visible) => TaskbarVisible = visible;
    public IReadOnlyList<DisplayState> Capture() => ThrowOnDisplay ? throw new InvalidOperationException("driver") : [.. Displays];
    public IReadOnlyList<DisplayMode> Modes(string device) => [];
    public IReadOnlyList<PowerPlan> Plans() => [];
    public bool ActivateLimited(Guid basePlan, int maxProcessorPercent) => false;
    public void RemoveLimited() { }
    public bool Apply(DisplayState state)
    {
        Calls.Add("display " + state.Device);
        Displays[Displays.FindIndex(d => d.Device == state.Device)] = state;
        return true;
    }
    public Guid? ActivePlan => Plan;
    public bool SetActivePlan(Guid plan)
    {
        Calls.Add("power");
        if (FailPower) return false;
        Plan = plan;
        return true;
    }
    public void Perform(PowerAction action) { }
}

public sealed class SafetyTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private readonly string _folder = Directory.CreateTempSubdirectory("gm-safety-").FullName;
    private readonly FakeSystem _system = new();
    private readonly SnapshotStore _store;

    public SafetyTests() => _store = new(Path.Combine(_folder, "sub", "snapshot.json"));
    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private SessionSnapshot Take() => SessionSnapshot.Capture("s1", _system.Services, T0, (_, _) => { });
    private RestoreReport Restore(SessionSnapshot? snapshot) => SystemRestorer.Restore(snapshot, _system, _system, _system, NullLog.Instance);

    private void ChangeEverything()
    {
        _system.ShellRunning = _system.TaskbarVisible = false;
        _system.Displays[0] = new("D1", 1280, 720, 120, true);
        _system.Plan = FakeSystem.Performance;
    }

    [Fact]
    public void Snapshot_round_trips_through_the_file()
    {
        _system.Displays.Add(new("D2", 3840, 2160, 144, null));
        var snapshot = Take();
        _store.Save(snapshot);
        var loaded = _store.Load()!;
        Assert.Equal(snapshot with { Displays = [] }, loaded with { Displays = [] });
        Assert.Equal(snapshot.Displays, loaded.Displays);
        _store.Delete();
        Assert.False(_store.Exists);
        Assert.Null(_store.Load());
    }

    [Fact]
    public void A_damaged_snapshot_still_counts_as_owed_and_brings_the_shell_back()
    {
        _store.Save(Take());
        File.WriteAllText(_store.Path, "{ half a fi");
        ChangeEverything();
        Assert.True(_store.Exists);
        Assert.Null(_store.Load());
        var report = SystemRestorer.RestoreAndClear(_store, _system, _system, _system, NullLog.Instance);
        Assert.True(report.Complete);
        Assert.True(_system.ShellRunning);
        Assert.False(_store.Exists);
    }

    [Fact]
    public void Capture_survives_a_failing_driver()
    {
        _system.ThrowOnDisplay = true;
        var failed = new List<string>();
        var snapshot = SessionSnapshot.Capture("s1", _system.Services, T0, (what, _) => failed.Add(what));
        Assert.Equal(["display"], failed);
        Assert.Empty(snapshot.Displays);
        Assert.Equal(FakeSystem.Balanced, snapshot.PowerPlan);
    }

    [Fact]
    public void Restore_puts_everything_back_and_a_second_run_changes_nothing()
    {
        var snapshot = Take();
        ChangeEverything();
        Assert.True(Restore(snapshot).Complete);
        Assert.Equal((true, true, FakeSystem.Balanced), (_system.ShellRunning, _system.TaskbarVisible, _system.Plan!.Value));
        Assert.Equal(new DisplayState("D1", 1920, 1080, 60, false), _system.Displays[0]);

        _system.Calls.Clear();
        Assert.True(Restore(snapshot).Complete);
        // The shell call is itself a no-op when Explorer runs. Display and power are not touched again.
        Assert.Equal(["restore-shell"], _system.Calls);
    }

    [Fact]
    public void One_failing_step_does_not_stop_the_others()
    {
        var snapshot = Take();
        ChangeEverything();
        _system.ThrowOnDisplay = _system.FailPower = true;
        var report = Restore(snapshot);
        Assert.Equal((true, false, false), (report.Shell, report.Display, report.Power));
        Assert.True(_system.ShellRunning);
    }

    [Fact]
    public void The_snapshot_stays_until_the_shell_is_back()
    {
        _store.Save(Take());
        ChangeEverything();
        _system.FailShell = true;
        Assert.False(SystemRestorer.RestoreAndClear(_store, _system, _system, _system, NullLog.Instance).Shell);
        Assert.True(_store.Exists);
        _system.FailShell = false;
        Assert.True(SystemRestorer.RestoreAndClear(_store, _system, _system, _system, NullLog.Instance).Complete);
        Assert.False(_store.Exists);
    }

    [Fact]
    public void An_unplugged_display_and_a_foreign_shell_are_left_alone()
    {
        _system.ShellRunning = false;
        var snapshot = Take() with { Displays = [new("GONE", 800, 600, 60, null)] };
        Assert.False(snapshot.ShellWasRunning);
        _system.TaskbarVisible = false;
        Assert.True(Restore(snapshot).Complete);
        Assert.Equal((false, true), (_system.ShellRunning, _system.TaskbarVisible));
        Assert.DoesNotContain(_system.Calls, c => c.StartsWith("display"));
    }

    // The Watchdog, driven by a script instead of a pipe.

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = T0;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private (int Code, List<string> Replies, bool Killed) RunWatchdog(IEnumerable<WatchdogRead> script, Func<int, bool>? hostAlive = null, int heartbeatMs = 20_000)
    {
        var clock = new Clock();
        var replies = new List<string>();
        var killed = false;
        var reads = 0;
        var runner = new WatchdogRunner(_store, _system, _system, _system, NullLog.Instance, clock,
            TimeSpan.FromMilliseconds(heartbeatMs), () => hostAlive?.Invoke(reads) ?? true, () => killed = true);
        using var input = script.GetEnumerator();
        var code = runner.Run(wait =>
        {
            reads++;
            if (!input.MoveNext()) return new(WatchdogReadKind.Closed);
            if (input.Current.Kind == WatchdogReadKind.Timeout) clock.Now += wait;
            return input.Current;
        }, replies.Add);
        return (code, replies, killed);
    }

    private static WatchdogRead Line(string text) => new(WatchdogReadKind.Line, text);
    private static IEnumerable<WatchdogRead> Silence(int count) => Enumerable.Repeat(new WatchdogRead(WatchdogReadKind.Timeout), count);

    private void StartSession()
    {
        _store.Save(Take());
        _system.Plan = FakeSystem.Performance;
    }

    [Fact]
    public void A_normal_session_ends_clean()
    {
        StartSession();
        var (code, replies, killed) = RunWatchdog([Line("ping"), Line("close-shell auto"), Line("ping"), Line("restore"), Line("bye")]);
        Assert.Equal(WatchdogRunner.ExitClean, code);
        Assert.Equal(5, replies.Count);
        Assert.Contains("\"closed\":true", replies[1]);
        Assert.Contains("\"shell\":true", replies[3]);
        Assert.Equal((true, FakeSystem.Balanced, false, false), (_system.ShellRunning, _system.Plan!.Value, _store.Exists, killed));
    }

    [Fact]
    public void A_closed_pipe_restores_the_system()
    {
        StartSession();
        var (code, _, killed) = RunWatchdog([Line("close-shell taskkill")]);
        Assert.Equal(WatchdogRunner.ExitRestored, code);
        Assert.Equal((true, FakeSystem.Balanced, false, false), (_system.ShellRunning, _system.Plan!.Value, _store.Exists, killed));
    }

    [Fact]
    public void A_dead_host_restores_the_system_even_with_the_pipe_open()
    {
        StartSession();
        var (code, _, _) = RunWatchdog([Line("close-shell auto"), .. Silence(100)], hostAlive: reads => reads < 5);
        Assert.Equal(WatchdogRunner.ExitRestored, code);
        Assert.True(_system.ShellRunning);
    }

    [Fact]
    public void A_frozen_host_is_ended_after_the_heartbeat_timeout_but_not_before()
    {
        StartSession();
        // 250 ms per silent read: 70 reads stay under 20 seconds, pings reset the clock.
        var (code, _, killed) = RunWatchdog([Line("close-shell auto"), .. Silence(70), Line("ping"), .. Silence(70), Line("restore"), Line("bye")]);
        Assert.Equal((WatchdogRunner.ExitClean, false), (code, killed));

        StartSession();
        (code, _, killed) = RunWatchdog([Line("close-shell auto"), .. Silence(100)]);
        Assert.Equal((WatchdogRunner.ExitRestored, true, true), (code, killed, _system.ShellRunning));
    }

    [Fact]
    public void The_heartbeat_timeout_can_be_turned_off()
    {
        StartSession();
        var (code, _, killed) = RunWatchdog([Line("close-shell auto"), .. Silence(1000), Line("restore"), Line("bye")], heartbeatMs: 0);
        Assert.Equal((WatchdogRunner.ExitClean, false), (code, killed));
    }

    [Fact]
    public void Goodbye_without_a_restore_still_restores()
    {
        StartSession();
        var (code, _, _) = RunWatchdog([Line("close-shell auto"), Line("bye")]);
        Assert.Equal((WatchdogRunner.ExitClean, true, false), (code, _system.ShellRunning, _store.Exists));
    }

    [Theory]
    [InlineData("")]
    [InlineData("format c:")]
    [InlineData("close-shell")]
    [InlineData("close-shell cmd.exe /c calc")]
    [InlineData("close-shell C:\\Windows\\explorer.exe")]
    [InlineData("CLOSE-SHELL auto")]
    public void Anything_but_the_fixed_commands_is_refused_and_changes_nothing(string command)
    {
        var (code, replies, _) = RunWatchdog([Line(command), Line("bye")]);
        Assert.Equal(WatchdogRunner.ExitClean, code);
        Assert.Contains("unknown-command", replies[0]);
        Assert.Empty(_system.Calls);
    }

    [Fact]
    public void A_restore_that_fails_is_reported_and_the_snapshot_kept()
    {
        StartSession();
        _system.FailShell = true;
        var (code, replies, _) = RunWatchdog([Line("close-shell auto"), Line("restore")]);
        Assert.Contains("\"ok\":false", replies[1]);
        Assert.Equal((WatchdogRunner.ExitRestoreIncomplete, true), (code, _store.Exists));
    }

    // The Host's side of the line, against a real runner on another thread.

    private sealed class LoopbackLink : IWatchdogLink
    {
        private readonly BlockingCollection<string?> _toWatchdog = new();
        private readonly BlockingCollection<string> _toHost = new();
        private readonly Task<int> _runner;
        private volatile bool _hostDead, _crashed;

        public LoopbackLink(SnapshotStore store, FakeSystem system) => _runner = Task.Run(() =>
            new WatchdogRunner(store, system, system, system, NullLog.Instance, TimeProvider.System, TimeSpan.Zero, () => !_hostDead, () => { })
                .Run(wait => _crashed ? throw new InvalidOperationException("crashed")
                    : !_toWatchdog.TryTake(out var line, wait) ? new(WatchdogReadKind.Timeout)
                    : line is null ? new(WatchdogReadKind.Closed) : new(WatchdogReadKind.Line, line), _toHost.Add));

        public int ExitCode => ((IAsyncResult)_runner).AsyncWaitHandle.WaitOne(TimeSpan.FromSeconds(10)) && !_runner.IsFaulted ? _runner.Result : -1;
        /// <summary>The Watchdog dies on the spot, without restoring anything.</summary>
        public void Crash()
        {
            _crashed = true;
            ((IAsyncResult)_runner).AsyncWaitHandle.WaitOne(TimeSpan.FromSeconds(10));
        }
        public bool Alive => !_runner.IsCompleted;
        public void Send(string line) => _toWatchdog.Add(line);
        public string? Receive(TimeSpan timeout) => _toHost.TryTake(out var line, timeout) ? line : null;
        public void Kill() => _hostDead = true;
        public void Dispose() => _toWatchdog.Add(null);
    }

    [Fact]
    public void Host_and_watchdog_run_a_whole_session_together()
    {
        LoopbackLink? link = null;
        using var net = new WatchdogSafetyNet(_store, () => link = new(_store, _system), _system.Services, NullLog.Instance);
        Assert.True(net.Arm(Take()));
        Assert.True(net.Armed);
        Assert.Equal(new ShellCloseResult(true, "auto"), net.CloseShell("auto"));
        _system.Plan = FakeSystem.Performance;
        Assert.True(net.Heartbeat());
        Assert.True(net.RestoreShell());
        Assert.True(net.Disarm().Complete);
        Assert.Equal((true, FakeSystem.Balanced, false), (_system.ShellRunning, _system.Plan!.Value, net.Armed));
        Assert.Equal(WatchdogRunner.ExitClean, link!.ExitCode);
    }

    [Fact]
    public void A_host_that_just_lets_go_is_cleaned_up_after()
    {
        LoopbackLink? link = null;
        var net = new WatchdogSafetyNet(_store, () => link = new(_store, _system), _system.Services, NullLog.Instance);
        net.Arm(Take());
        net.CloseShell("auto");
        net.Dispose(); // What a crash looks like from the Watchdog's side.
        Assert.Equal(WatchdogRunner.ExitRestored, link!.ExitCode);
        Assert.Equal((true, false), (_system.ShellRunning, _store.Exists));
    }

    [Fact]
    public void A_watchdog_that_never_answers_is_not_trusted()
    {
        using var net = new WatchdogSafetyNet(_store, () => throw new FileNotFoundException("no watchdog"), _system.Services, NullLog.Instance);
        Assert.False(net.Arm(Take()));
        Assert.False(net.Armed);
        Assert.False(net.Heartbeat());
        Assert.Equal("watchdog-lost", net.CloseShell("auto").Error);
        Assert.True(_system.ShellRunning);
    }

    [Fact]
    public void Without_a_watchdog_the_host_restores_by_itself()
    {
        LoopbackLink? link = null;
        using var net = new WatchdogSafetyNet(_store, () => link = new(_store, _system), _system.Services, NullLog.Instance);
        net.Arm(Take());
        net.CloseShell("auto");
        _system.Plan = FakeSystem.Performance;
        link!.Crash();
        Assert.False(link.Alive);
        Assert.Equal((false, true), (_system.ShellRunning, _store.Exists));
        Assert.False(net.Heartbeat());
        Assert.True(net.Disarm().Complete);
        Assert.Equal((true, FakeSystem.Balanced, false), (_system.ShellRunning, _system.Plan!.Value, _store.Exists));
    }
}
