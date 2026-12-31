using System.ComponentModel;
using System.Runtime.InteropServices;
using App.Core;
using App.Core.Platform;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.StationsAndDesktops;
using Windows.Win32.System.Threading;

namespace App.Platform.Windows;

/// <summary>
/// Strict mode's desktop: a second Win32 desktop in the user's window station. Windows shows one desktop at a time
/// and a window can never move from one to another, so nothing from the user's own desktop can appear in a session.
/// https://learn.microsoft.com/windows/win32/winstation/desktops
/// </summary>
public static class SessionDesktop
{
    /// <summary>What Windows calls the desktop every user starts on.</summary>
    public const string Home = "Default";

    // DESKTOP_READOBJECTS | CREATEWINDOW | CREATEMENU | HOOKCONTROL | JOURNALRECORD | JOURNALPLAYBACK | ENUMERATE |
    // WRITEOBJECTS | SWITCHDESKTOP, plus the standard rights: everything a desktop's owner can have.
    // https://learn.microsoft.com/windows/win32/winstation/desktop-security-and-access-rights
    private const uint AllAccess = 0x000F01FF;
    private const uint SwitchAccess = 0x0100, ReadAccess = 0x0001, EnumerateAccess = 0x0040, WriteAccess = 0x0080;

    public static string Prefix => AppInfo.Name + ".Session.";

    public static bool IsOurs(string? name) => name is not null && name.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>The desktop on screen. Null while it is one this user may not open: the sign-in screen or a UAC question.</summary>
    public static string? OnScreen()
    {
        var desktop = PInvoke.OpenInputDesktop(0, false, (DESKTOP_ACCESS_FLAGS)ReadAccess);
        if (desktop.IsNull) return null;
        try { return NameOf(desktop); }
        finally { PInvoke.CloseDesktop(desktop); }
    }

    /// <summary>The desktop this process was started on.</summary>
    public static string? Own() => NameOf(PInvoke.GetThreadDesktop(PInvoke.GetCurrentThreadId()));

    /// <summary>
    /// Makes a new desktop. It gets the security of the user's window station, which admits this sign-in only.
    /// It lives for as long as a handle to it is open or a process runs on it.
    /// </summary>
    public static unsafe SafeHandle Create(string name)
    {
        if (!IsOurs(name)) throw new ArgumentException("Not a session desktop's name.", nameof(name));
        var desktop = PInvoke.CreateDesktop(name, 0, AllAccess, null);
        if (desktop.IsInvalid) throw new Win32Exception();
        return desktop;
    }

    /// <summary>Puts the named desktop on screen. False when Windows refuses, as it does while a UAC question is up.</summary>
    public static bool Show(string name)
    {
        using var desktop = PInvoke.OpenDesktop(name, 0, false, SwitchAccess);
        return !desktop.IsInvalid && PInvoke.SwitchDesktop(desktop);
    }

    /// <summary>
    /// Brings the user's own desktop back if one of ours is on screen. Does nothing otherwise, so every restore can
    /// call it, from any desktop and any number of times.
    /// </summary>
    /// <returns>False only when a session desktop is still on screen afterwards.</returns>
    public static bool ShowHomeIfAway(string? home = null)
    {
        if (!IsOurs(OnScreen())) return true;
        if (home is not null && !IsOurs(home) && Show(home)) return true;
        return Show(Home) || !IsOurs(OnScreen());
    }

    /// <summary>Starts a program on the named desktop, inside the job when one is given. Its children stay on that desktop.</summary>
    public static unsafe (SafeFileHandle Process, int Pid) Start(string desktop, string program, IReadOnlyList<string> arguments, SafeHandle? job)
    {
        var station = "WinSta0\\" + desktop + "\0";
        var command = (CommandLine.Build(program, arguments) + '\0').ToCharArray().AsSpan();
        fixed (char* where = station)
        {
            var startup = new STARTUPINFOW { cb = (uint)sizeof(STARTUPINFOW), lpDesktop = where };
            if (!PInvoke.CreateProcess(program, ref command, null, null, false, PROCESS_CREATION_FLAGS.CREATE_SUSPENDED,
                    null, Path.GetDirectoryName(program), startup, out var info))
                throw new Win32Exception();
            var process = new SafeFileHandle(info.hProcess, true);
            using var thread = new SafeFileHandle(info.hThread, true);
            // Before it runs a single instruction, so that nothing it starts can be outside the job.
            if (job is not null && !PInvoke.AssignProcessToJobObject(job, process))
            {
                var error = new Win32Exception();
                PInvoke.TerminateProcess(process, 1);
                process.Dispose();
                throw error;
            }
            PInvoke.ResumeThread(thread);
            return (process, (int)info.dwProcessId);
        }
    }

