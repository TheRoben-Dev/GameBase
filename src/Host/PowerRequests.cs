using App.Core.Diagnostics;
using App.Core.Platform;

namespace App.Host;

/// <summary>
/// Sleep, restart and shut down, asked for from the quick menu. Sleep happens at once: the PC wakes up where it
/// was. Restarting and shutting down first end the session, and happen only when the Host is about to end with
/// the desktop back, so that the PC comes up again exactly as the user left it.
/// </summary>
public sealed class PowerRequests(IPowerController power, Action endSession, ILog log)
{
    private readonly Lock _gate = new();
    private PowerAction? _waiting;

    /// <summary>The restart or shutdown that waits for the session to end.</summary>
    public PowerAction? Waiting
    {
        get { lock (_gate) return _waiting; }
    }

    public bool Ask(PowerAction action)
    {
        if (action == PowerAction.Sleep) return Perform(action);
        lock (_gate) _waiting = action;
        endSession();
        return true;
    }

    /// <summary>Called once, as the last thing the Host does.</summary>
    public void CarryOut(bool desktopBack)
    {
        if (Waiting is not { } action) return;
        log.Info("system.power", ("action", action), ("desktopBack", desktopBack));
        Perform(action);
    }

    private bool Perform(PowerAction action)
    {
        try
        {
            power.Perform(action);
            return true;
        }
        catch (Exception e)
        {
            log.Error("system.power-failed", ("action", action), ("error", e));
            return false;
        }
    }
}
