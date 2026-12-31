namespace App.Ui.Logic;

/// <param name="Id">What choosing it does: next, sessionFull, sessionSafe, updatesOn, updatesOff, steamKey, later, done.</param>
public sealed record SetupOption(string Id, string Label);

/// <param name="Id">welcome, desktop, session, updates, steam or done.</param>
public sealed record SetupStep(string Id, string Title, IReadOnlyList<string> Lines, IReadOnlyList<SetupOption> Options);

/// <param name="ExitHoldMs">How long Back and Start are held to leave. 0 where that is switched off or not known.</param>
/// <param name="AskUpdates">This copy can update itself and nobody has answered yet whether it should.</param>
/// <param name="SteamFound">Steam is on this PC.</param>
/// <param name="AskSession">Nobody has chosen yet between the full session and safe mode.</param>
/// <param name="OnlyOpen">The setup was gone through before. Only what is still unanswered is asked.</param>
public sealed record SetupState(string Product, int ExitHoldMs, bool AskUpdates, bool SteamFound, bool SteamConnected, bool SafeMode,
    bool AskSession = false, bool OnlyOpen = false);

/// <summary>
/// The first-time setup, as plain steps. It is short on purpose: what this is, how to get the desktop back, and the
/// two things only the user can decide. Everything in it can be changed later in the settings.
/// </summary>
public static class SetupModel
{
    public static IReadOnlyList<SetupStep> Build(SetupState state)
    {
        var session = new SetupStep("session", "How should a session run?",
        [
            $"The full session is what {state.Product} is made for: Windows' desktop, taskbar and notifications are closed while you play, and put back exactly as they were when you leave.",
            "Safe mode only shows itself over the desktop and changes nothing on the PC. Other windows can still come up over a game.",
            "The full session has run on Windows test machines, but on few real PCs so far. Your choice counts from the next start, and the settings can change it at any time.",
        ], [new("sessionFull", "The full session"), new("sessionSafe", "Safe mode")]);
        // Whoever went through the setup before this question existed is asked this one thing.
        if (state.OnlyOpen) return state.AskSession ? [session] : [];
        var steps = new List<SetupStep>
        {
            new("welcome", $"Welcome to {state.Product}",
            [
                "This turns the PC into a console for as long as you play: your games, a controller, and nothing in between.",
                state.SafeMode ? "This time it runs in safe mode, which shows itself over the desktop and changes nothing on the PC."
                    : "When you leave, the desktop is put back exactly as it was.",
            ], [new("next", "Continue")]),
            new("desktop", "You can always get back to the desktop",
            [
                "On a keyboard: Ctrl + Alt + Backspace.",
                state.ExitHoldMs > 0 ? $"On a controller: hold Back and Start together for {HoldSeconds(state.ExitHoldMs)} seconds."
                    : "On a controller: open the quick menu with Start and choose Leave to the desktop.",
                "Both work from anywhere, in a game too, and even if this program should ever stop answering.",
            ], [new("next", "Understood")]),
        };
        if (state.AskSession) steps.Add(session);
        if (state.AskUpdates)
        {
            steps.Add(new("updates", "Install new versions automatically?",
            [
                $"{state.Product} can ask github.com for a newer version each time it starts and install it after you leave.",
                "Nothing about you or this PC is sent. Without this, nothing ever leaves the PC, and you install new versions yourself.",
            ], [new("updatesOn", "Yes, keep it up to date"), new("updatesOff", "No, never look anything up")]));
        }
        if (state.SteamFound && !state.SteamConnected)
        {
            steps.Add(new("steam", "Connect your Steam account?",
            [
                "The Steam games installed on this PC are already here.",
                "With your own Steam Web API key, the games you own but have not installed, your achievements and your friends show up as well.",
                "The key comes from steamcommunity.com/dev/apikey and is kept encrypted on this PC. This can be done later in the settings.",
            ], [new("steamKey", "Enter the key now"), new("later", "Later")]));
        }
        steps.Add(new("done", "That is all",
        [
            "The shoulder buttons move between Home, the library and the settings.",
            "Everything said here can be changed in the settings.",
        ], [new("done", "Start")]));
        return steps;
    }

    private static string HoldSeconds(int milliseconds) => (milliseconds / 1000.0).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
}
