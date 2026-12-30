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
        // Explorer must stay closed by itself. Windows restarts it after some ways of ending it.
        Thread.Sleep(4000);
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
