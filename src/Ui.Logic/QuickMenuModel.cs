using System.Globalization;

namespace App.Ui.Logic;

/// <summary>Volume, Brightness and Limit are rows that left and right adjust.</summary>
public enum QuickKind { Action, Volume, Info, Brightness, Limit }

/// <param name="Id">back, close, frames, volume, brightness, limit, show:ID, network, wifi, bluetooth, plans, plan:ID, hidden, leave, power, sleep, restart, shutDown, yes, no.</param>
public sealed record QuickItem(string Id, string Label, string Value = "", QuickKind Kind = QuickKind.Action);

public sealed record QuickAttention(string Id, string Title, string Process);

/// <param name="InGame">Over a running game. Otherwise the menu was opened from the home screen.</param>
/// <param name="Volume">0 to 1, or null where the system's volume can't be reached.</param>
/// <param name="Power">What the Host can do: sleep, restart, shutDown.</param>
/// <param name="Brightness">0 to 1, or null where no screen lets it be set.</param>
/// <param name="Wifi">On or off, or null where there is none to switch.</param>
/// <param name="HiddenGames">The Host keeps hidden games behind a PIN. The row for them is offered from the home screen only.</param>
/// <param name="Plans">The PC's power plans as id and name, one line each; empty where there is nothing to choose.</param>
public sealed record QuickState(bool InGame, double? Volume, bool Muted, bool Online, IReadOnlyList<QuickAttention> Attention, IReadOnlyList<string> Power,
    double? Brightness = null, bool? Wifi = null, bool? Bluetooth = null, IReadOnlyList<(string Id, string Name)>? Plans = null, string? Plan = null,
    double? Fps = null, double? LowFps = null, int? ProcessorLimit = null, bool HiddenGames = false);

/// <summary>
/// The quick menu's rows and what pressing them means. It shows only what this PC and this moment offer: no
/// volume row without a sound device, no power rows where the Host has none.
/// </summary>
public sealed class QuickMenuModel
{
    private const double VolumeStep = 0.05, BrightnessStep = 0.1;
    private QuickState _state = new(false, null, false, true, [], []);
    private string _selected = "";
    // Until the user moved, the focus belongs on the first row, whatever rows arrive after the menu opened.
    private bool _moved;

    /// <summary>main, power, network, plans, or what waits for a yes: restart, shutDown, bluetoothOff.</summary>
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
    public string? Question => Page switch
    {
        "restart" => "Restart the PC now?",
        "shutDown" => "Shut down the PC now?",
        "bluetoothOff" => "Turn Bluetooth off?",
        _ => null,
    };
    /// <summary>What goes under the heading on a page that has something to say.</summary>
    public string? Note => Page switch
    {
        "bluetoothOff" => "A controller or headset connected over Bluetooth stops working until it is on again.",
        "plans" => "A power plan chosen here is in use until you leave to the desktop. Then the one from before is back.",
        _ => null,
    };

    public void Reset()
    {
        (Page, _selected, _moved) = ("main", "", false);
        Build();
    }

