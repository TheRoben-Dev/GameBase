using System.Diagnostics;
using App.Core;
using App.Core.Platform;
using App.Core.Safety;
using App.Platform.Windows;
using App.Protocol;

namespace App.Tests.Windows;

/// <summary>
/// The real Watchdog and Host programs against the real Explorer. These close the runner's shell, so CI runs them
/// after everything else.
/// </summary>
[Trait("Category", "Shell")]
public sealed class SafetyProcessTests : IDisposable
{
    private readonly string _home = Directory.CreateTempSubdirectory("gm-safety-").FullName;
    private readonly ShellController _shell = new();
    private readonly List<Process> _started = [];
    private readonly AppPaths _paths;
    private readonly SnapshotStore _store;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public SafetyProcessTests()
    {
        _paths = new(_home);
        _store = new(_paths.Snapshot);
    }

    private Process Start(string program, params string[] args)
    {
        var info = new ProcessStartInfo(program)
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        info.Environment[AppInfo.Name.ToUpperInvariant() + "_HOME"] = _home;
        var process = Process.Start(info)!;
        _started.Add(process);
        return process;
    }

    private Process StartStandInHost() => Start(Support.DummyApp("FakeGame"));
    private Process StartWatchdog(Process host) => Start(Support.HostProgram("Watchdog"), "--session", "citest", "--host-pid", host.Id.ToString());

    private static string Ask(Process watchdog, string command)
    {
        watchdog.StandardInput.WriteLine(command);
        watchdog.StandardInput.Flush();
        var answer = watchdog.StandardOutput.ReadLineAsync(Ct).AsTask();
        Assert.True(answer.Wait(TimeSpan.FromSeconds(90)), $"No answer to '{command}'");
        return answer.Result ?? throw new InvalidOperationException($"The Watchdog ended instead of answering '{command}'");
    }

    private void SaveSnapshot() => _store.Save(new()
    {
        SessionId = "citest", TakenAt = DateTimeOffset.UtcNow,
        Displays = new DisplayController().Capture(), PowerPlan = new PowerController().ActivePlan, ShellWasRunning = true,
    });

    private void RequireExplorer()
    {
        var running = _shell.State == ShellState.Running;
        Support.Report($"explorer running before test: {running}; elevated split token: {Elevation.IsElevated()}");
        Assert.SkipUnless(running, "Explorer is not running in the runner's session");
    }

    private bool ShellIs(ShellState state, double seconds = 45) => Support.WaitUntil(() => _shell.State == state, seconds);

    [Fact]
    public void Restore_command_clears_a_leftover_snapshot()
    {
        RequireExplorer();
        SaveSnapshot();
        var restore = Start(Support.HostProgram("Watchdog"), "--restore");
        Assert.True(restore.WaitForExit(60_000));
        Assert.Equal((WatchdogRunner.ExitClean, false, ShellState.Running), (restore.ExitCode, _store.Exists, _shell.State));
    }

    [Theory]
    [InlineData("restart-manager")]
    [InlineData("taskkill")]
    public void A_clean_session_closes_explorer_and_brings_it_back(string method)
    {
        RequireExplorer();
        SaveSnapshot();
        var watchdog = StartWatchdog(StartStandInHost());
        Assert.Contains("\"ok\":true", Ask(watchdog, "ping"));
        var closed = Ask(watchdog, "close-shell " + method);
        Support.Report($"close-shell {method}: {closed}");
        Assert.Contains("\"closed\":true", closed);
        Assert.Equal(ShellState.NotRunning, _shell.State);
        // Explorer should stay closed by itself. Windows restarts it after some ways of ending it, and an Explorer
        // that had only just started has been seen to come back once (Windows CI, 2026-12-31, after a Restart
        // Manager shutdown). A session closes a returned Explorer again, so that is what is asked of it here:
        // one more close must hold. What happened is written down either way.
        Thread.Sleep(4000);
        if (_shell.State != ShellState.NotRunning)
        {
            var again = Ask(watchdog, "close-shell " + method);
            Support.Report($"Explorer CAME BACK by itself within 4 seconds after close-shell {method}; closed again: {again}");
            Assert.Contains("\"closed\":true", again);
            Thread.Sleep(4000);
        }
        else Support.Report($"Explorer stayed closed for 4 seconds after close-shell {method}");
        Assert.Equal(ShellState.NotRunning, _shell.State);

        var restored = Ask(watchdog, "restore");
        Support.Report($"restore after {method}: {restored}");
        Assert.Contains("\"shell\":true", restored);
        Assert.Equal(ShellState.Running, _shell.State);
        Ask(watchdog, "bye");
        Assert.True(watchdog.WaitForExit(15_000));
        Assert.Equal((WatchdogRunner.ExitClean, false), (watchdog.ExitCode, _store.Exists));
    }

