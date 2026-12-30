using System.Text.Json;
using System.Text.Json.Nodes;
using App.Core.Diagnostics;
using App.Core.Platform;

namespace App.Core.Safety;

/// <summary>
/// What stands between a session and a stranded user. The session engine changes the shell only through this,
/// so that something outside the Host always knows how to undo it.
/// </summary>
public interface ISafetyNet : IDisposable
{
    /// <summary>Writes the snapshot and confirms that the guard is alive. Nothing may be changed if this fails.</summary>
    bool Arm(SessionSnapshot snapshot);
    /// <summary>True while a restore is owed. Turns false when someone restored the system from outside.</summary>
    bool Armed { get; }
    /// <summary>Tells the guard that the Host is alive. False when the guard itself is gone.</summary>
    bool Heartbeat();
    /// <summary>Replaces a lost guard without touching the snapshot.</summary>
    bool Rearm();
    ShellCloseResult CloseShell(string method);
    /// <summary>Brings the shell back in the middle of a session, for games that need it.</summary>
    bool RestoreShell();
    /// <summary>Restores everything and ends the guard.</summary>
    RestoreReport Disarm();
}

/// <summary>The Host's line to a Watchdog process.</summary>
public interface IWatchdogLink : IDisposable
{
    bool Alive { get; }
    /// <exception cref="IOException">The Watchdog is gone.</exception>
    void Send(string line);
    /// <returns>Null when nothing arrived in time or the Watchdog is gone.</returns>
    string? Receive(TimeSpan timeout);
    void Kill();
}

/// <summary>A safety net backed by a separate Watchdog process, which survives a crash of the Host.</summary>
public sealed class WatchdogSafetyNet(SnapshotStore store, Func<IWatchdogLink> start, PlatformServices os, ILog log) : ISafetyNet
{
    private static readonly TimeSpan Quick = TimeSpan.FromSeconds(5);
    // Closing Explorer waits for it to end, tries a second method and waits again.
    private static readonly TimeSpan Slow = TimeSpan.FromSeconds(60);
    private IWatchdogLink? _link;

    public bool Armed => store.Exists;

    public bool Arm(SessionSnapshot snapshot)
    {
        store.Save(snapshot);
        if (Rearm()) return true;
        // Nothing has been changed yet, so there is nothing to restore.
        store.Delete();
        return false;
    }

    public bool Rearm()
    {
        Drop();
        try
        {
            _link = start();
            if (Ask("ping", Quick) is not null) return true;
        }
        catch (Exception e) { log.Error("watchdog.start-failed", ("error", e)); }
        Drop();
        return false;
    }

    public bool Heartbeat() => Ask("ping", Quick) is not null;

    public ShellCloseResult CloseShell(string method)
    {
        if (Ask("close-shell " + method, Slow) is not { } answer) return new(false, "none", "watchdog-lost");
        return new(answer["closed"]?.GetValue<bool>() ?? false, answer["method"]?.GetValue<string>() ?? "?", answer["error"]?.GetValue<string>());
    }

    public bool RestoreShell() => Ask("restore-shell", Slow) is not null;

    public RestoreReport Disarm()
    {
        RestoreReport? report = null;
        if (Ask("restore", Slow, requireOk: false) is { } answer)
        {
            bool Field(string name) => answer[name]?.GetValue<bool>() ?? false;
            report = new(Field("shell"), Field("display"), Field("power"));
            Ask("bye", Quick);
        }
        Drop();
        // The Watchdog is gone or did not finish. This process can do the same work itself.
        if (report is not { Shell: true } || store.Exists)
            report = SystemRestorer.RestoreAndClear(store, os.Shell, os.Display, os.Power, log);
        return report;
    }

    private JsonNode? Ask(string command, TimeSpan timeout, bool requireOk = true)
    {
        if (_link is not { Alive: true } link) return null;
        try
        {
            // An answer that arrives after its question timed out must not be taken for the next one.
            while (link.Receive(TimeSpan.Zero) is not null) { }
            link.Send(command);
            if (link.Receive(timeout) is not { } line)
            {
                log.Warn("watchdog.no-answer", ("command", command));
                return null;
            }
            var answer = JsonNode.Parse(line);
            return !requireOk || answer?["ok"]?.GetValue<bool>() == true ? answer : null;
        }
        catch (Exception e) when (e is IOException or JsonException or InvalidOperationException or ObjectDisposedException)
        {
            log.Warn("watchdog.link-failed", ("command", command), ("error", e));
            return null;
        }
    }

    private void Drop()
    {
        if (_link is null) return;
        try { _link.Kill(); } catch (Exception e) when (e is InvalidOperationException or IOException) { }
        _link.Dispose();
        _link = null;
    }

    /// <summary>Lets go of the Watchdog without a goodbye. If a restore is still owed, the Watchdog then does it.</summary>
    public void Dispose()
    {
        _link?.Dispose();
        _link = null;
    }
}

/// <summary>
/// A safety net inside the Host. It keeps the snapshot on disk, so a later start can still restore, but it does not
/// survive a crash by itself. Used by the simulator.
/// </summary>
public sealed class DirectSafetyNet(SnapshotStore store, PlatformServices os, ILog log) : ISafetyNet
{
    public bool Arm(SessionSnapshot snapshot) { store.Save(snapshot); return true; }
    public bool Armed => store.Exists;
    public bool Heartbeat() => true;
    public bool Rearm() => true;
    public ShellCloseResult CloseShell(string method) => os.Shell.Close(method);
    public bool RestoreShell() => os.Shell.Restore();
    public RestoreReport Disarm() => SystemRestorer.RestoreAndClear(store, os.Shell, os.Display, os.Power, log);
    public void Dispose() { }
}