    /// <summary>Waits for a process to end and gives its exit code. Null when the time ran out.</summary>
    public static int? WaitForExit(SafeHandle process, TimeSpan patience)
    {
        var wait = patience == Timeout.InfiniteTimeSpan ? uint.MaxValue : (uint)Math.Min(patience.TotalMilliseconds, int.MaxValue);
        if (PInvoke.WaitForSingleObject(process, wait) != WAIT_EVENT.WAIT_OBJECT_0) return null;
        return PInvoke.GetExitCodeProcess(process, out var code) ? (int)code : -1;
    }

    /// <summary>Asks every visible window on the named desktop to close, the way a click on its X does.</summary>
    /// <returns>How many windows were asked.</returns>
    public static int AskWindowsToClose(string name)
    {
        var asked = 0;
        // Messages only travel inside one desktop, and a thread can only move to another desktop while it owns no
        // window. A fresh thread owns none.
        var worker = new Thread(() =>
        {
            using var desktop = PInvoke.OpenDesktop(name, 0, false, ReadAccess | EnumerateAccess | WriteAccess);
            if (desktop.IsInvalid || !PInvoke.SetThreadDesktop(desktop)) return;
            PInvoke.EnumDesktopWindows(desktop, (window, _) =>
            {
                if (PInvoke.IsWindowVisible(window) && PInvoke.PostMessage(window, PInvoke.WM_CLOSE, default, default)) asked++;
                return true;
            }, 0);
        }) { IsBackground = true, Name = "session-desktop-close" };
        worker.Start();
        worker.Join(TimeSpan.FromSeconds(10));
        return asked;
    }

    /// <summary>The names of the programs that have a visible window on the named desktop.</summary>
    public static IReadOnlyList<string> ProgramsWithWindows(string name)
    {
        var pids = new HashSet<uint>();
        using var desktop = PInvoke.OpenDesktop(name, 0, false, ReadAccess | EnumerateAccess);
        if (desktop.IsInvalid) return [];
        unsafe
        {
            PInvoke.EnumDesktopWindows(desktop, (window, _) =>
            {
                uint pid;
                if (PInvoke.GetWindowThreadProcessId(window, &pid) != 0 && pid != 0) pids.Add(pid);
                return true;
            }, 0);
        }
        return [.. pids.Select(ProcessTracker.NameOf).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)];
    }

    private static unsafe string? NameOf(HDESK desktop)
    {
        if (desktop.IsNull) return null;
        var buffer = stackalloc char[256];
        uint needed;
        return PInvoke.GetUserObjectInformation((HANDLE)(nint)desktop.Value, USER_OBJECT_INFORMATION_INDEX.UOI_NAME, buffer, 256 * sizeof(char), &needed)
            ? new string(buffer) : null;
    }
}

/// <summary>
/// The shell as a process on a session desktop sees it. "Closing the shell" puts the session's desktop on screen,
/// and "restoring" it puts the user's own back. Explorer itself is never touched: it keeps running where it was.
/// </summary>
public sealed class SessionDesktopShell : IShellController
{
    private readonly string _session = SessionDesktop.Own() ?? throw new InvalidOperationException("This process has no desktop.");
    // Whatever is on screen when the session begins is where the user came from.
    private readonly string _home = SessionDesktop.OnScreen() is { } shown && !SessionDesktop.IsOurs(shown) ? shown : SessionDesktop.Home;

    /// <summary>
    /// Running means that the user's own desktop is on screen. While Windows shows a desktop of its own, a UAC
    /// question or the sign-in screen, the answer stays "not running": that is not the user having left the session.
    /// </summary>
    public ShellState State => SessionDesktop.OnScreen() is { } shown && !SessionDesktop.IsOurs(shown) ? ShellState.Running : ShellState.NotRunning;

    public ShellCloseResult Close(string method)
    {
        if (SessionDesktop.OnScreen() == _session) return new(true, "already");
        if (SessionDesktop.Show(_session)) return new(true, "desktop");
        return new(false, "desktop", new Win32Exception().Message);
    }

    public bool Restore() => SessionDesktop.ShowHomeIfAway(_home);

    public void SetTaskbarVisible(bool visible) { }
}

public sealed class SessionDesktopProbe : ISessionDesktopProbe
{
    public (bool Ok, string Detail) Try(bool show)
    {
        var home = SessionDesktop.OnScreen();
        var name = SessionDesktop.Prefix + "selftest" + Environment.ProcessId;
        try
        {
            using var desktop = SessionDesktop.Create(name);
            if (!show) return (true, "made and let go; not shown");
            if (home is null) return (false, "the desktop on screen could not be opened, so nothing was shown");
            var shown = SessionDesktop.Show(name) && SessionDesktop.OnScreen() == name;
            var back = SessionDesktop.ShowHomeIfAway(home) && SessionDesktop.OnScreen() == home;
            return (shown && back, $"shown: {(shown ? "yes" : "no")}, back on '{home}': {(back ? "yes" : "NO")}");
        }
        catch (Win32Exception e) { return (false, e.Message); }
        finally { SessionDesktop.ShowHomeIfAway(home); }
    }
}