    [Fact]
    public void A_killed_host_gets_the_desktop_back()
    {
        RequireExplorer();
        SaveSnapshot();
        var host = StartStandInHost();
        var watchdog = StartWatchdog(host);
        Assert.Contains("\"closed\":true", Ask(watchdog, "close-shell auto"));
        host.Kill();
        Assert.True(watchdog.WaitForExit(60_000));
        Assert.Equal((WatchdogRunner.ExitRestored, false, ShellState.Running), (watchdog.ExitCode, _store.Exists, _shell.State));
    }

    [Fact]
    public void A_closed_pipe_gets_the_desktop_back()
    {
        RequireExplorer();
        SaveSnapshot();
        var watchdog = StartWatchdog(StartStandInHost());
        Assert.Contains("\"closed\":true", Ask(watchdog, "close-shell auto"));
        watchdog.StandardInput.Close();
        Assert.True(watchdog.WaitForExit(60_000));
        Assert.Equal((WatchdogRunner.ExitRestored, false, ShellState.Running), (watchdog.ExitCode, _store.Exists, _shell.State));
    }

    [Fact]
    public void A_frozen_host_is_ended_and_the_desktop_restored()
    {
        RequireExplorer();
        SaveSnapshot();
        File.WriteAllText(_paths.Config, """{ "flags": { "watchdog.heartbeatTimeoutMs": 1500 } }""");
        var host = StartStandInHost();
        var watchdog = StartWatchdog(host);
        Assert.Contains("\"ok\":true", Ask(watchdog, "ping"));
        // No more heartbeats from here on.
        Assert.True(watchdog.WaitForExit(60_000));
        Assert.True(host.WaitForExit(10_000));
        Assert.Equal((WatchdogRunner.ExitRestored, false, ShellState.Running), (watchdog.ExitCode, _store.Exists, _shell.State));
    }

    // The whole chain: the real Host starts the real Watchdog, which closes the real Explorer.

    private async Task<(Process Host, HostClient Client, Func<string, Task> State)> StartSession(params string[] hostArgs)
    {
        var ui = StartStandInHost(); // Any real fullscreen window can stand in for the UI.
        using var guard = new ForegroundGuard();
        var window = Support.WaitFor(() => guard.EnumerateWindows().FirstOrDefault(w => w.Pid == ui.Id && w.IsRealWindow));
        Assert.NotNull(window);

        var pipe = "gm-ci-" + Guid.NewGuid().ToString("N")[..8];
        // Preview versions start in safe mode. The tests of the real thing ask for it by name.
        string[] mode = hostArgs.Contains("--safe-mode") || hostArgs.Contains("--preview-default") ? [] : ["--full"];
        var host = Start(Support.HostProgram("Host"), [.. hostArgs.Where(a => a != "--preview-default"), .. mode, "--no-ui", "--pipe", pipe]);
        var states = new List<SessionChanged>();
        var client = await HostClient.ConnectAsync(pipe, "ci", window.Handle.Value, TimeSpan.FromSeconds(30), Ct,
            m => { if (m is SessionChanged s) lock (states) states.Add(s); });
        Assert.Equal("windows", client.Welcome.Platform);
        return (host, client, async state =>
        {
            for (var i = 0; i < 900; i++)
            {
                lock (states) if (states.LastOrDefault()?.State == state) return;
                await Task.Delay(100, Ct);
            }
            Assert.Fail($"The session never reached '{state}'");
        });
    }

