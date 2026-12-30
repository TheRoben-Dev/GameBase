using App.Core.Config;
using App.Core.Platform;

namespace App.Core.Focus;

public enum FocusAction
{
    /// <summary>Leave the window in front.</summary>
    Allow,
    /// <summary>Leave the window in front and tell the UI that the user has something to answer.</summary>
    Surface,
    /// <summary>Put the window behind and give focus back.</summary>
    Correct,
    /// <summary>The window keeps fighting for focus. Stop, and let the user decide.</summary>
    Yield,
}

public sealed record FocusDecision(FocusAction Action, Classification Classification, bool NeedsAttention);

/// <summary>Turns a classified foreground change into an action, with a limit so that two windows can't fight forever.</summary>
public sealed class FocusPolicy(FeatureFlags flags)
{
    private readonly int _limit = flags.GetInt(FeatureFlags.RefocusLimit);
    private readonly TimeSpan _period = flags.GetMs(FeatureFlags.RefocusPeriodMs);
    private readonly bool _enabled = flags.IsOn(FeatureFlags.GuardEnabled);
    // Keyed by process and window class, because a popup may open a new window every time it is pushed away.
    private readonly Dictionary<(int, string), Queue<DateTimeOffset>> _attempts = [];
    private readonly HashSet<(int, string)> _yielded = [];
    private readonly HashSet<WindowHandle> _userAllowed = [];

    /// <summary>The user chose to see this window, so it stays in front from now on.</summary>
    public void Allow(WindowHandle handle) => _userAllowed.Add(handle);

    public void Revoke(WindowHandle handle) => _userAllowed.Remove(handle);

    public bool IsAllowed(WindowHandle handle) => _userAllowed.Contains(handle);

    public void Reset() { _attempts.Clear(); _yielded.Clear(); _userAllowed.Clear(); }

    public FocusDecision Decide(WindowInfo window, Classification classification, DateTimeOffset now)
    {
        if (classification.Class is WindowClass.Own or WindowClass.Game) return new(FocusAction.Allow, classification, false);
        if (_userAllowed.Contains(window.Handle)) return new(FocusAction.Allow, classification, false);
        if (classification.Class == WindowClass.Required) return new(FocusAction.Surface, classification, true);

        var attention = classification.Class == WindowClass.Unknown;
        if (!_enabled) return new(FocusAction.Allow, classification, attention);

        if (!TryConsume(window, now)) return new(FocusAction.Yield, classification, true);
        return new(FocusAction.Correct, classification, attention);
    }

    /// <summary>Counts one refocus attempt against this window. False means the limit is reached and stays reached.</summary>
    public bool TryConsume(WindowInfo window, DateTimeOffset now)
    {
        var key = (window.Pid, window.ClassName);
        if (_yielded.Contains(key)) return false;
        if (!_attempts.TryGetValue(key, out var times)) _attempts[key] = times = new();
        while (times.TryPeek(out var first) && now - first > _period) times.Dequeue();
        if (times.Count >= _limit)
        {
            _yielded.Add(key);
            return false;
        }
        times.Enqueue(now);
        return true;
    }
}
