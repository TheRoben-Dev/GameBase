namespace App.Core.Session;

/// <summary>
/// Decides what happens when the UI's program ends while it is still needed. It is started again, a little later
/// each time. A UI that keeps ending is given up on, because a session without a screen must not go on: the
/// caller then puts the desktop back.
/// </summary>
public sealed class UiRestartPolicy(TimeProvider time, int limit = 5, TimeSpan? period = null, TimeSpan? firstDelay = null, TimeSpan? longestDelay = null)
{
    private readonly TimeSpan _period = period ?? TimeSpan.FromSeconds(60);
    private readonly TimeSpan _first = firstDelay ?? TimeSpan.FromMilliseconds(250);
    private readonly TimeSpan _longest = longestDelay ?? TimeSpan.FromSeconds(4);
    private readonly Queue<DateTimeOffset> _ends = [];

    /// <summary>Ends inside the period that still count.</summary>
    public int Recent
    {
        get
        {
            Forget();
            return _ends.Count;
        }
    }

    /// <summary>Call when the UI ended. Returns how long to wait before starting it again, or null to give up.</summary>
    public TimeSpan? AfterEnd()
    {
        Forget();
        _ends.Enqueue(time.GetUtcNow());
        if (_ends.Count >= limit) return null;
        var delay = _first * Math.Pow(2, _ends.Count - 1);
        return delay < _longest ? delay : _longest;
    }

    // A UI that fails once an hour is restarted every time. Only failures close together add up.
    private void Forget()
    {
        var now = time.GetUtcNow();
        while (_ends.Count > 0 && now - _ends.Peek() > _period) _ends.Dequeue();
    }
}