    [Fact]
    public async Task Killing_the_host_in_a_session_restores_the_desktop()
    {
        RequireExplorer();
        var (host, client, state) = await StartSession();
        await using var _ = client;
        await client.SendAsync(new EnterSession(), Ct);
        await state("home");
        Assert.Equal((ShellState.NotRunning, true), (_shell.State, _store.Exists));

        host.Kill();
        Assert.True(ShellIs(ShellState.Running));
        Assert.True(Support.WaitUntil(() => !_store.Exists));
    }

    [Fact]
    public async Task Leaving_a_session_restores_the_desktop_and_ends_the_host()
    {
        RequireExplorer();
        var (host, client, state) = await StartSession();
        await using var _ = client;
        await client.SendAsync(new EnterSession(), Ct);
        await state("home");
        Assert.Equal(ShellState.NotRunning, _shell.State);

        await client.SendAsync(new ExitSession(), Ct);
        await state("desktop");
        Assert.Equal((ShellState.Running, false), (_shell.State, _store.Exists));
        Assert.True(host.WaitForExit(30_000));
        Assert.Equal(0, host.ExitCode);
    }

    [Fact]
    public async Task Safe_mode_never_touches_explorer()
    {
        RequireExplorer();
        var (_, client, state) = await StartSession("--safe-mode");
        await using var _c = client;
        await client.SendAsync(new EnterSession(), Ct);
        await state("home");
        Assert.Equal((ShellState.Running, false), (_shell.State, _store.Exists));
        await client.SendAsync(new ExitSession(), Ct);
        await state("desktop");
        Assert.Equal(ShellState.Running, _shell.State);
    }

    [Fact]
    public async Task A_preview_version_starts_in_safe_mode_unless_asked_for_the_full_session()
    {
        RequireExplorer();
        Assert.True(AppInfo.IsPreview, "This rule is for versions before 1.0. From 1.0 on, remove the test with the rule.");
        var (_, client, state) = await StartSession("--preview-default");
        await using var _c = client;
        await client.SendAsync(new EnterSession(), Ct);
        await state("home");
        Assert.Equal((ShellState.Running, false), (_shell.State, _store.Exists));
        await client.SendAsync(new ExitSession(), Ct);
        await state("desktop");
        Assert.Equal(ShellState.Running, _shell.State);
    }

    // Strict mode: the session on a Windows desktop of its own.

    /// <summary>Tries on this very session what strict mode is made of, and puts the runner's desktop back in any case.</summary>
    private static string RequireDesktopSwitching()
    {
        var home = SessionDesktop.OnScreen();
        Assert.SkipWhen(home is null, "This session may not open the desktop that is on screen");
        var name = SessionDesktop.Prefix + "probe" + Guid.NewGuid().ToString("N")[..6];
        using var desktop = SessionDesktop.Create(name);
        var shown = SessionDesktop.Show(name);
        var seen = SessionDesktop.OnScreen();
        var back = SessionDesktop.ShowHomeIfAway(home);
        Support.Report($"Strict mode, tried by hand: a second desktop was made; Windows showed it: {shown} (on screen then: '{seen}'); the session's own desktop '{home}' came back: {back}");
        Assert.True(back && SessionDesktop.OnScreen() == home, "The runner's own desktop did not come back");
        Assert.SkipUnless(shown && seen == name, "The runner's session would not show a second desktop");
        return home!;
    }

    private void TurnStrictModeOn() => File.WriteAllText(_paths.Config, """{ "flags": { "session.strictDesktop": "on" } }""");

