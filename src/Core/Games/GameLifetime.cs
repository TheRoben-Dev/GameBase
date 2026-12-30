using App.Core.Config;

namespace App.Core.Games;

public enum GamePhase
{
    /// <summary>Launched, but no window yet.</summary>
    Starting,
    /// <summary>Has a real, visible window.</summary>
    Running,
    /// <summary>No sign of life, but it may be restarting itself.</summary>
    ExitPending,
    Exited,
}

/// <param name="HasProcess">A matched game process is alive.</param>
/// <param name="HasWindow">The game has a real, visible window.</param>
/// <param name="SteamRunning">Steam reports this game as running; null when Steam isn't involved.</param>
public readonly record struct GameObservation(bool HasProcess, bool HasWindow, bool? SteamRunning);

/// <summary>Pure decision logic for when a game has started and ended. Driven by observations and timestamps only.</summary>
public sealed class GameLifetime
{
    private readonly string _mode;
    private readonly TimeSpan _grace, _steamStale, _launchTimeout;
    private DateTimeOffset _launchedAt;
    private DateTimeOffset? _lastProcessAt, _lostAt;
    private bool _everAlive, _everWindow;

    public GameLifetime(FeatureFlags flags, DateTimeOffset launchedAt)
    {
        _mode = flags.Get(FeatureFlags.ExitDetection);
        _grace = flags.GetMs(FeatureFlags.ExitGraceMs);
        _steamStale = flags.GetMs(FeatureFlags.SteamStaleMs);
        _launchTimeout = flags.GetMs(FeatureFlags.LaunchTimeoutMs);
        _launchedAt = launchedAt;
    }

    public GamePhase Phase { get; private set; } = GamePhase.Starting;
    /// <summary>True once the launch took too long. The user then chooses what to do.</summary>
    public bool TimedOut { get; private set; }
    /// <summary>The game ended before it ever showed a window.</summary>
    public bool FailedToStart => Phase == GamePhase.Exited && !_everWindow;
    /// <summary>Which signal kept the game alive in the last observation. Logged for diagnosis.</summary>
    public string Evidence { get; private set; } = "none";

    public void KeepWaiting(DateTimeOffset now) => (TimedOut, _launchedAt) = (false, now);

    public GamePhase Observe(GameObservation seen, DateTimeOffset now)
    {
        if (Phase == GamePhase.Exited) return Phase;
        if (seen.HasProcess) _lastProcessAt = now;

        var alive = IsAlive(seen, now);
        if (alive)
        {
            _everAlive = true;
            _lostAt = null;
            _everWindow |= seen.HasWindow;
            Phase = _everWindow ? GamePhase.Running : GamePhase.Starting;
        }
        else if (_everAlive)
        {
            _lostAt ??= now;
            Phase = now - _lostAt >= _grace ? GamePhase.Exited : GamePhase.ExitPending;
        }

        TimedOut = Phase == GamePhase.Starting && now - _launchedAt >= _launchTimeout;
        return Phase;
    }

    private bool IsAlive(GameObservation seen, DateTimeOffset now)
    {
        var steam = seen.SteamRunning == true;
        // RunningAppID can stay set if Steam dies or a sync hangs. Once we have seen real processes end,
        // Steam's word alone is only trusted for a limited time.
        var steamFresh = steam && (_lastProcessAt is null || now - _lastProcessAt < _steamStale);
        var alive = _mode switch
        {
            "process" => seen.HasProcess,
            "steam" when seen.SteamRunning is not null => steam,
            _ => seen.HasProcess || steamFresh,
        };
        Evidence = !alive ? "none" : seen.HasProcess && _mode != "steam" ? "process" : "steam";
        return alive;
    }
}
