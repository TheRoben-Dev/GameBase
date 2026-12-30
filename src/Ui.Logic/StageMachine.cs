namespace App.Ui.Logic;

/// <summary>What the UI is showing, as one of a few stages. The Host's session state decides it.</summary>
public enum Stage
{
    /// <summary>No session yet: the UI has connected and asked the Host to enter.</summary>
    Starting,
    Home,
    /// <summary>The splash is up and the game is starting.</summary>
    Launching,
    /// <summary>The game has the screen. The UI is behind it and does nothing.</summary>
    InGame,
    /// <summary>The UI is over a running game.</summary>
    QuickMenu,
    /// <summary>The session is ending or has ended. The UI closes.</summary>
    Leaving,
}

public readonly record struct StageChange(Stage From, Stage To, string? GameId)
{
    public bool Changed => From != To;
    /// <summary>The game is gone and the home screen is back: the launch motion runs in reverse.</summary>
    public bool ReturnedHome => To == Stage.Home && From is Stage.Launching or Stage.InGame or Stage.QuickMenu;
}

/// <summary>Follows the Host's session state. The UI never decides the stage by itself, so it can't disagree with the Host.</summary>
public sealed class StageMachine
{
    private bool _entered;

    public Stage Stage { get; private set; } = Stage.Starting;
    /// <summary>The game of the current or the last launch. Kept after it ends, because the return motion needs it.</summary>
    public string? GameId { get; private set; }

    /// <param name="state">The protocol's session state: desktop, entering, home, launching, inGame, overlay or exiting.</param>
    public StageChange Apply(string state, string? gameId)
    {
        var from = Stage;
        if (gameId is not null) GameId = gameId;
        if (state is not ("desktop" or "entering")) _entered = true;
        Stage = state switch
        {
            "home" => Stage.Home,
            "launching" => Stage.Launching,
            "inGame" => Stage.InGame,
            "overlay" => Stage.QuickMenu,
            "exiting" => Stage.Leaving,
            // "desktop" before the session has started is where every UI begins. After it, the session is over.
            "desktop" => _entered ? Stage.Leaving : Stage.Starting,
            "entering" => Stage.Starting,
            _ => Stage,
        };
        return new(from, Stage, GameId);
    }
}