    [Fact]
    public void A_program_started_on_a_session_desktop_has_its_windows_there_and_nowhere_else()
    {
        RequireDesktopSwitching();
        var name = SessionDesktop.Prefix + "ci" + Guid.NewGuid().ToString("N")[..6];
        using var desktop = SessionDesktop.Create(name);
        var (process, pid) = SessionDesktop.Start(name, Support.DummyApp("FakeGame"), ["--lifetime", "60000"], null);
        using (process)
        {
            try
            {
                Assert.True(Support.WaitUntil(() => SessionDesktop.ProgramsWithWindows(name).Contains("FakeGame", StringComparer.OrdinalIgnoreCase), 20),
                    "The program's window never showed up on the session desktop");
                using var guard = new ForegroundGuard();
                Assert.DoesNotContain(guard.EnumerateWindows(), w => w.Pid == pid);
                Assert.True(SessionDesktop.AskWindowsToClose(name) >= 1);
                Assert.NotNull(SessionDesktop.WaitForExit(process, TimeSpan.FromSeconds(20)));
            }
            finally
            {
                try { using var left = Process.GetProcessById(pid); left.Kill(); }
                catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
            }
        }
        Support.Report("Strict mode: a program started on a session desktop had its window there and none on the user's desktop, and closed when its window was asked to");
    }

    [Fact]
    public async Task A_strict_session_is_shown_on_a_desktop_of_its_own_and_leaving_it_shows_the_users_again()
    {
        RequireExplorer();
        var home = RequireDesktopSwitching();
        TurnStrictModeOn();
        var (door, client, state) = await StartSession();
        try
        {
            await using var _ = client;
            Assert.Contains("strict", client.Welcome.Features);
            await client.SendAsync(new EnterSession(), Ct);
            await state("home");
            var shown = SessionDesktop.OnScreen();
            Assert.True(SessionDesktop.IsOurs(shown), $"On screen during the session: '{shown}'");
            // Explorer is never touched in strict mode. It runs on, on the desktop that is not shown.
            Assert.Equal((ShellState.Running, true), (_shell.State, _store.Exists));

            await client.SendAsync(new ExitSession(), Ct);
            await state("desktop");
            Assert.True(Support.WaitUntil(() => SessionDesktop.OnScreen() == home, 30), $"On screen after leaving: '{SessionDesktop.OnScreen()}'");
            Assert.True(door.WaitForExit(150_000), "The copy at the door did not end");
            Assert.Equal((0, false, ShellState.Running), (door.ExitCode, _store.Exists, _shell.State));
            Support.Report($"Strict mode: the real Host ran its session on '{shown}' with Explorer untouched, and leaving showed '{home}' again");
        }
        finally { SessionDesktop.ShowHomeIfAway(home); }
    }

