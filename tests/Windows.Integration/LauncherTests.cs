using System.Diagnostics;
using System.Runtime.InteropServices;
using App.Core.Config;
using App.Core.Diagnostics;
using App.Core.Focus;
using App.Core.Input;
using App.Core.Platform;
using App.Core.Safety;
using App.Core.Session;
using App.Core.Stores;
using App.Platform.Windows;

namespace App.Tests.Windows;

/// <summary>
/// A launcher that waits for a click, on real Windows: the controller's pointer output reaches its button, and a
/// whole session with the real engine brings the launcher forward, gets the click and ends in the game.
/// </summary>
public sealed class LauncherTests : IDisposable
{
    private const int Enter = 0x0D;

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Point { public int X, Y; }

    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Rect rect);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);

    private readonly ForegroundGuard _windows = new();
    private readonly InputGuard _input = new();
    private readonly List<Process> _started = [];
    private readonly DateTime _begun = DateTime.Now;
    private readonly string[] _methods = new FeatureFlags().GetList(FeatureFlags.TakeMethods);

    private Process Start(string app, params string[] args)
    {
        var process = Process.Start(new ProcessStartInfo(Support.DummyApp(app), args) { UseShellExecute = false })!;
        _started.Add(process);
        return process;
    }

    private WindowInfo WindowOf(Process process)
    {
        var window = Support.WaitFor(() => _windows.EnumerateWindows().FirstOrDefault(w => w.Pid == process.Id && w.IsRealWindow));
        Assert.NotNull(window);
        return window;
    }

    private WindowInfo WaitingLauncher(params string[] options)
    {
        Support.RequireInteractiveDesktop(_windows);
        return WindowOf(Start("FakeLauncher", ["--wait-click", .. options, Support.DummyApp("FakeGame"), "--lifetime", "20000"]));
    }

    /// <summary>The game that the launcher starts once its button was pressed.</summary>
    private WindowInfo? StartedGame(double seconds = 10) => Support.WaitFor(() => _windows.EnumerateWindows()
        .FirstOrDefault(w => w is { ProcessName: "FakeGame", IsRealWindow: true } && _started.All(p => p.Id != w.Pid)), seconds);

    private static (int X, int Y) Center(WindowInfo window)
    {
        Assert.True(GetWindowRect((nint)window.Handle.Value, out var rect));
        return ((rect.Left + rect.Right) / 2, (rect.Top + rect.Bottom) / 2 + 10);
    }

    private void Click()
    {
        _input.Send(new(0, 0, 0, MouseButtons.Left, MouseButtons.None, []));
        Thread.Sleep(60);
        _input.Send(new(0, 0, 0, MouseButtons.None, MouseButtons.Left, []));
    }

    [Fact]
    public void Pointer_output_moves_by_exact_pixels_and_its_click_presses_the_button()
    {
        var launcher = WaitingLauncher();
        _windows.TakeFocus(launcher.Handle, _methods);
        var (x, y) = Center(launcher);
        Assert.True(SetCursorPos(x - 40, y - 25));
        _input.Send(new(40, 25, 0, MouseButtons.None, MouseButtons.None, []));
        Assert.True(GetCursorPos(out var at));
        Assert.Equal((x, y), (at.X, at.Y));
        Assert.Null(StartedGame(0.5));
        Click();
        var game = StartedGame();
        Support.Report($"Controller pointer output: moved the pointer by exact pixels, click on the launcher's button {(game is null ? "did NOT start" : "started")} the game");
        Assert.NotNull(game);
    }

    [Fact]
    public void Pointer_output_as_sent_mouse_movement_moves_the_pointer_too()
    {
        Support.RequireInteractiveDesktop(_windows);
        _input.Start(new(false, PadButtons.Back | PadButtons.Start, TimeSpan.FromMilliseconds(600), TimeSpan.FromSeconds(3), null, PointerMove: "relative"));
        Assert.True(SetCursorPos(300, 300));
        _input.Send(new(30, 20, 0, MouseButtons.None, MouseButtons.None, []));
        Point at = default;
        Assert.True(Support.WaitUntil(() => GetCursorPos(out at) && at.X != 300, 3));
        Support.Report($"Controller pointer output as sent movement: asked for 30 by 20 pixels, Windows moved {at.X - 300} by {at.Y - 300}");
        // How far is up to the user's mouse settings. The direction is not.
        Assert.True(at.X > 300 && at.Y > 300);
    }

    [Fact]
    public void The_enter_key_from_the_controller_presses_the_default_button()
    {
        var launcher = WaitingLauncher();
        Assert.SkipUnless(_windows.TakeFocus(launcher.Handle, _methods).Success, "Windows did not let the launcher come to the front");
        Thread.Sleep(200);
        _input.Send(new(0, 0, 0, MouseButtons.None, MouseButtons.None, [Enter]));
        Assert.NotNull(StartedGame());
    }

    /// <summary>
    /// What the user writes on the on-screen keyboard reaches another program's text box as it was written,
    /// whatever the keyboard layout: letters, signs that need Shift or AltGr, and letters no key carries.
    /// </summary>
    [Fact]
    public void Typed_text_arrives_in_a_launchers_text_box_as_it_was_written()
    {
        Support.RequireInteractiveDesktop(_windows);
        var file = Path.Combine(Path.GetTempPath(), $"gm-typed-{Guid.NewGuid():N}.txt");
        const string text = "Player.One@example.com Pa$$w0rd! {~|\\} äöü ñ €";
        try
        {
            var launcher = WindowOf(Start("FakeLauncher", "--ask-name", file, Support.DummyApp("FakeGame"), "--lifetime", "20000"));
            Assert.SkipUnless(_windows.TakeFocus(launcher.Handle, _methods).Success, "Windows did not let the launcher come to the front");
            Thread.Sleep(300);
            var taken = _input.Type(text);
            Thread.Sleep(300);
            _input.Send(new(0, 0, 0, MouseButtons.None, MouseButtons.None, [Enter]));
            var arrived = Support.WaitFor(() => File.Exists(file) ? File.ReadAllText(file) : null, 10);
            Support.Report($"Typing into another program's text box: Windows took all {text.Length} characters: {taken}; arrived {(arrived == text ? "exactly as written" : $"as '{arrived}'")}");
            Assert.True(taken);
            Assert.Equal(text, arrived);
            Assert.NotNull(StartedGame());
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void Pointer_mode_without_a_controller_runs_and_moves_nothing()
    {
        Support.RequireInteractiveDesktop(_windows);
        _input.Start(new(false, PadButtons.Back | PadButtons.Start, TimeSpan.FromMilliseconds(600), TimeSpan.FromSeconds(3), null, PadButtons.Back | PadButtons.RightThumb));
        Assert.True(SetCursorPos(420, 420));
        _input.PointerMode = true;
        Assert.True(Support.WaitUntil(() => _input.Active.Contains("pointer-cursor"), 3));
        Thread.Sleep(400);
        Assert.True(GetCursorPos(out var at));
        Assert.Equal((420, 420), (at.X, at.Y));
        _input.PointerMode = false;
        Assert.DoesNotContain("pointer-cursor", _input.Active);
        Assert.False(_input.PointerMode);
    }

    /// <summary>
    /// The whole path with the real session engine and real windows, in safe mode: a launch whose launcher was
    /// already running and now waits for a click. The engine has to bring it forward by itself, the click has to
    /// start the game, and the game has to end up in front.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_session_brings_a_waiting_launcher_forward_and_the_click_leads_into_the_game(bool opensQuietly)
    {
        Support.RequireInteractiveDesktop(_windows);
        var home = Directory.CreateTempSubdirectory("gm-launcher-").FullName;
        var os = WindowsPlatform.Create(home);
        var guard = (ForegroundGuard)os.Foreground;
        var input = (InputGuard)os.Input;
        var flags = new FeatureFlags(new Dictionary<string, string> { ["launch.surfaceAfterMs"] = "1500" });
        using var engine = new SessionEngine(os, new DirectSafetyNet(new(Path.Combine(home, "snapshot.json")), os, NullLog.Instance),
            new("launcher-test", SafeMode: true), flags, new(WindowClassifier.BuiltInRules()), TimeProvider.System, NullLog.Instance);
        using var stop = new CancellationTokenSource();
        var loop = new Thread(() => { while (!stop.IsCancellationRequested) { engine.Step(); Thread.Sleep(20); } }) { IsBackground = true };
        try
        {
            // A plain window of another program stands in for the UI.
            var uiProcess = Start("FocusThief", "--steals", "0");
            var ui = WindowOf(uiProcess);
            engine.SetUiWindow(ui.Handle, uiProcess.Id);
            engine.Enter();
            loop.Start();
            Assert.True(Support.WaitUntil(() => engine.View.State == SessionState.Home, 10));
            Assert.SkipUnless(Support.WaitUntil(() => guard.Foreground == ui.Handle, 5), "Windows did not let the stand-in UI come to the front");

            var gameFolder = Path.GetDirectoryName(Support.DummyApp("FakeGame"))!;
            var game = new Game { Store = "test", StoreGameId = "fake", Title = "Fake Game", Installed = true, InstallDir = gameFolder };
            engine.StartGame(game, _ => Task.FromResult(new LaunchSession { Game = game, InstallDirs = [gameFolder] }));
            Assert.True(Support.WaitUntil(() => engine.View.State == SessionState.Launching, 5));

            // Nothing ties this launcher to the launch: it is no child of it and lives in another folder.
            var launcher = WindowOf(Start("FakeLauncher", ["--wait-click", .. opensQuietly ? ["--no-activate"] : Array.Empty<string>(),
                Support.DummyApp("FakeGame"), "--lifetime", "20000"]));
            var watch = Stopwatch.StartNew();
            var surfaced = Support.WaitUntil(() => guard.Foreground == launcher.Handle && engine.View.Notices.Contains("launcher-window"), 15);
            var how = string.Join(" | ", engine.Timeline.Records.Where(r => r.Window.Handle == launcher.Handle).Select(r => $"{r.State} {r.Class} {r.Action} {r.Override}"));
            Support.Report($"Launcher that waits for a click ({(opensQuietly ? "opened without taking focus" : "took focus")}): "
                + $"{(surfaced ? $"in front after {watch.ElapsedMilliseconds} ms" : "NOT brought forward")}; engine saw: {how}");
            Assert.True(surfaced);
            Assert.True(Support.WaitUntil(() => input.PointerMode && engine.View.Notices.Contains("pointer"), 3));
            Assert.Equal(SessionState.Launching, engine.View.State);

            var (x, y) = Center(launcher);
            Assert.True(SetCursorPos(x - 30, y));
            input.Send(new(30, 0, 0, MouseButtons.Left, MouseButtons.None, []));
            Thread.Sleep(60);
            input.Send(new(0, 0, 0, MouseButtons.None, MouseButtons.Left, []));

            var inGame = Support.WaitUntil(() => engine.View.State == SessionState.InGame, 15);
            Support.Report($"After the click on the launcher: session state {engine.View.State}, game {(inGame ? "running" : "NOT detected")}");
            Assert.True(inGame);
            var front = Support.WaitFor(() => guard.Describe(guard.Foreground) is { ProcessName: "FakeGame" } w ? w : null, 5);
            Assert.NotNull(front);
            Assert.True(Support.WaitUntil(() => !input.PointerMode, 3));
            Assert.DoesNotContain("launcher-window", engine.View.Notices);

            engine.Exit("test");
            Assert.True(Support.WaitUntil(() => engine.View.State == SessionState.Desktop, 10));
            Assert.False(input.PointerMode);
        }
        finally
        {
            stop.Cancel();
            if (loop.IsAlive) loop.Join(2000);
            engine.Shutdown("test-end");
            input.Dispose();
            guard.Dispose();
            Directory.Delete(home, recursive: true);
        }
    }

    public void Dispose()
    {
        _input.Dispose();
        _windows.Dispose();
        foreach (var process in _started) Kill(process);
        // The games that the launchers started are no children of this test.
        foreach (var process in Process.GetProcessesByName("FakeGame"))
        {
            try { if (process.StartTime >= _begun) Kill(process); }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }

        static void Kill(Process process)
        {
            try { process.Kill(); process.WaitForExit(2000); }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            process.Dispose();
        }
    }
}