    public void Update(QuickState state)
    {
        _state = state;
        // A page whose rows the Host no longer offers has nothing to show.
        if (Page is "power" or "restart" or "shutDown" && state.Power.Count == 0) Page = "main";
        if (Page is "network" or "bluetoothOff" && state is { Wifi: null, Bluetooth: null }) Page = "main";
        if (Page == "bluetoothOff" && state.Bluetooth != true) Page = "network";
        if (Page == "plans" && state.Plans is not { Count: > 1 }) Page = "main";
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
        else if (Page == "network")
        {
            if (_state.Wifi is { } wifi) items.Add(new("wifi", "Wi-Fi", wifi ? "On" : "Off"));
            if (_state.Bluetooth is { } bluetooth) items.Add(new("bluetooth", "Bluetooth", bluetooth ? "On" : "Off"));
            items.Add(new("no", "Back"));
        }
        else if (Page == "plans")
        {
            foreach (var (id, name) in _state.Plans ?? [])
                items.Add(new("plan:" + id, name, string.Equals(id, _state.Plan, StringComparison.OrdinalIgnoreCase) ? "In use" : ""));
            items.Add(new("no", "Back"));
        }
        else if (Page == "bluetoothOff")
        {
            items.Add(new("no", "No, leave it on"));
            items.Add(new("yes", "Yes, turn it off"));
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
            // Only over a game, and only where something measures it.
            if (_state is { InGame: true, Fps: { } fps })
                items.Add(new("frames", "Frame rate", string.Create(CultureInfo.InvariantCulture, $"{Math.Round(fps):0} fps") + (_state.LowFps is { } low ? string.Create(CultureInfo.InvariantCulture, $"  ·  lows {Math.Round(low):0}") : ""), QuickKind.Info));
            if (_state.Volume is { } volume)
                items.Add(new("volume", "Volume", _state.Muted ? "Muted" : Percent(volume), QuickKind.Volume));
            if (_state.Brightness is { } brightness)
                items.Add(new("brightness", "Brightness", Percent(brightness), QuickKind.Brightness));
            // With a radio to switch the row opens them; without one it only says how things are.
            items.Add(new("network", "Network", _state.Online ? "Connected" : "No connection", _state is { Wifi: null, Bluetooth: null } ? QuickKind.Info : QuickKind.Action));
            if (_state.ProcessorLimit is { } limit)
                items.Add(new("limit", "Processor limit", limit >= 100 ? "Off" : string.Create(CultureInfo.InvariantCulture, $"{limit} %"), QuickKind.Limit));
            if (_state.Plans is { Count: > 1 } plans)
                items.Add(new("plans", "Power plan", plans.FirstOrDefault(p => string.Equals(p.Id, _state.Plan, StringComparison.OrdinalIgnoreCase)).Name ?? ""));
            if (_state is { InGame: false, HiddenGames: true }) items.Add(new("hidden", "Hidden games"));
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

    /// <summary>Left and right on the volume row or the brightness row.</summary>
    /// <returns>The level to ask the Host for, or null when this row has nothing to adjust or is at its end.</returns>
    public double? Adjust(int direction)
    {
        var (level, step, least) = Focused?.Kind switch
        {
            QuickKind.Volume => (_state.Volume, VolumeStep, 0.0),
            QuickKind.Brightness => (_state.Brightness, BrightnessStep, 0.0),
            // Half speed is the lowest the Host takes.
            QuickKind.Limit => (_state.ProcessorLimit / 100.0, 0.1, 0.5),
            _ => (null, 0, 0),
        };
        if (level is not { } now || direction == 0) return null;
        // Whole steps, so that 62 % goes to 65 % and then on in fives, as the volume keys of a TV do.
        var steps = now / step;
        var next = Math.Clamp((direction > 0 ? Math.Floor(steps + 1e-6) + 1 : Math.Ceiling(steps - 1e-6) - 1) * step, least, 1);
        next = Math.Round(next, 2);
        if (Math.Abs(next - now) < 1e-6 && !(Focused?.Kind == QuickKind.Volume && _state.Muted && direction > 0)) return null;
        return next;
    }

    /// <summary>The focused row was chosen.</summary>
    /// <returns>What the caller has to carry out (back, close, show:ID, hidden, leave, sleep, restart, shutDown, wifi:on, wifi:off, bluetooth:on, bluetooth:off, plan:ID), or null when the menu dealt with it or the row does nothing.</returns>
    public string? Press(out bool handled)
    {
        handled = true;
        switch (Focused)
        {
            case null or { Kind: not QuickKind.Action }:
                handled = false;
                return null;
            case { Id: "power" or "network" or "plans" } page:
                (Page, _selected, _moved) = (page.Id, "", false);
                Build();
                // The list of plans opens on the one in use.
                if (page.Id == "plans" && Items.FirstOrDefault(i => i.Value.Length > 0) is { } inUse) (_selected, _moved) = (inUse.Id, true);
                return null;
            case { Id: "wifi" }:
                return _state.Wifi == true ? "wifi:off" : "wifi:on";
            case { Id: "bluetooth" } when _state.Bluetooth == true:
                // Off could take the controller with it, so it is asked first.
                (Page, _selected, _moved) = ("bluetoothOff", "", false);
                Build();
                return null;
            case { Id: "bluetooth" }:
                return "bluetooth:on";
            case { Id: "yes" } when Page == "bluetoothOff":
                (Page, _selected, _moved) = ("network", "bluetooth", true);
                Build();
                return "bluetooth:off";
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
        (Page, _selected, _moved) = Page switch
        {
            "power" => ("main", "power", true),
            "network" => ("main", "network", true),
            "plans" => ("main", "plans", true),
            "bluetoothOff" => ("network", "bluetooth", true),
            _ => ("power", Page, true),
        };
        Build();
        return true;
    }

    private static string Percent(double level) => string.Create(CultureInfo.InvariantCulture, $"{Math.Round(level * 100):0} %");
}
