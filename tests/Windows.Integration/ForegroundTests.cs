using System.Collections.Concurrent;
using System.Diagnostics;
using App.Core.Config;
using App.Core.Focus;
using App.Core.Platform;
using App.Platform.Windows;

namespace App.Tests.Windows;

public sealed class ForegroundTests : IDisposable
{
    private readonly ForegroundGuard _guard = new();
    private readonly List<Process> _started = [];
    private readonly string[] _methods = new FeatureFlags().GetList(FeatureFlags.TakeMethods);

    private WindowInfo Open(string app, params string[] args)
    {
        var process = Process.Start(new ProcessStartInfo(Support.DummyApp(app), args) { UseShellExecute = false })!;
        _started.Add(process);
        var window = Support.WaitFor(() => _guard.EnumerateWindows().FirstOrDefault(w => w.Pid == process.Id && w.IsRealWindow));
        Assert.NotNull(window);
        return window;
    }

    [Fact]
    public void Describes_a_fullscreen_game()
    {
        Support.RequireInteractiveDesktop(_guard);
        var window = Open("FakeGame");
        Assert.Equal(("FakeGame", "Fake Game"), (window.ProcessName, window.Title));
        Assert.True(window.CoversMonitor);
        Assert.Equal(window.Handle, _guard.Describe(window.Handle)?.Handle);
    }

    [Fact]
    public void Reports_shown_foreground_and_destroyed()
    {
        Support.RequireInteractiveDesktop(_guard);
        var events = new ConcurrentQueue<WindowEvent>();
        _guard.WindowChanged += events.Enqueue;
        _guard.Start();
        var window = Open("FakeGame");
        _guard.TakeFocus(window.Handle, _methods);
        bool Seen(WindowEventKind kind) => Support.WaitUntil(() => events.Any(e => e.Kind == kind && e.Handle == window.Handle), 5);
        Assert.True(Seen(WindowEventKind.Shown));
        Assert.True(Seen(WindowEventKind.Foreground));
        _started[0].Kill();
        Assert.True(Seen(WindowEventKind.Destroyed));
    }

    [Theory]
    [InlineData("direct")]
    [InlineData("input")]
    [InlineData("attach")]
    public void Each_method_can_be_measured_alone(string method)
    {
        Support.RequireInteractiveDesktop(_guard);
        var game = Open("FakeGame");
        var thief = Open("FocusThief", "--steals", "0");
        Assert.SkipUnless(_guard.TakeFocus(thief.Handle, _methods).Success, "The popup could not be brought to the front first");
        var attempt = _guard.TakeFocus(game.Handle, [method]);
        Support.Report($"focus method {method}: {(attempt.Success ? "worked" : "refused")}");
        // Windows decides which method is allowed at a given moment. What must hold is that the result is honest.
        Assert.Equal(attempt.Success, _guard.Foreground == game.Handle);
    }

    [Fact]
    public void Focus_returns_to_the_game_after_a_popup()
    {
        Support.RequireInteractiveDesktop(_guard);
        var game = Open("FakeGame");
        var thief = Open("FocusThief", "--steals", "1");
        _guard.TakeFocus(thief.Handle, _methods);
        _guard.SendBehind(thief.Handle);
        var attempt = _guard.TakeFocus(game.Handle, _methods);
        Assert.True(attempt.Success, "Tried: " + string.Join(",", attempt.Tried));
        // The popup is still there. It is never hidden or killed.
        Assert.True(_guard.Describe(thief.Handle)?.Visible);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ShowWindow(nint window, int how);

    [Fact]
    public void A_window_nobody_can_see_is_described_as_such()
    {
        Support.RequireInteractiveDesktop(_guard);
        var popup = Open("FocusThief", "--steals", "0");
        Assert.False(popup.OffScreen);
        Assert.True(popup.CanBeSeen);
        const int minimize = 6;
        ShowWindow((nint)popup.Handle.Value, minimize);
        Assert.True(Support.WaitUntil(() => _guard.Describe(popup.Handle) is { OffScreen: true, CanBeSeen: false }, 5), "A minimized window still counts as one that can be seen");
        var away = Open("FocusThief", "--steals", "0", "--out-of-sight");
        Support.Report($"A window beyond every screen: visible {away.Visible}, out of sight {away.OffScreen}, {away.Width}x{away.Height}");
        Assert.False(away.CanBeSeen);
    }

    [Fact]
    public void Built_in_rules_classify_real_windows()
    {
        Support.RequireInteractiveDesktop(_guard);
        var game = Open("FakeGame");
        var thief = Open("FocusThief", "--steals", "0");
        var classifier = new WindowClassifier(WindowClassifier.BuiltInRules());
        var context = new ClassifierContext("t:1", new HashSet<int> { game.Pid }, new HashSet<int> { Environment.ProcessId });
        Assert.Equal(WindowClass.Game, classifier.Classify(game, context).Class);
        Assert.Equal(WindowClass.Unknown, classifier.Classify(thief, context).Class);
    }

    public void Dispose()
    {
        _guard.Dispose();
        foreach (var process in _started) using (process) { if (!process.HasExited) process.Kill(); process.WaitForExit(5000); }
    }
}
