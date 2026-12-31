using App.Core.Diagnostics;
using App.Core.Session;
using App.Host;
using App.Platform.Sim;

namespace App.Tests.Simulation;

/// <summary>The supervisor with real programs: ones that end at once, one that never ends, and one that is not there.</summary>
public class UiSupervisorTests
{
    // Programs every system has. One ends at once with code 3, the other waits for half a minute. Both must put up
    // with the "--" and the arguments the supervisor adds, so on Windows those land behind a "rem".
    private static readonly UiCommand EndsAtOnce = OperatingSystem.IsWindows()
        ? new("cmd.exe", ["/c", "exit", "3", "&", "rem", "--"]) : new("/bin/sh", ["-c", "exit 3", "--"]);
    private static readonly UiCommand KeepsRunning = OperatingSystem.IsWindows()
        ? new("cmd.exe", ["/c", "ping", "-n", "30", "127.0.0.1", ">nul", "&", "rem", "--"]) : new("/bin/sh", ["-c", "sleep 30", "--"]);

    private static UiRestartPolicy Quick(int limit) =>
        new(TimeProvider.System, limit, firstDelay: TimeSpan.FromMilliseconds(20), longestDelay: TimeSpan.FromMilliseconds(40));

    [Fact]
    public async Task A_ui_that_keeps_ending_is_restarted_a_few_times_and_then_given_up()
    {
        var supervisor = new UiSupervisor(EndsAtOnce, [], Quick(4), NullLog.Instance, TimeProvider.System);
        var codes = new List<int>();
        var end = await supervisor.RunAsync(code => { codes.Add(code); return true; }, TestContext.Current.CancellationToken);
        Assert.Equal(UiEnd.GaveUp, end);
        Assert.Equal(4, supervisor.Starts);
        Assert.All(codes, code => Assert.Equal(3, code));
    }

    [Fact]
    public async Task A_ui_that_ends_when_it_is_no_longer_needed_is_left_alone()
    {
        var supervisor = new UiSupervisor(EndsAtOnce, [], Quick(4), NullLog.Instance, TimeProvider.System);
        Assert.Equal(UiEnd.Done, await supervisor.RunAsync(_ => false, TestContext.Current.CancellationToken));
        Assert.Equal(1, supervisor.Starts);
        // It is left alone, but how it ended is kept: the Host's own exit code says when that was no clean end.
        Assert.Equal(3, supervisor.LastCode);
    }

    [Fact]
    public async Task It_stops_restarting_when_the_session_ended_while_it_waited()
    {
        var supervisor = new UiSupervisor(EndsAtOnce, [], Quick(10), NullLog.Instance, TimeProvider.System);
        var asked = 0;
        // Needed at the first end, and no longer after the wait.
        Assert.Equal(UiEnd.Done, await supervisor.RunAsync(_ => ++asked < 2, TestContext.Current.CancellationToken));
        Assert.Equal(1, supervisor.Starts);
    }

    [Fact]
    public async Task A_program_that_is_not_there_counts_as_ending_and_is_given_up_too()
    {
        var missing = new UiCommand(Path.Combine(Path.GetTempPath(), "no-such-program-" + Guid.NewGuid().ToString("N")), []);
        var supervisor = new UiSupervisor(missing, [], Quick(3), NullLog.Instance, TimeProvider.System);
        Assert.Equal(UiEnd.GaveUp, await supervisor.RunAsync(_ => true, TestContext.Current.CancellationToken));
        Assert.Equal(0, supervisor.Starts);
    }

    [Fact]
    public async Task When_the_host_stops_a_ui_that_does_not_close_by_itself_is_closed()
    {
        var supervisor = new UiSupervisor(KeepsRunning, [], Quick(3), NullLog.Instance, TimeProvider.System);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var run = supervisor.RunAsync(_ => true, stop.Token);
        await Task.Delay(300, TestContext.Current.CancellationToken);
        Assert.False(run.IsCompleted);
        var started = DateTime.UtcNow;
        stop.Cancel();
        Assert.Equal(UiEnd.Done, await run);
        // Three seconds of patience, then by force. Far less than the half minute the program wanted.
        Assert.InRange((DateTime.UtcNow - started).TotalSeconds, 0, 10);
        Assert.Equal(1, supervisor.Starts);
    }

    [Fact]
    public void The_installed_ui_is_found_in_its_folder_next_to_the_host_and_nowhere_means_none()
    {
        var folder = Directory.CreateTempSubdirectory("ui-find").FullName;
        try
        {
            Assert.Null(UiCommand.Installed(folder, "Product"));
            var name = OperatingSystem.IsWindows() ? "Product.Ui.exe" : OperatingSystem.IsMacOS() ? Path.Combine("Product.Ui.app", "Contents", "MacOS", "Product.Ui") : "Product.Ui.x86_64";
            var program = Path.Combine(folder, "ui", name);
            Directory.CreateDirectory(Path.GetDirectoryName(program)!);
            File.WriteAllText(program, "");
            Assert.Equal(program, UiCommand.Installed(folder, "Product")?.Program);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }
}

/// <summary>
/// When the Host takes a session to be over. Versions 0.2.0 to 0.3.0 took the first change after its beginning for
/// the end, so a real session ended a second after a game was started.
/// </summary>
public class SessionLifetimeTests
{
    [Fact]
    public void A_session_is_over_when_the_desktop_is_back_and_not_before()
    {
        using var rig = new SimRig(enter: false);
        var (began, over) = (0, 0);
        var lifetime = new SessionLifetime(() => began++, () => over++);
        rig.Engine.Changed += view => lifetime.Observe(view.State);
        Assert.False(lifetime.Entered);

        rig.Engine.Enter();
        rig.Run(100);
        Assert.Equal((true, 1, 0), (lifetime.Entered, began, over));

        // A game starts, shows a launcher, runs, gets the menu over it, and ends. All of it is the session going on.
        rig.Launch(SimScenarios.Handoff);
        rig.Run(20_000);
        Assert.Equal(SessionState.InGame, rig.View.State);
        rig.Engine.OpenUi();
        rig.Run(500);
        rig.Engine.ReturnToGame();
        rig.Run(500);
        rig.Engine.CloseGame(force: true);
        rig.Run(10_000);
        Assert.Equal(SessionState.Home, rig.View.State);
        Assert.True(rig.History.Count > 4, "The session should have gone through several states.");
        Assert.Equal((1, 0), (began, over));

        rig.Engine.Exit("test");
        rig.Run(100);
        Assert.Equal(SessionState.Desktop, rig.View.State);
        Assert.Equal(1, began);
        Assert.True(over >= 1);
    }

    [Fact]
    public void A_host_that_never_entered_a_session_has_none_to_end()
    {
        var over = 0;
        var lifetime = new SessionLifetime(() => { }, () => over++);
        lifetime.Observe(SessionState.Desktop);
        lifetime.Observe(SessionState.Desktop);
        Assert.Equal((false, 0), (lifetime.Entered, over));
    }
}
