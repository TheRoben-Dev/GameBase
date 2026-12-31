using App.Protocol;
using App.Ui.Logic;

namespace App.Ui;

/// <summary>
/// The way to the hidden games: the PIN is asked on the keyboard, the Host checks it, and only then does the
/// library carry those games. The first time, the PIN is chosen instead. Nothing here keeps a PIN.
/// </summary>
/// <param name="write">Opens the keyboard: title, text to start with, what to do with the answer, secret, longest length.</param>
/// <param name="opened">The hidden games are in the library now, or about to arrive.</param>
public sealed class HiddenGames(Context context, Func<string, string, Action<string?>, bool, int, bool> write, Action opened)
{
    /// <summary>True between the right PIN and the next lock.</summary>
    public bool Unlocked { get; private set; }

    /// <summary>The menu's row was pressed.</summary>
    public void Open()
    {
        if (Unlocked) { opened(); return; }
        context.Link.Send(new GetHiddenLock(), reply =>
        {
            if (reply is not HiddenLock state) return;
            if (state.WaitSeconds > 0) context.Toast(PinEntry.Wait(state.WaitSeconds), 6);
            else if (!state.PinSet) Choose(null, "Hidden games: choose a PIN of 4 or 6 digits", Unlock);
            else Ask("PIN for hidden games", Unlock);
        }, reason => context.Toast(PinEntry.Refusal(reason)));
    }

    /// <summary>Chooses another PIN, after the one so far. Without one so far, it is simply chosen.</summary>
    public void ChangePin()
    {
        context.Link.Send(new GetHiddenLock(), reply =>
        {
            if (reply is not HiddenLock state) return;
            if (state.WaitSeconds > 0) context.Toast(PinEntry.Wait(state.WaitSeconds), 6);
            else if (!state.PinSet) Choose(null, "Choose a PIN of 4 or 6 digits", _ => context.Toast("The PIN is set. The menu asks for it under Hidden games.", 6));
            else Ask("The PIN so far", old => Choose(old, "The new PIN, 4 or 6 digits", _ => context.Toast("The PIN was changed.")));
        }, reason => context.Toast(PinEntry.Refusal(reason)));
    }

    /// <summary>Takes the hidden games out of the library again.</summary>
    public void Lock()
    {
        if (!Unlocked) return;
        Unlocked = false;
        context.Link.Send(new LockHidden());
    }

    private void Ask(string title, Action<string> then)
    {
        context.Play(UiSound.MenuOpen);
        write(title, "", pin =>
        {
            if (pin is null) return;
            if (!PinEntry.IsPin(pin)) { context.Toast("A PIN is 4 or 6 digits."); return; }
            then(pin);
        }, true, PinEntry.MaxLength);
    }

    private void Choose(string? old, string title, Action<string> then) => Ask(title, first => Ask("The same PIN once more", second =>
    {
        if (second != first) { context.Toast("The two were not the same. Nothing was changed.", 5); return; }
        context.Link.Send(new SetHiddenPin(old, first), _ => then(first), reason => context.Toast(PinEntry.Refusal(reason), 6));
    }));

    private void Unlock(string pin) => context.Link.Send(new UnlockHidden(pin), reply =>
    {
        if (reply is not HiddenLock { Unlocked: true }) return;
        Unlocked = true;
        opened();
    }, reason => context.Toast(PinEntry.Refusal(reason), 6));
}
