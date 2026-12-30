using App.Core.Diagnostics;
using App.Core.Platform;

namespace App.Core.Safety;

public sealed record RestoreReport(bool Shell, bool Display, bool Power)
{
    public bool Complete => Shell && Display && Power;
}

/// <summary>
/// Puts the system back as the snapshot describes it. Running it twice does no harm, and no step can stop another:
/// whatever else fails, the shell is brought back.
/// </summary>
public static class SystemRestorer
{
    public static RestoreReport Restore(SessionSnapshot? snapshot, IShellController shell, IDisplayController display,
        IPowerController power, ILog log)
    {
        bool Step(string name, Func<bool> run)
        {
            try
            {
                var ok = run();
                log.Write(ok ? LogLevel.Info : LogLevel.Error, "restore." + name, ("ok", ok));
                return ok;
            }
            catch (Exception e)
            {
                log.Error("restore." + name, ("ok", false), ("error", e));
                return false;
            }
        }

        var displayOk = Step("display", () =>
        {
            if (snapshot is null || snapshot.Displays.Count == 0) return true;
            var now = display.Capture();
            var ok = true;
            foreach (var wanted in snapshot.Displays)
            {
                // A display that was unplugged in the meantime has nothing to restore.
                if (now.FirstOrDefault(d => d.Device == wanted.Device) is { } current && current != wanted)
                    ok &= display.Apply(wanted);
            }
            return ok;
        });
        var powerOk = Step("power", () =>
            snapshot?.PowerPlan is not { } plan || power.ActivePlan == plan || power.SetActivePlan(plan));
        var shellOk = Step("shell", () =>
        {
            // Without a readable snapshot nobody knows whether Explorer ran before. Starting it is the safe guess.
            if (snapshot is { ShellWasRunning: false }) { shell.SetTaskbarVisible(true); return true; }
            return shell.Restore();
        });
        return new(shellOk, displayOk, powerOk);
    }

    /// <summary>Restores and removes the snapshot. The file stays if the shell did not come back, so the next start tries again.</summary>
    public static RestoreReport RestoreAndClear(SnapshotStore store, IShellController shell, IDisplayController display,
        IPowerController power, ILog log)
    {
        var report = Restore(store.Load(), shell, display, power, log);
        if (report.Shell) store.Delete();
        return report;
    }
}
