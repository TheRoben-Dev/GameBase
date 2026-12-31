using System.Diagnostics;
using System.Text.Json;
using App.Core;
using App.Platform.Windows;
using App.Protocol;

namespace App.Tests.Windows;

/// <summary>
/// The real Host as a program, in safe mode, through what a session is for: a game starts, runs and ends, and the
/// session goes on. Versions 0.2.0 to 0.4.0 ended the session a second after a game was started, and no test here
/// ever started one through the Host.
/// </summary>
public sealed class HostSessionTests : IDisposable
{
    private readonly string _home = Directory.CreateTempSubdirectory("gm-hostsession-").FullName;
    private readonly List<Process> _started = [];
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Process Start(string program, params string[] args)
    {
        var info = new ProcessStartInfo(program) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        info.Environment[AppInfo.Name.ToUpperInvariant() + "_HOME"] = _home;
        var process = Process.Start(info)!;
        _started.Add(process);
        return process;
    }

    [Fact]
    public async Task A_session_goes_on_while_a_game_starts_runs_and_ends()
    {
        using var guard = new ForegroundGuard();
        Support.RequireInteractiveDesktop(guard);
        // The user's own list holds one program: the dummy game, told to close itself after eight seconds. It runs
        // from a folder of its own, because everything in a game's folder counts as the game, and the window that
        // stands in for the UI below is the same dummy.
        var standIn = Support.DummyApp("FakeGame");
        var gameFolder = Directory.CreateDirectory(Path.Combine(_home, "Dummy Game")).FullName;
        foreach (var file in Directory.GetFiles(Path.GetDirectoryName(standIn)!)) File.Copy(file, Path.Combine(gameFolder, Path.GetFileName(file)));
        var game = Path.Combine(gameFolder, Path.GetFileName(standIn));
        File.WriteAllText(new AppPaths(_home).ManualGames, JsonSerializer.Serialize(new
        {
            games = new[] { new { title = "Dummy Game", program = game, arguments = "--lifetime 8000" } },
        }));

        var ui = Start(standIn, "--lifetime", "600000"); // Any real fullscreen window can stand in for the UI.
        var window = Support.WaitFor(() => guard.EnumerateWindows().FirstOrDefault(w => w.Pid == ui.Id && w.IsRealWindow));
        Assert.NotNull(window);

        var pipe = "gm-ci-" + Guid.NewGuid().ToString("N")[..8];
        var host = Start(Support.HostProgram("Host"), "--safe-mode", "--no-ui", "--pipe", pipe);
        var states = new List<string>();
        await using var client = await HostClient.ConnectAsync(pipe, "ci", window.Handle.Value, TimeSpan.FromSeconds(30), Ct, message =>
        {
            if (message is SessionChanged changed) lock (states) states.Add(changed.State);
        });
        async Task Reach(string state, int from = 0)
        {
            for (var i = 0; i < 600; i++)
            {
                lock (states) if (states.Skip(from).Contains(state)) return;
                Assert.False(host.HasExited, $"The Host ended with code {(host.HasExited ? host.ExitCode : 0)} while the session was waiting for '{state}'. States so far: {Seen()}");
                await Task.Delay(100, Ct);
            }
            Assert.Fail($"The session never reached '{state}'. States so far: {Seen()}");
        }
        string Seen() { lock (states) return string.Join(", ", states); }
        int Count() { lock (states) return states.Count; }

        await client.SendAsync(new EnterSession(), Ct);
        await Reach("home");
        // The Host reads its stores in the background, so the first answers may come before the list was read.
        string? gameId = null;
        LibraryData? library = null;
        for (var i = 0; i < 60 && gameId is null; i++)
        {
            library = Assert.IsType<LibraryData>(await client.SendAsync(new GetLibrary(), Ct));
            gameId = library.Games.FirstOrDefault(g => g.Store == "manual")?.Id;
            if (gameId is null) await Task.Delay(500, Ct);
        }
        Assert.True(gameId is not null, "The program on the user's own list never showed up in the library. It had "
            + $"{library?.Games.Count} games ({string.Join(", ", library?.Games.Select(g => g.Id) ?? [])}); stores: {string.Join(", ", library?.Stores?.Select(s => s.Id) ?? [])}");

        var before = Count();
        Assert.IsType<Ack>(await client.SendAsync(new LaunchGame(gameId!), Ct));
        await Reach("inGame", before);
        // The mistake ended the Host one second after the first change of state. Three seconds in, it must be there.
        // What the Host costs while a game has the screen: its focus poll, process tracking and controller polling.
        host.Refresh();
        var (cpuBefore, clock) = (host.TotalProcessorTime, System.Diagnostics.Stopwatch.StartNew());
        Assert.False(host.WaitForExit(3_000), "The Host ended while the game was running.");
        host.Refresh();
        var used = (host.TotalProcessorTime - cpuBefore).TotalMilliseconds;
        var share = used / clock.ElapsedMilliseconds * 100;
        Support.Report(FormattableString.Invariant($"Host while a game runs: {used:0} ms of processor time in {clock.ElapsedMilliseconds} ms, {share:0.0} % of one core (focus poll, process tracking and controller polling included)"));
        // A wide limit: it is there to catch a loop that never sleeps, not to describe a gaming PC.
        Assert.True(share < 25, $"The Host used {share:0.0} % of one core while a game ran");
        var running = Count();
        await Reach("home", running);
        Assert.False(host.WaitForExit(2_000), "The Host ended when the game did.");

        await client.SendAsync(new ExitSession(), Ct);
        await Reach("desktop", running);
        Assert.True(host.WaitForExit(30_000));
        Assert.Equal(0, host.ExitCode);
        Support.Report($"Host as a program: a session in safe mode went through a whole game ({Seen()}) and ended only when it was left");
    }

