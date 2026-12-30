using App.Core.Games;
using App.Core.Platform;
using App.Core.Stores;

namespace App.Tests.Unit;

public class GameProcessMatcherTests
{
    private static readonly Game Game = new() { Store = "t", StoreGameId = "1", Title = "T", InstallDir = @"C:\Games\Foo" };

    private static ProcessInfo P(int pid, int parent, string name, string? path = null, long started = 0, string? job = null) =>
        new(new(pid, started == 0 ? pid : started), parent, name, path, job);

    private static int[] Match(GameProcessMatcher m, params ProcessInfo[] all) => [.. m.Match(all).Select(p => p.Pid).Order()];

    [Fact]
    public void Matches_install_folder_without_matching_similar_names()
    {
        var m = new GameProcessMatcher(new() { Game = Game });
        Assert.Equal([1], Match(m, P(1, 0, "foo", @"c:\games\foo\bin\foo.exe"), P(2, 0, "other", @"C:\Games\Foobar\other.exe")));
    }

    [Fact]
    public void Follows_a_child_after_its_launcher_exits()
    {
        var root = P(10, 0, "launcher", @"C:\Launcher\l.exe");
        var m = new GameProcessMatcher(new() { Game = Game with { InstallDir = null }, Root = root.Key });
        var game = P(11, 10, "game", @"D:\Elsewhere\g.exe");
        Assert.Equal([10, 11], Match(m, root, game));
        Assert.Equal([11], Match(m, game));
        Assert.Equal([11, 12], Match(m, game, P(12, 11, "child")));
    }

    [Fact]
    public void A_reused_parent_pid_does_not_adopt_older_processes()
    {
        var root = P(10, 0, "launcher", started: 500);
        var m = new GameProcessMatcher(new() { Game = Game, Root = root.Key });
        Assert.Equal([10], Match(m, root, P(11, 10, "unrelated", started: 100)));
    }

    [Fact]
    public void A_reused_pid_is_not_a_known_member()
    {
        var root = P(10, 0, "launcher", started: 500);
        var m = new GameProcessMatcher(new() { Game = Game, Root = root.Key });
        Match(m, root);
        Assert.Empty(Match(m, P(10, 0, "stranger", started: 900)));
    }

    [Fact]
    public void Job_members_count_and_helpers_do_not()
    {
        var m = new GameProcessMatcher(new() { Game = Game, JobId = "j" });
        Assert.Equal([1], Match(m, P(1, 0, "game", job: "j"), P(2, 1, "UnityCrashHandler64", job: "j")));
    }
}
