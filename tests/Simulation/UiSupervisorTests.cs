using App.Core.Diagnostics;
using App.Core.Session;
using App.Host;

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
