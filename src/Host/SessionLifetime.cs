using App.Core.Session;

namespace App.Host;

/// <summary>
/// Tells the Host, from the states a session goes through, when the session began and when it is over. It is over
/// when the desktop is back after it had begun, and at no other moment: a game starting, running and ending, and
/// the menu over a game, are the session going on.
/// </summary>
internal sealed class SessionLifetime(Action began, Action over)
{
    private int _entered;

    public bool Entered => Volatile.Read(ref _entered) != 0;

    public void Observe(SessionState state)
    {
        if (state != SessionState.Desktop)
        {
            if (Interlocked.Exchange(ref _entered, 1) == 0) began();
        }
        else if (Entered) over();
    }
}
