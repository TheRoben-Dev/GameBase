using App.Core.Config;
using App.Core.Games;
using App.Core.Platform;
using App.Core.Stores;
using App.Platform.Windows;

namespace App.Tests.Windows;

public sealed class ProcessTrackerTests : IDisposable
{
    private readonly ProcessTracker _tracker = new();
    private readonly List<string> _jobs = [];

    private (ProcessKey Root, string Job) Start(string app, params string[] args)
    {
        var started = _tracker.StartTracked(new(Support.DummyApp(app), args));
        Assert.NotEqual("", started.JobId);
        _jobs.Add(started.JobId);
        return started;
    }

    private ProcessInfo[] In(string job) => [.. _tracker.Snapshot().Where(p => p.JobId == job)];

    [Fact]
    public void Snapshot_describes_this_process()
    {
        var own = _tracker.Snapshot().Single(p => p.Pid == Environment.ProcessId);
        Assert.Equal(Environment.ProcessPath, own.Path, ignoreCase: true);
        Assert.NotEqual(0, own.Key.StartedTicks);
        Assert.NotEqual(0, own.ParentPid);
    }

    [Fact]
    public void Job_follows_the_game_after_its_launcher_exits()
    {
        var (root, job) = Start("FakeLauncher", Support.DummyApp("FakeGame"), "--lifetime", "30000");
        var game = Support.WaitFor(() => In(job).FirstOrDefault(p => p.Name == "FakeGame"));
        Assert.NotNull(game);
        Assert.True(Support.WaitUntil(() => _tracker.Snapshot().All(p => p.Key != root)));
        var matcher = new GameProcessMatcher(new()
        {
            Game = new Game { Store = "t", StoreGameId = "1", Title = "T" }, Root = root, JobId = job,
        });
        Assert.Equal(game.Key, Assert.Single(matcher.Match(_tracker.Snapshot())).Key);
    }

    [Fact]
    public void A_self_restarting_game_is_not_declared_closed()
    {
        var (root, job) = Start("FakeGame", "--lifetime", "2500", "--restart");
        var matcher = new GameProcessMatcher(new()
        {
            Game = new Game { Store = "t", StoreGameId = "1", Title = "T" }, Root = root, JobId = job,
        });
        var lifetime = new GameLifetime(new FeatureFlags(), DateTimeOffset.UtcNow);
        var restarted = Support.WaitUntil(() =>
        {
            var members = matcher.Match(_tracker.Snapshot());
            Assert.NotEqual(GamePhase.Exited, lifetime.Observe(new(members.Count > 0, true, null), DateTimeOffset.UtcNow));
            return members.Any(p => p.Key != root);
        });
        Assert.True(restarted);
    }

    [Fact]
    public void Arguments_survive_quoting()
    {
        // FakeLauncher passes its arguments on, so a path with spaces has to survive two processes.
        var folder = Directory.CreateTempSubdirectory("gm test ").FullName;
        var output = Path.Combine(folder, "out file.txt");
        var cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        _jobs.Add(_tracker.StartTracked(new(cmd, ["/c", "echo", "ok>", output])).JobId);
        Assert.True(Support.WaitUntil(() => File.Exists(output)));
    }

    [Fact]
    public void Request_close_ends_a_game_politely()
    {
        var (_, job) = Start("FakeGame");
        using var guard = new ForegroundGuard();
        var pids = Support.WaitFor(() => In(job) is { Length: > 0 } p && guard.EnumerateWindows().Any(w => w.Pid == p[0].Pid) ? p : null);
        Assert.NotNull(pids);
        _tracker.RequestClose([.. pids.Select(p => p.Key)]);
        Assert.True(Support.WaitUntil(() => In(job).Length == 0));
    }

    [Fact]
    public void Terminate_ignores_a_reused_pid()
    {
        var (root, job) = Start("FakeGame");
        _tracker.Terminate([root with { StartedTicks = root.StartedTicks - 1 }]);
        Thread.Sleep(300);
        Assert.NotEmpty(In(job));
        _tracker.Terminate([root]);
        Assert.True(Support.WaitUntil(() => In(job).Length == 0));
    }

    [Fact]
    public void A_crashing_app_disappears()
    {
        var (_, job) = Start("CrashingApp", "--after", "300");
        Assert.True(Support.WaitUntil(() => In(job).Length == 0));
    }

    public void Dispose()
    {
        _tracker.Terminate([.. _tracker.Snapshot().Where(p => p.JobId is not null).Select(p => p.Key)]);
        _tracker.Dispose();
    }
}
