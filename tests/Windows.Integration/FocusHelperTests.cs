using System.Diagnostics;
using App.Core;
using App.Core.Platform;
using App.Platform.Windows;

namespace App.Tests.Windows;

/// <summary>
/// The optional focus helper against a real Windows. Windows decides whether a program with uiAccess may start:
/// it wants a signature it trusts and a protected folder. CI prepares such a copy with a throwaway certificate
/// (see the workflow) and names it in CI_SIGNED_HELPER; the copy next to the Host is unsigned, as in a portable build.
/// </summary>
public sealed class FocusHelperTests : IDisposable
{
    private static readonly string Unsigned = Support.HostProgram("FocusHelper");
    private static readonly string? Signed = Environment.GetEnvironmentVariable("CI_SIGNED_HELPER") is { Length: > 0 } path ? path : null;

    private readonly List<IDisposable> _cleanup = [];
    private readonly List<Process> _started = [];

    private T Track<T>(T item) where T : IDisposable { _cleanup.Add(item); return item; }

    private WindowInfo OpenGame(ForegroundGuard guard)
    {
        var process = Process.Start(new ProcessStartInfo(Support.DummyApp("FakeGame")) { UseShellExecute = false })!;
        _started.Add(process);
        var window = Support.WaitFor(() => guard.EnumerateWindows().FirstOrDefault(w => w.Pid == process.Id && w.IsRealWindow));
        Assert.NotNull(window);
        return window;
    }

    [Fact]
    public void A_missing_helper_is_just_not_available()
    {
        var helper = Track(new FocusHelperClient(Path.Combine(Path.GetTempPath(), "no-such-helper.exe")));
        helper.Start();
        Assert.Equal(("missing", false, false), (helper.State, helper.Ready, helper.Focus(1)));
    }

    [Fact]
    public void The_unsigned_helper_never_counts_as_ready_and_the_guard_uses_its_other_methods()
    {
        Assert.True(File.Exists(Unsigned), $"The build should have put the helper at {Unsigned}");
        var helper = new FocusHelperClient(Unsigned);
        var guard = Track(new ForegroundGuard(helper));
        Support.RequireInteractiveDesktop(guard);
        guard.Start();
        Assert.True(Support.WaitUntil(() => guard.HelperState != "starting", 10));
        Support.Report($"Unsigned focus helper outside Program Files: {guard.HelperState}");
        // Either Windows refused to start it, or it started without the right it asks for. Both mean: not available.
        Assert.True(guard.HelperState == "no-uiaccess" || guard.HelperState.StartsWith("failed: ", StringComparison.Ordinal), guard.HelperState);

        var game = OpenGame(guard);
        var attempt = guard.TakeFocus(game.Handle, ["uiaccess", "direct", "input", "attach"]);
        Assert.True(attempt.Success);
        Assert.DoesNotContain("uiaccess", attempt.Tried);

        guard.Stop();
        Assert.Equal("not-started", guard.HelperState);
    }

    [Fact]
    public void A_helper_that_windows_starts_answers_and_sets_the_foreground_window()
    {
        // The signed copy if CI made one. Otherwise the unsigned one, which Windows starts where UAC is switched off.
        var helper = Track(new FocusHelperClient(Signed ?? Unsigned, requireUiAccess: false));
        using var guard = new ForegroundGuard();
        Support.RequireInteractiveDesktop(guard);
        helper.Start();
        Support.Report($"Focus helper ({(Signed is null ? "unsigned" : "signed with a CI certificate, under Program Files")}): {helper.State}, uiAccess granted: {helper.UiAccess?.ToString() ?? "unknown"}");
        Assert.SkipUnless(helper.Ready, $"Windows did not start the focus helper on this runner: {helper.State}");

        var first = OpenGame(guard);
        var second = OpenGame(guard);
        var focused = helper.Focus((nint)first.Handle.Value);
        Support.Report($"Focus helper asked to bring a background window to the front: {(focused ? "did" : "could not")}");
        Assert.True(focused || helper.UiAccess == false, "A helper with uiAccess must be able to set the foreground window");
        if (helper.UiAccess == true)
        {
            Assert.Equal(first.Handle, guard.Foreground);
            Assert.True(helper.Focus((nint)second.Handle.Value));
            Assert.Equal(second.Handle, guard.Foreground);
        }
        // A window that doesn't exist is answered, not followed by silence.
        Assert.False(helper.Focus(0x7FFFFFF0));
        Assert.True(helper.Ready);

        var running = Process.GetProcessesByName($"{AppInfo.Name}.FocusHelper");
        Assert.NotEmpty(running);
        helper.Dispose();
        // Closing the pipe is all it takes to end the helper.
        Assert.True(Support.WaitUntil(() => running.All(p => p.HasExited), 10));
    }

    [Fact]
    public void The_signed_helper_gets_uiaccess_from_windows()
    {
        Assert.SkipWhen(Signed is null, "CI_SIGNED_HELPER is not set: no signed copy of the helper under Program Files on this machine");
        var helper = Track(new FocusHelperClient(Signed!));
        helper.Start();
        Support.Report($"Signed focus helper with uiAccess required: {helper.State}");
        Assert.SkipUnless(helper.Ready, $"Windows did not give the signed helper uiAccess on this runner: {helper.State}");
        Assert.True(helper.UiAccess);
    }

    [Fact]
    public void Stopping_never_waits_for_a_start_that_is_under_way()
    {
        var helper = Track(new FocusHelperClient(Signed ?? Unsigned));
        helper.StartInBackground();
        var watch = Stopwatch.StartNew();
        helper.Dispose();
        Assert.True(watch.ElapsedMilliseconds < 500, $"Dispose took {watch.ElapsedMilliseconds} ms");
        Assert.True(Support.WaitUntil(() => helper.State == "not-started", 10), helper.State);
        Assert.True(Support.WaitUntil(() => Process.GetProcessesByName($"{AppInfo.Name}.FocusHelper").Length == 0, 10));
    }

    public void Dispose()
    {
        foreach (var item in _cleanup) item.Dispose();
        foreach (var process in _started)
        {
            try { process.Kill(); } catch (InvalidOperationException) { }
            process.Dispose();
        }
    }
}