    /// <summary>
    /// What a PC showed with version 1.0.0: the home screen was there and took no key. Nothing in the Host looked
    /// at who had the keyboard while no game ran. Here a window beyond every screen takes it, again and again.
    /// </summary>
    [Fact]
    public async Task At_the_home_screen_a_window_out_of_sight_does_not_leave_the_ui_deaf()
    {
        using var guard = new ForegroundGuard();
        Support.RequireInteractiveDesktop(guard);
        var ui = Start(Support.DummyApp("FakeGame"), "--lifetime", "600000");
        var window = Support.WaitFor(() => guard.EnumerateWindows().FirstOrDefault(w => w.Pid == ui.Id && w.IsRealWindow));
        Assert.NotNull(window);

        var pipe = "gm-ci-" + Guid.NewGuid().ToString("N")[..8];
        var host = Start(Support.HostProgram("Host"), "--safe-mode", "--no-ui", "--pipe", pipe);
        var changes = new List<SessionChanged>();
        await using var client = await HostClient.ConnectAsync(pipe, "ci", window.Handle.Value, TimeSpan.FromSeconds(30), Ct, message =>
        {
            if (message is SessionChanged changed) lock (changes) changes.Add(changed);
        });
        bool Seen(Func<SessionChanged, bool> what) { lock (changes) return changes.Any(what); }
        await client.SendAsync(new EnterSession(), Ct);
        Assert.True(Support.WaitUntil(() => Seen(c => c.State == "home"), 60), "The session never reached the home screen");
        var methods = new App.Core.Config.FeatureFlags().GetList(App.Core.Config.FeatureFlags.TakeMethods);
        // Where the session begins with another program's window in front that anyone can see, it stays there:
        // that is not what this test is about.
        if (guard.Foreground != window.Handle) guard.TakeFocus(window.Handle, methods);
        Assert.True(Support.WaitUntil(() => guard.Foreground == window.Handle, 10), "The UI's window did not have the keyboard before the test began");

        var thief = Start(Support.DummyApp("FocusThief"), "--steals", "3", "--out-of-sight");
        var away = Support.WaitFor(() => guard.EnumerateWindows().FirstOrDefault(w => w.Pid == thief.Id && w.IsRealWindow));
        Assert.NotNull(away);
        Assert.False(away.CanBeSeen);
        var took = guard.Foreground == away.Handle || guard.TakeFocus(away.Handle, methods).Success;
        Assert.SkipUnless(took, "The window out of sight could not be given the keyboard on this PC");

        // One of two things must hold within a few seconds, and stay: the UI's window has the keyboard again, or
        // the UI was told that it is alone on the screen and listens to the controller regardless.
        var clock = Stopwatch.StartNew();
        var back = Support.WaitUntil(() => guard.Foreground == window.Handle, 12);
        var told = Seen(c => c.Notices.Contains("ui-alone"));
        Support.Report($"Home screen, a window out of sight took the keyboard: {(back ? $"the UI had it back after {clock.ElapsedMilliseconds} ms" : "the UI did not get it back")}; the UI was told to listen regardless: {(told ? "yes" : "no")}");
        Assert.True(back || told, "The keyboard stayed with a window nobody can see, and the UI was told nothing");
        if (back)
        {
            // The window takes it up to three more times. It must end with the UI.
            await Task.Delay(4_000, Ct);
            Assert.True(Support.WaitUntil(() => guard.Foreground == window.Handle, 20), "The keyboard did not stay with the UI");
        }
        bool pointer;
        lock (changes) pointer = changes[^1].Notices.Contains("pointer");
        Assert.False(pointer, "The controller was made a mouse for a window nobody can see");
        // The window is still there. Nothing is hidden or closed.
        Assert.False(thief.HasExited);

        await client.SendAsync(new ExitSession(), Ct);
        Assert.True(Support.WaitUntil(() => Seen(c => c.State == "exiting"), 10), "Leaving was not announced");
        Assert.True(host.WaitForExit(30_000));
        Assert.Equal(0, host.ExitCode);
    }

    public void Dispose()
    {
        foreach (var process in _started)
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            process.Dispose();
        }
        try { Directory.Delete(_home, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
