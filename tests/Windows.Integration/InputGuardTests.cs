using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using App.Core.Input;
using App.Platform.Windows;

namespace App.Tests.Windows;

/// <summary>
/// Drives the real hotkey and keyboard hook with injected key events, which Windows treats like typed ones for
/// both (https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-keybd_event).
/// </summary>
public sealed class InputGuardTests : IDisposable
{
    private const byte Ctrl = 0x11, Alt = 0x12, Backspace = 0x08, Tab = 0x09, LWin = 0x5B, D = 0x44, F13 = 0x7C;
    private const uint KeyUp = 0x0002;

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte vk, byte scan, uint flags, nuint extra);

    private readonly List<InputGuard> _guards = [];
    private readonly ForegroundGuard _windows = new();

    private (InputGuard Guard, ConcurrentQueue<InputSignal> Signals) Start(bool blockKeys, string shortcut = "ctrl+alt+backspace")
    {
        Support.RequireInteractiveDesktop(_windows);
        var guard = new InputGuard();
        _guards.Add(guard);
        var signals = new ConcurrentQueue<InputSignal>();
        guard.Signaled += signals.Enqueue;
        guard.Start(new(blockKeys, PadButtons.Back | PadButtons.Start, TimeSpan.FromMilliseconds(600), TimeSpan.FromSeconds(3), Shortcut.Parse(shortcut)));
        return (guard, signals);
    }

    /// <summary>Presses the keys in order and releases them in reverse, also when a check in between fails.</summary>
    private static void Press(params byte[] keys)
    {
        try
        {
            foreach (var key in keys) { keybd_event(key, 0, 0, 0); Thread.Sleep(30); }
        }
        finally
        {
            foreach (var key in keys.Reverse()) { keybd_event(key, 0, KeyUp, 0); Thread.Sleep(30); }
        }
    }

    [Fact]
    public void Exit_shortcut_arrives_through_the_hotkey()
    {
        var (guard, signals) = Start(blockKeys: false);
        Support.Report($"Input guard without key blocking, active parts: {string.Join(", ", guard.Active)}");
        Assert.Contains("hotkey", guard.Active);
        Assert.DoesNotContain("key-block", guard.Active);
        Press(Ctrl, Alt, Backspace);
        Assert.True(Support.WaitUntil(() => signals.Contains(InputSignal.Exit), 5));
        Assert.Single(signals);
    }

    [Fact]
    public void Exit_shortcut_arrives_through_the_hook_when_another_program_holds_the_hotkey()
    {
        var (first, firstSignals) = Start(blockKeys: false);
        var (second, secondSignals) = Start(blockKeys: true);
        Assert.Contains("hotkey", first.Active);
        Assert.DoesNotContain("hotkey", second.Active);
        Assert.Contains("key-block", second.Active);
        Press(Ctrl, Alt, Backspace);
        Assert.True(Support.WaitUntil(() => secondSignals.Contains(InputSignal.Exit), 5));
        Support.Report($"Exit shortcut with the hotkey taken: the hook saw it, the hotkey owner {(firstSignals.Contains(InputSignal.Exit) ? "also got it" : "did not get it")}");
    }

    [Fact]
    public void Stopping_frees_the_hotkey()
    {
        var (first, _) = Start(blockKeys: false);
        first.Stop();
        Assert.Empty(first.Active);
        var (second, _) = Start(blockKeys: false);
        Assert.Contains("hotkey", second.Active);
    }

    [Fact]
    public void Windows_key_alone_becomes_the_menu_signal_and_never_reaches_windows()
    {
        var (guard, signals) = Start(blockKeys: true);
        Support.Report($"Input guard with key blocking, active parts: {string.Join(", ", guard.Active)}");
        Assert.Contains("key-block", guard.Active);
        var before = _windows.Foreground;
        Press(LWin);
        Assert.True(Support.WaitUntil(() => signals.Contains(InputSignal.Menu), 5));
        Assert.Equal(2, guard.BlockedKeys);
        // The Start menu would take the foreground within this time.
        Thread.Sleep(1000);
        Assert.Equal(before, _windows.Foreground);
        Assert.Single(signals);
    }

    [Fact]
    public void Windows_key_combinations_and_alt_tab_are_held_back_and_other_keys_pass()
    {
        var (guard, signals) = Start(blockKeys: true);
        var before = _windows.Foreground;

        Press(F13);
        Assert.Equal(0, guard.BlockedKeys);

        // Win down, D down and Win up are held back. The release of D passes, so no key can stay stuck in a game.
        Press(LWin, D);
        Assert.Equal(3, guard.BlockedKeys);

        Press(Alt, Tab);
        Assert.Equal(5, guard.BlockedKeys);

        Thread.Sleep(1000);
        Assert.Equal(before, _windows.Foreground);
        Assert.Empty(signals);
    }

    [Fact]
    public void Exit_shortcut_leaves_once_asked_through_hotkey_and_hook_together()
    {
        var (guard, signals) = Start(blockKeys: true);
        Assert.Contains("hotkey", guard.Active);
        Assert.Contains("key-block", guard.Active);
        Press(Ctrl, Alt, Backspace);
        Assert.True(Support.WaitUntil(() => signals.Contains(InputSignal.Exit), 5));
        Thread.Sleep(300);
        Support.Report($"Exit shortcut in a full session: asked {signals.Count(s => s == InputSignal.Exit)} time(s), through the hotkey and the hook");
        Assert.All(signals, signal => Assert.Equal(InputSignal.Exit, signal));
        Assert.Equal(0, guard.BlockedKeys);
    }

    [Fact]
    public void A_windows_key_held_since_before_the_session_is_not_left_stuck()
    {
        Support.RequireInteractiveDesktop(_windows);
        // Version 1.0.0 held back the release of a Windows key whose press it had never seen. Windows then went on
        // believing the key was down, and the exit shortcut is a hotkey that asks for exactly Ctrl and Alt.
        keybd_event(LWin, 0, 0, 0);
        try
        {
            Thread.Sleep(50);
            var (guard, signals) = Start(blockKeys: true);
            // Another key in between, so that the release opens no Start menu on this PC.
            Press(F13);
            keybd_event(LWin, 0, KeyUp, 0);
            Thread.Sleep(200);
            Assert.Equal(0, guard.BlockedKeys);
            Assert.Empty(signals);
            Press(Ctrl, Alt, Backspace);
            Assert.True(Support.WaitUntil(() => signals.Contains(InputSignal.Exit), 5));
        }
        finally
        {
            keybd_event(LWin, 0, KeyUp, 0);
        }
    }

    [Fact]
    public void Without_key_blocking_no_hook_is_installed()
    {
        var (guard, signals) = Start(blockKeys: false, shortcut: "ctrl+alt+f11");
        Press(F13);
        Assert.Equal(0, guard.BlockedKeys);
        Assert.Empty(signals);
    }

    [Fact]
    public void Controller_polling_survives_a_pc_without_controllers()
    {
        var (guard, signals) = Start(blockKeys: false, shortcut: "ctrl+alt+f11");
        // Long enough for several polls of all four slots.
        Thread.Sleep(1500);
        Support.Report($"Controller polling on this Windows build: {(guard.Active.Contains("controller") ? "XInput answered" : "XInput is not available")}");
        Assert.Empty(signals);
    }

    [Fact]
    public void A_controller_the_ui_reports_counts_for_the_held_combination()
    {
        var (guard, signals) = Start(blockKeys: false, shortcut: "ctrl+alt+f10");
        var combo = new PadState(PadButtons.Back | PadButtons.Start, 0, 0, 0, 0);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        // As the UI does it: what is held is repeated every tenth of a second.
        while (clock.ElapsedMilliseconds < 1200) { guard.Report(combo); Thread.Sleep(100); }
        Assert.Equal([InputSignal.Menu], signals);
        while (clock.ElapsedMilliseconds < 3600) { guard.Report(combo); Thread.Sleep(100); }
        Assert.Equal([InputSignal.Menu, InputSignal.Exit], signals);

        // A UI that stops talking while the buttons are down must not leave them down.
        guard.Report(default);
        Thread.Sleep(300);
        signals.Clear();
        guard.Report(combo);
        Thread.Sleep(4000);
        Assert.Empty(signals);
        Support.Report("Controllers the UI reports: the held combination raised the menu after 0.6 s and the exit after 3 s through the real input guard; a report that is not repeated was forgotten");
    }

    public void Dispose()
    {
        foreach (var guard in _guards) guard.Dispose();
        _windows.Dispose();
    }
}