    [Fact]
    public async Task Killing_the_host_of_a_strict_session_shows_the_users_desktop_again_and_closes_what_was_left_there()
    {
        RequireExplorer();
        var home = RequireDesktopSwitching();
        TurnStrictModeOn();
        File.WriteAllText(_paths.ManualGames, System.Text.Json.JsonSerializer.Serialize(new
        {
            games = new[] { new { title = "Dummy Game", program = Support.DummyApp("FakeGame"), arguments = "--lifetime 300000" } },
        }));
        var (door, client, state) = await StartSession();
        try
        {
            await using var _ = client;
            await client.SendAsync(new EnterSession(), Ct);
            await state("home");
            string? gameId = null;
            for (var i = 0; i < 60 && gameId is null; i++)
            {
                gameId = Assert.IsType<LibraryData>(await client.SendAsync(new GetLibrary(), Ct)).Games.FirstOrDefault(g => g.Store == "manual")?.Id;
                if (gameId is null) await Task.Delay(500, Ct);
            }
            Assert.NotNull(gameId);
            Assert.IsType<Ack>(await client.SendAsync(new LaunchGame(gameId), Ct));
            await state("inGame");
            var shown = SessionDesktop.OnScreen();
            Assert.True(SessionDesktop.IsOurs(shown), $"On screen during the game: '{shown}'");
            Assert.Contains("FakeGame", SessionDesktop.ProgramsWithWindows(shown!), StringComparer.OrdinalIgnoreCase);

            // The Host of the session is the copy that is not the one this test started.
            var inner = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Support.HostProgram("Host"))).Single(p => p.Id != door.Id);
            inner.Kill();
            Assert.True(Support.WaitUntil(() => SessionDesktop.OnScreen() == home, 60), $"On screen after the Host was killed: '{SessionDesktop.OnScreen()}'");
            Assert.True(door.WaitForExit(200_000), "The copy at the door did not end");
            Assert.False(_store.Exists);
            // The game was left on a desktop nobody can see any more. It was asked to close, and did.
            Assert.DoesNotContain(Process.GetProcessesByName("FakeGame"), p => _started.All(s => s.Id != p.Id));
            Support.Report($"Strict mode: with the Host killed during a game, the Watchdog showed '{home}' again and the copy at the door closed the game that was left on '{shown}'");
        }
        finally { SessionDesktop.ShowHomeIfAway(home); }
    }

    [Fact]
    public void The_taskbar_can_be_hidden_and_shown()
    {
        RequireExplorer();
        _shell.SetTaskbarVisible(false);
        Assert.True(Support.WaitUntil(() => _shell.TaskbarVisible == false, 5));
        _shell.SetTaskbarVisible(true);
        Assert.True(Support.WaitUntil(() => _shell.TaskbarVisible == true, 5));
    }

    private (int Code, string Output) RunHost(params string[] args)
    {
        var host = Start(Support.HostProgram("Host"), args);
        var output = host.StandardOutput.ReadToEndAsync(Ct);
        Assert.True(host.WaitForExit(120_000));
        return (host.ExitCode, output.Result);
    }

    [Fact]
    public void The_next_start_restores_what_a_crashed_session_left_behind()
    {
        RequireExplorer();
        SaveSnapshot();
        _shell.SetTaskbarVisible(false);
        // Any start of the Host does it. The self-test is one that ends by itself.
        var (code, output) = RunHost("--self-test");
        Support.Report(output);
        Assert.Equal(0, code);
        Assert.False(_store.Exists);
        Assert.True(_shell.TaskbarVisible);
    }

    [Fact]
    public void Self_test_closes_and_restores_explorer_when_asked()
    {
        RequireExplorer();
        var (code, output) = RunHost("--self-test", "--with-explorer");
        Support.Report(output);
        Assert.Equal(0, code);
        Assert.Contains("[pass   ] Explorer closes and comes back", output);
        Assert.DoesNotContain("[fail", output);
        Assert.Equal(ShellState.Running, _shell.State);
    }

    [Fact]
    public void The_restore_command_of_the_host_reports_what_it_did()
    {
        RequireExplorer();
        SaveSnapshot();
        var (code, output) = RunHost("--restore");
        Assert.Equal(0, code);
        Assert.Contains("Desktop: ok", output);
        Assert.False(_store.Exists);
    }

    [Fact]
    public async Task A_second_host_refuses_to_start()
    {
        var (_, client, _) = await StartSession("--safe-mode");
        await using var _c = client;
        var second = Start(Support.HostProgram("Host"), "--safe-mode", "--pipe", "gm-ci-second");
        Assert.True(second.WaitForExit(30_000));
        Assert.Equal(3, second.ExitCode);
    }

    public void Dispose()
    {
        foreach (var process in _started)
            using (process)
            {
                try { if (!process.HasExited) { process.Kill(); process.WaitForExit(5000); } }
                catch (InvalidOperationException) { }
            }
        // Whatever a failed test left behind, the runner gets its shell back.
        if (_store.Exists || _shell.State != ShellState.Running) _shell.Restore();
        _shell.Dispose();
        try
        {
            // CI uploads these when a test fails.
            if (Environment.GetEnvironmentVariable("CI_LOGS") is { Length: > 0 } keep && Directory.Exists(_paths.Logs))
                Directory.Move(_paths.Logs, Path.Combine(Directory.CreateDirectory(keep).FullName, Path.GetFileName(_home)));
            Directory.Delete(_home, recursive: true);
        }
        catch (IOException) { }
    }
}
