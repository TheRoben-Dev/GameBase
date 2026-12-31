using App.Core.Config;
using App.Core.Input;
using App.Core.Platform;
using App.Core.Safety;

namespace App.Core.Diagnostics;

public enum CheckStatus { Pass, Fail, Skipped }

public sealed record CheckResult(string Name, CheckStatus Status, string Detail)
{
    public override string ToString() => $"[{Status.ToString().ToLowerInvariant(),-7}] {Name}{(Detail.Length > 0 ? ": " + Detail : "")}";
}

/// <summary>
/// Checks each platform feature without leaving anything changed. Closing Explorer is only tried on request,
/// and through the same safety net that a session uses.
/// </summary>
public sealed class SelfTest(PlatformServices os, AppPaths paths, Func<SnapshotStore, ISafetyNet> createSafetyNet, bool withExplorer)
{
    private readonly List<CheckResult> _results = [];

    public IReadOnlyList<CheckResult> Run(Action<CheckResult>? report = null)
    {
        void Check(string name, Func<(CheckStatus, string)> run)
        {
            CheckResult result;
            try
            {
                var (status, detail) = run();
                result = new(name, status, detail);
            }
            catch (Exception e) { result = new(name, CheckStatus.Fail, $"{e.GetType().Name}: {e.Message}"); }
            _results.Add(result);
            report?.Invoke(result);
        }

        // A store of its own, so the test can never touch the snapshot of a real session.
        var store = new SnapshotStore(Path.Combine(paths.Root, "self-test-snapshot.json"));
        SessionSnapshot? snapshot = null;

        Check("Data folder is writable", () =>
        {
            Directory.CreateDirectory(paths.Root);
            var probe = Path.Combine(paths.Root, "self-test.tmp");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return (CheckStatus.Pass, paths.Root);
        });
        Check("Display state can be read", () =>
        {
            var displays = os.Display.Capture();
            var text = string.Join(", ", displays.Select(d => $"{d.Width}x{d.Height} at {d.RefreshHz} Hz, HDR {d.Hdr switch { true => "on", false => "off", null => "not supported" }}"));
            return (displays.Count > 0 ? CheckStatus.Pass : CheckStatus.Fail, displays.Count > 0 ? text : "no display found");
        });
        Check("Power plan can be read", () => os.Power.ActivePlan is { } plan ? (CheckStatus.Pass, plan.ToString()) : (CheckStatus.Fail, "no active plan"));
        Check("Explorer is running", () => os.Shell.State == ShellState.Running
            ? (CheckStatus.Pass, "") : (CheckStatus.Skipped, "another shell is in use, so sessions leave the shell alone"));
        Check("Host has the same rights as the desktop", () => os.Elevated
            ? (CheckStatus.Fail, "running as administrator; sessions will not close Explorer") : (CheckStatus.Pass, ""));
        Check("Snapshot can be written and read back", () =>
        {
            snapshot = SessionSnapshot.Capture("selftest", os, DateTimeOffset.UtcNow, (what, e) => throw new InvalidOperationException(what, e));
            store.Save(snapshot);
            var same = store.Load() is { } loaded && loaded.PowerPlan == snapshot.PowerPlan && loaded.Displays.SequenceEqual(snapshot.Displays);
            store.Delete();
            return (same ? CheckStatus.Pass : CheckStatus.Fail, "");
        });
        Check("Window events can be watched", () =>
        {
            os.Foreground.Start();
            var front = os.Foreground.Describe(os.Foreground.Foreground);
            os.Foreground.Stop();
            return (CheckStatus.Pass, front is null ? "no window is in front" : $"in front: {front.ProcessName}");
        });
        Check("Focus helper (optional)", () =>
        {
            os.Foreground.Start();
            try
            {
                var until = DateTime.UtcNow.AddSeconds(8);
                while (os.Foreground.HelperState == "starting" && DateTime.UtcNow < until) Thread.Sleep(50);
                return os.Foreground.HelperState switch
                {
                    "ready" => (CheckStatus.Pass, "ready"),
                    "none" => (CheckStatus.Skipped, "not part of this platform"),
                    "missing" => (CheckStatus.Skipped, "not installed"),
                    var state => (CheckStatus.Skipped, state),
                };
            }
            finally { os.Foreground.Stop(); }
        });
        Check("Exit shortcut and controller can be watched", () =>
        {
            // Without key blocking: a self-test must not take keys away from whoever is at the PC.
            var options = new InputGuardOptions(false, PadButtons.Back | PadButtons.Start, TimeSpan.FromMilliseconds(600), TimeSpan.FromSeconds(3),
                Shortcut.Parse(new FeatureFlags().Get(FeatureFlags.ExitShortcut)));
            os.Input.Start(options);
            try
            {
                var active = os.Input.Active;
                return (active.Contains("hotkey") ? CheckStatus.Pass : CheckStatus.Fail, active.Contains("hotkey") ? string.Join(", ", active)
                    : $"another program holds {options.ExitShortcut}; set {FeatureFlags.ExitShortcut.Name} to a free shortcut");
            }
            finally { os.Input.Stop(); }
        });
        Check("Network state can be read", () => (CheckStatus.Pass, os.Network.IsOnline ? "online" : "offline"));
        Check("Secrets can be stored", () =>
        {
            // A name shaped like the ones in use, dot included: a store that refuses those is of no use.
            const string name = "self-test.check";
            os.Secrets.Set(name, "value");
            var ok = os.Secrets.Get(name) == "value";
            os.Secrets.Delete(name);
            return (ok ? CheckStatus.Pass : CheckStatus.Fail, "");
        });

        using var safety = createSafetyNet(store);
        var armed = false;
        Check("Watchdog starts and answers", () =>
        {
            if (snapshot is null) return (CheckStatus.Skipped, "no snapshot");
            armed = safety.Arm(snapshot);
            return (armed && safety.Heartbeat() ? CheckStatus.Pass : CheckStatus.Fail, "");
        });
        Check("Explorer closes and comes back", () =>
        {
            if (!withExplorer) return (CheckStatus.Skipped, "run again with --with-explorer to try it");
            if (!armed) return (CheckStatus.Skipped, "the Watchdog is not available");
            if (os.Elevated) return (CheckStatus.Skipped, "running as administrator");
            if (os.Shell.State != ShellState.Running) return (CheckStatus.Skipped, "Explorer is not running");
            var closed = safety.CloseShell("auto");
            var gone = os.Shell.State == ShellState.NotRunning;
            var report = safety.Disarm();
            armed = false;
            var back = os.Shell.State == ShellState.Running;
            return (closed.Closed && gone && back && report.Complete ? CheckStatus.Pass : CheckStatus.Fail,
                $"closed with {closed.Method}{(closed.Error is null ? "" : $" ({closed.Error})")}, back: {(back ? "yes" : "NO")}");
        });
        Check("Strict mode's own desktop (optional, experimental)", () =>
        {
            if (os.StrictProbe is not { } probe) return (CheckStatus.Skipped, "not on this system");
            // Showing another desktop is seen as a flicker, so it is only tried when the Explorer test was asked for too.
            var (ok, detail) = probe.Try(show: withExplorer);
            return (ok ? CheckStatus.Pass : CheckStatus.Skipped, ok ? detail : "not available here: " + detail);
        });
        // Whatever happened above, nothing stays armed or changed.
        if (armed || store.Exists) safety.Disarm();
        return _results;
    }
}
