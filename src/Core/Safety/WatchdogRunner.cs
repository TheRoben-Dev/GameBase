using System.Text.Json.Nodes;
using App.Core.Diagnostics;
using App.Core.Platform;

namespace App.Core.Safety;

public enum WatchdogReadKind { Line, Timeout, Closed }

public readonly record struct WatchdogRead(WatchdogReadKind Kind, string? Line = null);

/// <summary>
/// The Watchdog's whole behavior. It takes a small fixed set of one-word commands from the Host and restores the
/// system by itself when the Host goes away: its pipe closes, its process ends, or it stops sending heartbeats.
/// It knows nothing about the UI, the database, the network or stores.
/// </summary>
public sealed class WatchdogRunner(SnapshotStore store, IShellController shell, IDisplayController display, IPowerController power,
    ILog log, TimeProvider time, TimeSpan heartbeatTimeout, Func<bool> hostAlive, Action killHost)
{
    public const int ExitClean = 0, ExitRestored = 3, ExitRestoreIncomplete = 4;
    public static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(250);
    public static readonly string[] CloseMethods = ["auto", "restart-manager", "taskkill", "hide"];

    /// <param name="read">Waits up to the given time for the next line from the Host.</param>
    public int Run(Func<TimeSpan, WatchdogRead> read, Action<string> reply)
    {
        var lastHeard = time.GetUtcNow();
        while (true)
        {
            var input = read(Poll);
            if (input.Kind == WatchdogReadKind.Closed) return Emergency("host-pipe-closed", kill: false);
            if (!hostAlive()) return Emergency("host-exited", kill: false);
            if (input.Kind == WatchdogReadKind.Timeout)
            {
                // A Host that is alive but silent is frozen. Its exit shortcuts are dead too, so this is the way out.
                if (heartbeatTimeout > TimeSpan.Zero && time.GetUtcNow() - lastHeard > heartbeatTimeout)
                    return Emergency("heartbeat-timeout", kill: true);
                continue;
            }

            var command = input.Line!.Trim().TrimStart('\uFEFF');
            JsonObject answer;
            try { answer = Handle(command); }
            catch (Exception e)
            {
                log.Error("watchdog.command-failed", ("command", command), ("error", e));
                answer = new() { ["ok"] = false, ["error"] = e.GetType().Name };
            }
            try { reply(answer.ToJsonString()); }
            catch (IOException) { return Emergency("host-pipe-closed", kill: false); }
            lastHeard = time.GetUtcNow();
            if (command == "bye") return ExitClean;
        }
    }

    private JsonObject Handle(string command)
    {
        if (command != "ping") log.Info("watchdog.command", ("command", command));
        switch (command)
        {
            case "ping":
                return new() { ["ok"] = true };
            case "restore-shell":
                return new() { ["ok"] = shell.Restore() };
            case "restore":
                var report = SystemRestorer.RestoreAndClear(store, shell, display, power, log);
                return new() { ["ok"] = report.Complete, ["shell"] = report.Shell, ["display"] = report.Display, ["power"] = report.Power };
            case "bye":
                // A session never ends with the system still changed, even if the Host forgot to ask.
                if (store.Exists) SystemRestorer.RestoreAndClear(store, shell, display, power, log);
                return new() { ["ok"] = true };
        }
        if (command.Split(' ') is ["close-shell", var method] && CloseMethods.Contains(method))
        {
            var result = shell.Close(method);
            return new() { ["ok"] = true, ["closed"] = result.Closed, ["method"] = result.Method, ["error"] = result.Error };
        }
        return new() { ["ok"] = false, ["error"] = "unknown-command" };
    }

    private int Emergency(string reason, bool kill)
    {
        log.Warn("watchdog.emergency", ("reason", reason));
        var report = SystemRestorer.RestoreAndClear(store, shell, display, power, log);
        if (kill)
        {
            // The frozen Host still holds the UI's connection. Ending it lets the UI notice and close.
            try { killHost(); }
            catch (Exception e) { log.Warn("watchdog.kill-failed", ("error", e)); }
        }
        return report.Complete ? ExitRestored : ExitRestoreIncomplete;
    }
}
