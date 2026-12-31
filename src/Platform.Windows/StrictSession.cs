using System.ComponentModel;
using System.Runtime.InteropServices;
using App.Core.Diagnostics;
using Windows.Win32;

namespace App.Platform.Windows;

/// <param name="Ran">False when the session could not even be started. Nothing was changed then.</param>
/// <param name="ExitCode">What the Host on the session's desktop ended with.</param>
/// <param name="Closed">Programs that were still on the session's desktop afterwards and had to be ended.</param>
public sealed record StrictOutcome(bool Ran, int ExitCode, string? Problem, IReadOnlyList<string> Closed);

/// <summary>
/// The door to a strict session. It stays on the user's own desktop, makes the session's desktop, starts the Host
/// on it and waits. Afterwards it makes sure, as the third one after the Host and its Watchdog, that the user's
/// desktop is back on screen, and that nothing keeps running on a desktop nobody can see any more.
/// </summary>
public static class StrictSession
{
    /// <summary>How long the Host's own programs get to finish putting the system back after the Host ended.</summary>
    public static readonly TimeSpan RestoreTime = TimeSpan.FromSeconds(90);

    /// <param name="program">This program, to be started again on the new desktop.</param>
    /// <param name="closeGrace">How long programs left on the session's desktop get to close when asked.</param>
    public static StrictOutcome Run(string sessionId, string program, IReadOnlyList<string> arguments, ILog log, TimeSpan closeGrace)
    {
        var name = SessionDesktop.Prefix + sessionId;
        SafeHandle desktop;
        try { desktop = SessionDesktop.Create(name); }
        catch (Win32Exception e)
        {
            log.Error("strict.desktop-failed", ("error", e.Message));
            return new(false, 0, "desktop", []);
        }
        using var desktopHandle = desktop;
        // Everything the session starts is in this job, so that afterwards it can be found again.
        using var job = PInvoke.CreateJobObject(null, (string?)null);
        if (job.IsInvalid)
        {
            log.Error("strict.job-failed", ("error", new Win32Exception().Message));
            return new(false, 0, "job", []);
        }

        // Steam shows a game where Steam itself runs. A client on the user's own desktop is asked to end, and the
        // session starts its own. It is started again where it was once the session is over.
        var steam = new SteamRuntime();
        var steamWasRunning = steam.ClientRunning;
        if (steamWasRunning)
        {
            var closed = steam.Shutdown(null, TimeSpan.FromSeconds(30));
            log.Write(closed ? LogLevel.Info : LogLevel.Warn, "strict.steam-moved", ("closed", closed));
        }

        int code;
        try
        {
            var (process, pid) = SessionDesktop.Start(name, program, arguments, job);
            using (process)
            {
                log.Info("strict.host-started", ("pid", pid), ("desktop", name));
                code = SessionDesktop.WaitForExit(process, Timeout.InfiniteTimeSpan) ?? -1;
            }
        }
        catch (Win32Exception e)
        {
            log.Error("strict.start-failed", ("error", e.Message));
            if (steamWasRunning && !steam.ClientRunning) steam.StartSilently();
            return new(false, 0, "start", []);
        }
        log.Info("strict.host-ended", ("code", code));

        var home = SessionDesktop.ShowHomeIfAway();
        log.Write(home ? LogLevel.Info : LogLevel.Error, "strict.home", ("ok", home), ("onScreen", SessionDesktop.OnScreen()));

        // The Watchdog and the UI are in the job too. They get the time to put displays and power settings back.
        var own = AppContext.BaseDirectory;
        WaitUntil(() => !ProcessTracker.ProcessesIn(job).Any(pid => ProcessTracker.PathOf(pid) is { } path && path.StartsWith(own, StringComparison.OrdinalIgnoreCase)), RestoreTime);

        var closedByForce = CloseWhatIsLeft(name, job, steam, log, closeGrace);
        if (steamWasRunning && !steam.ClientRunning)
        {
            var back = steam.StartSilently();
            log.Write(back ? LogLevel.Info : LogLevel.Warn, "strict.steam-back", ("ok", back));
        }
        return new(true, code, null, closedByForce);
    }

    /// <summary>
    /// Launchers the session started, and a game that outlived a Host that crashed, are still on the session's
    /// desktop. Nobody can see or reach them there any more. They are asked to close, given time, and ended.
    /// </summary>
    private static IReadOnlyList<string> CloseWhatIsLeft(string desktop, SafeHandle job, SteamRuntime steam, ILog log, TimeSpan grace)
    {
        if (ProcessTracker.ProcessesIn(job).Count == 0) return [];
        log.Info("strict.left-behind", ("programs", string.Join(",", Names(job))), ("withWindows", string.Join(",", SessionDesktop.ProgramsWithWindows(desktop))));
        try
        {
            // Asked from the session's desktop, where the client lives.
            if (steam.ClientRunning) steam.Shutdown(desktop, TimeSpan.Zero);
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException) { log.Warn("strict.steam-close-failed", ("error", e.Message)); }
        var asked = SessionDesktop.AskWindowsToClose(desktop);
        WaitUntil(() => ProcessTracker.ProcessesIn(job).Count == 0, grace);
        var left = Names(job);
        if (left.Count == 0)
        {
            log.Info("strict.closed", ("asked", asked));
            return [];
        }
        var ended = PInvoke.TerminateJobObject(job, 1);
        log.Warn("strict.ended", ("programs", string.Join(",", left)), ("ok", (bool)ended));
        return left;
    }

    private static List<string> Names(SafeHandle job) =>
        [.. ProcessTracker.ProcessesIn(job).Select(ProcessTracker.NameOf).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)];

    private static void WaitUntil(Func<bool> done, TimeSpan patience)
    {
        var until = Environment.TickCount64 + (long)patience.TotalMilliseconds;
        while (!done() && Environment.TickCount64 < until) Thread.Sleep(200);
    }
}
