using System.Globalization;

namespace App.Ui.Logic;

public enum QuickKind { Action, Volume, Info }

/// <param name="Id">back, close, volume, show:ID, network, leave, power, sleep, restart, shutDown, yes, no.</param>
public sealed record QuickItem(string Id, string Label, string Value = "", QuickKind Kind = QuickKind.Action);

public sealed record QuickAttention(string Id, string Title, string Process);

/// <param name="InGame">Over a running game. Otherwise the menu was opened from the home screen.</param>
/// <param name="Volume">0 to 1, or null where the system's volume can't be reached.</param>
/// <param name="Power">What the Host can do: sleep, restart, shutDown.</param>
public sealed record QuickState(bool InGame, double? Volume, bool Muted, bool Online, IReadOnlyList<QuickAttention> Attention, IReadOnlyList<string> Power);

/// <summary>
/// The quick menu's rows and what pressing them means. It shows only what this PC and this moment offer: no
/// volume row without a sound device, no power rows where the Host has none.
/// </summary>
public sealed class QuickMenuModel
{
    private const double VolumeStep = 0.05;
    private QuickState _state = new(false, null, false, true, [], []);
    private string _selected = "";
    // Until the user moved, the focus belongs on the first row, whatever rows arrive after the menu opened.
    private bool _moved;

    /// <summary>main, power, or the power action that waits for a yes.</summary>
    public string Page { get; private set; } = "main";
    public IReadOnlyList<QuickItem> Items { get; private set; } = [];
    public int Selected
    {
        get
        {
            for (var i = 0; i < Items.Count; i++) if (Items[i].Id == _selected) return i;
            return 0;
        }
    }
    public QuickItem? Focused => Items.Count == 0 ? null : Items[Selected];
    /// <summary>The line above the rows when a question is being asked.</summary>
    public string? Question => Page switch { "restart" => "Restart the PC now?", "shutDown" => "Shut down the PC now?", _ => null };

    public void Reset()
    {
        (Page, _selected, _moved) = ("main", "", false);
        Build();
    }

    public void Update(QuickState state)
    {
        _state = state;
        // A power page whose action the Host no longer offers has nothing to show.
        if (Page != "main" && state.Power.Count == 0) Page = "main";
        Build();
    }

    private void Build()
    {
        var items = new List<QuickItem>();
        if (Page == "power")
        {
            if (_state.Power.Contains("sleep")) items.Add(new("sleep", "Sleep"));
            if (_state.Power.Contains("restart")) items.Add(new("restart", "Restart the PC"));
            if (_state.Power.Contains("shutDown")) items.Add(new("shutDown", "Shut down the PC"));
            items.Add(new("no", "Back"));
        }
        else if (Page != "main")
        {
            // "No" comes first, so that a second press by habit changes nothing.
            items.Add(new("no", "No, go back"));
            items.Add(new("yes", Page == "restart" ? "Yes, restart" : "Yes, shut down", _state.InGame ? "Save your game first" : ""));
        }
        else
        {
            if (_state.InGame)
            {
                items.Add(new("back", "Back to the game"));
                items.Add(new("close", "Close the game"));
            }
            foreach (var window in _state.Attention)
                items.Add(new("show:" + window.Id, "Show: " + (window.Title.Length > 0 ? window.Title : window.Process), window.Title.Length > 0 ? window.Process : "", QuickKind.Action));
            if (_state.Volume is { } volume)
                items.Add(new("volume", "Volume", _state.Muted ? "Muted" : Percent(volume), QuickKind.Volume));
            items.Add(new("network", "Network", _state.Online ? "Connected" : "No connection", QuickKind.Info));
            items.Add(new("leave", "Leave to the desktop", _state.InGame ? "The game keeps running" : ""));
            if (_state.Power.Count > 0) items.Add(new("power", "Power"));
        }
        Items = items;
        if (!_moved || items.All(i => i.Id != _selected)) (_selected, _moved) = (items.Count > 0 ? items[0].Id : "", false);
    }

    /// <returns>False at either end.</returns>
    public bool Move(int delta)
    {
        var next = Math.Clamp(Selected + Math.Sign(delta), 0, Math.Max(0, Items.Count - 1));
        if (next == Selected) return false;
        (_selected, _moved) = (Items[next].Id, true);
        return true;
    }

    /// <summary>Left and right on the volume row.</summary>
    /// <returns>The level to ask the Host for, or null when this row has nothing to adjust or is at its end.</returns>
    public double? Adjust(int direction)
    {
        if (Focused is not { Kind: QuickKind.Volume } || _state.Volume is not { } volume || direction == 0) return null;
        // Whole steps, so that 62 % goes to 65 % and then on in fives, as the volume keys of a TV do.
        var steps = volume / VolumeStep;
        var next = Math.Clamp((direction > 0 ? Math.Floor(steps + 1e-6) + 1 : Math.Ceiling(steps - 1e-6) - 1) * VolumeStep, 0, 1);
        next = Math.Round(next, 2);
        if (Math.Abs(next - volume) < 1e-6 && !(_state.Muted && direction > 0)) return null;
        return next;
    }

    /// <summary>The focused row was chosen.</summary>
    /// <returns>What the caller has to carry out (back, close, show:ID, leave, sleep, restart, shutDown), or null when the menu dealt with it or the row does nothing.</returns>
    public string? Press(out bool handled)
    {
        handled = true;
        switch (Focused)
        {
            case null or { Kind: not QuickKind.Action }:
                handled = false;
                return null;
            case { Id: "power" }:
                (Page, _selected, _moved) = ("power", "", false);
                Build();
                return null;
            case { Id: "restart" or "shutDown" } ask:
                (Page, _selected, _moved) = (ask.Id, "", false);
                Build();
                return null;
            case { Id: "no" }:
                Back();
                return null;
            case { Id: "yes" }:
                var action = Page;
                Reset();
                return action;
            case var item:
                return item.Id;
        }
    }

    /// <returns>False on the first page, where going back means closing the menu.</returns>
    public bool Back()
    {
        if (Page == "main") return false;
        (Page, _selected, _moved) = Page == "power" ? ("main", "power", true) : ("power", Page, true);
        Build();
        return true;
    }

    private static string Percent(double level) => string.Create(CultureInfo.InvariantCulture, $"{Math.Round(level * 100):0} %");
}
