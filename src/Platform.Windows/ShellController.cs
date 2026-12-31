using System.Diagnostics;
using App.Core;
using App.Core.Platform;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.RestartManager;
using Windows.Win32.System.Threading;
using Windows.Win32.UI.WindowsAndMessaging;

namespace App.Platform.Windows;

/// <summary>
/// Closes Explorer and brings it back. Restart Manager comes first because it can reopen folder windows:
/// https://learn.microsoft.com/windows/win32/rstmgr/using-restart-manager
/// </summary>
public sealed class ShellController : IShellController, IDisposable
{
    private uint? _restartSession;

    // The taskbar window exists exactly while Explorer acts as the shell. Folder windows alone don't create it.
    public ShellState State => PInvoke.FindWindow("Shell_TrayWnd", null).IsNull ? ShellState.NotRunning : ShellState.Running;

    public ShellCloseResult Close(string method)
    {
        if (method == "hide") { SetTaskbarVisible(false); return new(false, "hide"); }
        if (State == ShellState.NotRunning) return new(true, "already");

        string? error = null;
        if (method is "auto" or "restart-manager")
        {
            error = CloseWithRestartManager();
            if (error is null && WaitUntilClosed()) return new(true, "restart-manager");
            error ??= "Explorer kept running";
            EndRestartSession();
        }
        if (method is "auto" or "taskkill")
        {
            CloseWithTaskkill();
            if (WaitUntilClosed()) return new(true, "taskkill", error);
            error = $"{error}; taskkill did not close Explorer".TrimStart(';', ' ');
        }
        SetTaskbarVisible(false);
        return new(false, "hide", error);
    }

    public bool Restore()
    {
        // First of all, whatever else is wrong: if a strict session's desktop is still on screen, the user's own
        // comes back. This is what the restore command and the next start do after a session that ended badly.
        SessionDesktop.ShowHomeIfAway();
        if (State == ShellState.NotRunning)
        {
            // Restart Manager reopens the folder windows it closed. Elevated, it would start Explorer with our rights.
            var elevated = Elevation.IsElevated();
            if (_restartSession is { } session && !elevated) PInvoke.RmRestart(session, 0, null);
            // An Explorer that is still starting gets time. A second one would only open a folder window.
            if (!WaitUntilRunning(TimeSpan.FromSeconds(ExplorerProcessExists() ? 10 : 0)))
            {
                var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                if (elevated) StartUnelevated(explorer, () => WaitUntilRunning(TimeSpan.FromSeconds(15)));
                else
                {
                    StartDetached(explorer);
                    WaitUntilRunning(TimeSpan.FromSeconds(15));
                }
            }
        }
        EndRestartSession();
        SetTaskbarVisible(true);
        return State == ShellState.Running;
    }

    /// <summary>Null when there is no taskbar.</summary>
    public bool? TaskbarVisible => PInvoke.FindWindow("Shell_TrayWnd", null) is { IsNull: false } bar ? PInvoke.IsWindowVisible(bar) : null;

    public void SetTaskbarVisible(bool visible)
    {
        var command = visible ? SHOW_WINDOW_CMD.SW_SHOWNA : SHOW_WINDOW_CMD.SW_HIDE;
        foreach (var name in (string[])["Shell_TrayWnd", "Shell_SecondaryTrayWnd"])
        {
            var window = PInvoke.FindWindow(name, null);
            if (!window.IsNull) PInvoke.ShowWindowAsync(window, command);
        }
    }

    private unsafe string? CloseWithRestartManager()
    {
        Span<char> key = stackalloc char[(int)PInvoke.CCH_RM_SESSION_KEY + 1];
        var result = PInvoke.RmStartSession(out var session, key);
        if (result != WIN32_ERROR.ERROR_SUCCESS) return $"RmStartSession: {result}";
        _restartSession = session;

        var current = Process.GetCurrentProcess().SessionId;
        var targets = new List<RM_UNIQUE_PROCESS>();
        foreach (var process in Process.GetProcessesByName("explorer"))
        {
            using (process)
            {
                if (process.SessionId != current) continue;
                var ticks = process.StartTime.ToFileTimeUtc();
                targets.Add(new()
                {
                    dwProcessId = (uint)process.Id,
                    ProcessStartTime = new() { dwLowDateTime = unchecked((int)ticks), dwHighDateTime = (int)(ticks >> 32) },
                });
            }
        }
        fixed (RM_UNIQUE_PROCESS* p = targets.ToArray())
            result = PInvoke.RmRegisterResources(session, 0, null, (uint)targets.Count, p, 0, null);
        if (result != WIN32_ERROR.ERROR_SUCCESS) return $"RmRegisterResources: {result}";
        result = PInvoke.RmShutdown(session, 0, null);
        return result == WIN32_ERROR.ERROR_SUCCESS ? null : $"RmShutdown: {result}";
    }

    /// <summary>taskkill ends Explorer with exit code 1, which Windows treats as intended. Process.Kill would make it restart.</summary>
    private static void CloseWithTaskkill() =>
        RunTool("taskkill.exe", "/f", "/im", "explorer.exe", "/fi", $"SESSION eq {Process.GetCurrentProcess().SessionId}");

    private static bool ExplorerProcessExists()
    {
        var current = Process.GetCurrentProcess().SessionId;
        var found = false;
        foreach (var process in Process.GetProcessesByName("explorer"))
            using (process) found |= process.SessionId == current;
        return found;
    }

    /// <summary>Starts a program that inherits none of our handles, so it can't keep the pipe to the Host open.</summary>
    private static unsafe bool StartDetached(string path)
    {
        var startup = new STARTUPINFOW { cb = (uint)sizeof(STARTUPINFOW) };
        var command = ($"\"{path}\"" + '\0').ToCharArray().AsSpan();
        if (!PInvoke.CreateProcess(path, ref command, null, null, false, 0, null, null, startup, out var info)) return false;
        PInvoke.CloseHandle(info.hProcess);
        PInvoke.CloseHandle(info.hThread);
        return true;
    }

    /// <summary>
    /// From an elevated process, a directly started Explorer would run the whole desktop as administrator.
    /// Task Scheduler starts a task with run level "limited" using the user's normal rights:
    /// https://learn.microsoft.com/windows-server/administration/windows-commands/schtasks-create
    /// </summary>
    private static void StartUnelevated(string explorer, Action wait)
    {
        var task = $"{AppInfo.Name} restore desktop";
        RunTool("schtasks.exe", "/create", "/tn", task, "/tr", explorer, "/sc", "once", "/st", "00:00", "/rl", "limited", "/it", "/f");
        RunTool("schtasks.exe", "/run", "/tn", task);
        wait();
        RunTool("schtasks.exe", "/delete", "/tn", task, "/f");
    }

    private static void RunTool(string tool, params string[] arguments)
    {
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, tool)) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        using var process = Process.Start(info);
        process?.WaitForExit(10_000);
    }

    private bool WaitUntilClosed() => WaitFor(ShellState.NotRunning, TimeSpan.FromSeconds(5));
    private bool WaitUntilRunning(TimeSpan timeout) => WaitFor(ShellState.Running, timeout);

    private bool WaitFor(ShellState state, TimeSpan timeout)
    {
        var watch = Stopwatch.StartNew();
        while (State != state)
        {
            if (watch.Elapsed > timeout) return false;
            Thread.Sleep(50);
        }
        return true;
    }

    private void EndRestartSession()
    {
        if (_restartSession is { } session) PInvoke.RmEndSession(session);
        _restartSession = null;
    }

    public void Dispose() => EndRestartSession();
}
