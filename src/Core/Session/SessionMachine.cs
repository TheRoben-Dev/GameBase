namespace App.Core.Session;

public enum SessionState
{
    /// <summary>The normal desktop. Nothing has been changed.</summary>
    Desktop,
    Entering,
    /// <summary>In the session with no game running.</summary>
    Home,
    Launching,
    InGame,
    /// <summary>A game is running, but our UI is in front.</summary>
    Overlay,
    Exiting,
}

public enum SessionTrigger { Enter, Entered, Launch, GameReady, GameEnded, OpenUi, ReturnToGame, Exit, Exited }

/// <summary>The legal state changes. Exit is legal from every state, because the way back to the desktop must never be blocked.</summary>
public static class SessionMachine
{
    public static SessionState? Next(SessionState state, SessionTrigger trigger) => (state, trigger) switch
    {
        (SessionState.Desktop, SessionTrigger.Enter) => SessionState.Entering,
        (SessionState.Entering, SessionTrigger.Entered) => SessionState.Home,
        (SessionState.Home, SessionTrigger.Launch) => SessionState.Launching,
        (SessionState.Launching, SessionTrigger.GameReady) => SessionState.InGame,
        (SessionState.Launching or SessionState.InGame or SessionState.Overlay, SessionTrigger.GameEnded) => SessionState.Home,
        (SessionState.InGame, SessionTrigger.OpenUi) => SessionState.Overlay,
        (SessionState.Overlay, SessionTrigger.ReturnToGame) => SessionState.InGame,
        (SessionState.Exiting, SessionTrigger.Exited) => SessionState.Desktop,
        (_, SessionTrigger.Exit) => SessionState.Exiting,
        _ => null,
    };
}
