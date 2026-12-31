using System.Globalization;

namespace App.Ui.Logic;

/// <summary>Volume, Brightness and Limit are rows that left and right adjust.</summary>
public enum QuickKind { Action, Volume, Info, Brightness, Limit }

/// <param name="Id">back, close, frames, volume, brightness, limit, show:ID, wifi, bluetooth, plans, plan:ID, sleep, restart, shutDown, yes, no.</param>
public sealed record QuickItem(string Id, string Label, string Value = "", QuickKind Kind = QuickKind.Action);

/// <summary>What a tile of the bar is drawn with.</summary>
public enum QuickIcon { Game, Windows, Sound, Screen, Network, Performance, Hidden, Leave, Power }

/// <summary>One tile of the bar along the bottom.</summary>
/// <param name="Id">game, windows, sound, screen, network, performance, hidden, leave, power.</param>
/// <param name="Value">What it says at a glance, such as the volume. Empty where there is nothing to say.</param>
/// <param name="Opens">It has a panel of rows. Otherwise pressing it acts at once, or it only tells (<paramref name="Acts"/>).</param>
/// <param name="Alert">Something behind it waits for the user.</param>
public sealed record QuickTile(string Id, string Label, string Value, QuickIcon Icon, bool Opens, bool Acts = false, bool Alert = false);

public sealed record QuickAttention(string Id, string Title, string Process);

/// <param name="InGame">Over a running game. Otherwise the menu was opened from the home screen.</param>
/// <param name="Volume">0 to 1, or null where the system's volume can't be reached.</param>
/// <param name="Power">What the Host can do: sleep, restart, shutDown.</param>
/// <param name="Brightness">0 to 1, or null where no screen lets it be set.</param>
/// <param name="Wifi">On or off, or null where there is none to switch.</param>
/// <param name="HiddenGames">There are hidden games to look at. The tile for them is only on the menu opened from the home screen.</param>
/// <param name="Plans">The PC's power plans as id and name, one line each; empty where there is nothing to choose.</param>
public sealed record QuickState(bool InGame, double? Volume, bool Muted, bool Online, IReadOnlyList<QuickAttention> Attention, IReadOnlyList<string> Power,
    double? Brightness = null, bool? Wifi = null, bool? Bluetooth = null, IReadOnlyList<(string Id, string Name)>? Plans = null, string? Plan = null,
    double? Fps = null, double? LowFps = null, int? ProcessorLimit = null, bool HiddenGames = false);

/// <summary>
/// The quick menu: a bar of tiles along the bottom, and above the chosen tile a panel with its rows. It shows only
/// what this PC and this moment offer: no sound tile without a sound device, no power tile where the Host has none.
/// Left and right walk the bar, accept or up opens a tile's panel, back closes the panel and then the menu.
/// </summary>
public sealed class QuickMenuModel
{
    public const string Bar = "bar";
    private const double VolumeStep = 0.05, BrightnessStep = 0.1;
    private QuickState _state = new(false, null, false, true, [], []);
    private string _tile = "", _selected = "";
    // Until the user moved, the focus belongs on the first tile or row, whatever arrives after the menu opened.
    private bool _tileMoved, _moved;

    /// <summary>bar, a tile's panel (game, windows, sound, screen, network, performance, power), plans, or what waits for a yes: restart, shutDown, bluetoothOff.</summary>
    public string Page { get; private set; } = Bar;
    public bool OnBar => Page == Bar;
    public IReadOnlyList<QuickTile> Tiles { get; private set; } = [];
    /// <summary>The rows of the open panel. Empty on the bar.</summary>
    public IReadOnlyList<QuickItem> Items { get; private set; } = [];
    public int Tile
    {
        get
        {
            for (var i = 0; i < Tiles.Count; i++) if (Tiles[i].Id == _tile) return i;
            return 0;
        }
    }
    public QuickTile? FocusedTile => Tiles.Count == 0 ? null : Tiles[Tile];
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
    /// <summary>What a panel that has something to say says under its heading.</summary>
    public string? Note => Page switch
    {
        "bluetoothOff" => "A controller or headset connected over Bluetooth stops working until it is on again.",
        "plans" => "A power plan chosen here is in use until you leave to the desktop. Then the one from before is back.",
        "restart" or "shutDown" when _state.InGame => "Save your game first.",
        "windows" => "These windows opened behind the game and wait for you.",
        _ => null,
    };
    /// <summary>The open panel's heading: its question, or the name of what it holds.</summary>
    public string Heading => Question ?? Page switch
    {
        "plans" => "Power plan",
        Bar => "",
        _ => Tiles.FirstOrDefault(t => t.Id == Page)?.Label ?? "",
    };

    public void Reset()
    {
        (Page, _tile, _tileMoved, _selected, _moved) = (Bar, "", false, "", false);
        Build();
    }

    public void Update(QuickState state)
    {
        _state = state;
        Build();
    }

    /// <summary>The tile a page belongs to.</summary>
    private static string Root(string page) => page switch
    {
        "plans" => "performance",
        "bluetoothOff" => "network",
        "restart" or "shutDown" => "power",
        _ => page,
    };

    private void Build()
    {
        Tiles = BuildTiles();
        if (!_tileMoved || Tiles.All(t => t.Id != _tile)) (_tile, _tileMoved) = (Tiles.Count > 0 ? Tiles[0].Id : "", false);
        // A page whose tile the Host no longer offers has nothing to show.
        if (!OnBar && Tiles.FirstOrDefault(t => t.Id == Root(Page)) is not { Opens: true }) Page = Bar;
        if (Page == "bluetoothOff" && _state.Bluetooth != true) Page = "network";
        if (Page == "plans" && _state.Plans is not { Count: > 1 }) Page = "performance";
        // An open panel keeps its tile under it, also when tiles came or went meanwhile.
        if (!OnBar) (_tile, _tileMoved) = (Root(Page), true);

        var items = new List<QuickItem>();
        switch (Page)
        {
            case Bar:
                break;
            case "game":
                items.Add(new("back", "Back to the game"));
                items.Add(new("close", "Close the game"));
                break;
            case "windows":
                foreach (var window in _state.Attention)
                    items.Add(new("show:" + window.Id, window.Title.Length > 0 ? window.Title : window.Process, window.Title.Length > 0 ? window.Process : ""));
                break;
            case "sound":
                items.Add(new("volume", "Volume", _state.Muted ? "Muted" : Percent(_state.Volume ?? 0), QuickKind.Volume));
                break;
            case "screen":
                items.Add(new("brightness", "Brightness", Percent(_state.Brightness ?? 0), QuickKind.Brightness));
                break;
            case "network":
                if (_state.Wifi is { } wifi) items.Add(new("wifi", "Wi-Fi", wifi ? "On" : "Off"));
                if (_state.Bluetooth is { } bluetooth) items.Add(new("bluetooth", "Bluetooth", bluetooth ? "On" : "Off"));
                items.Add(new("online", "Internet", _state.Online ? "Connected" : "No connection", QuickKind.Info));
                break;
            case "performance":
                // Only over a game, and only where something measures it.
                if (Frames() is { } frames) items.Add(new("frames", "Frame rate", frames, QuickKind.Info));
                if (_state.ProcessorLimit is { } limit)
                    items.Add(new("limit", "Processor limit", LimitText(limit), QuickKind.Limit));
                if (_state.Plans is { Count: > 1 })
                    items.Add(new("plans", "Power plan", PlanName()));
                break;
            case "plans":
                foreach (var (id, name) in _state.Plans ?? [])
                    items.Add(new("plan:" + id, name, string.Equals(id, _state.Plan, StringComparison.OrdinalIgnoreCase) ? "In use" : ""));
                break;
            case "power":
                if (_state.Power.Contains("sleep")) items.Add(new("sleep", "Sleep"));
                if (_state.Power.Contains("restart")) items.Add(new("restart", "Restart the PC"));
                if (_state.Power.Contains("shutDown")) items.Add(new("shutDown", "Shut down the PC"));
                break;
            case "bluetoothOff":
                items.Add(new("no", "No, leave it on"));
                items.Add(new("yes", "Yes, turn it off"));
                break;
            default:
                // "No" comes first, so that a second press by habit changes nothing.
                items.Add(new("no", "No, go back"));
                items.Add(new("yes", Page == "restart" ? "Yes, restart" : "Yes, shut down"));
                break;
        }
        Items = items;
        if (!_moved || items.All(i => i.Id != _selected))
            // A row that only tells is not where the focus starts when there is one that does something.
            (_selected, _moved) = ((items.FirstOrDefault(i => i.Kind != QuickKind.Info) ?? items.FirstOrDefault())?.Id ?? "", false);
    }

    private List<QuickTile> BuildTiles()
    {
        var tiles = new List<QuickTile>();
        // A window that waits is most likely why the menu was opened, so it comes first.
        if (_state.Attention.Count > 0)
            tiles.Add(new("windows", "Waiting windows", _state.Attention.Count.ToString(CultureInfo.InvariantCulture), QuickIcon.Windows, true, Alert: true));
        if (_state.InGame) tiles.Add(new("game", "Game", "", QuickIcon.Game, true));
        if (_state.Volume is { } volume) tiles.Add(new("sound", "Sound", _state.Muted ? "Muted" : Percent(volume), QuickIcon.Sound, true));
        if (_state.Brightness is { } brightness) tiles.Add(new("screen", "Brightness", Percent(brightness), QuickIcon.Screen, true));
        // With a radio to switch the tile opens them; without one it only says how things are.
        tiles.Add(new("network", "Network", _state.Online ? "Connected" : "No connection", QuickIcon.Network, _state is not { Wifi: null, Bluetooth: null }));
        if (Frames() is not null || _state.ProcessorLimit is not null || _state.Plans is { Count: > 1 })
            tiles.Add(new("performance", "Performance", Frames(false) ?? (_state.ProcessorLimit is { } limit and < 100 ? LimitText(limit) : PlanName()), QuickIcon.Performance, true));
        if (_state is { InGame: false, HiddenGames: true }) tiles.Add(new("hidden", "Hidden games", "", QuickIcon.Hidden, false, Acts: true));
        tiles.Add(new("leave", "Leave to the desktop", _state.InGame ? "The game keeps running" : "", QuickIcon.Leave, false, Acts: true));
        if (_state.Power.Count > 0) tiles.Add(new("power", "Power", "", QuickIcon.Power, true));
        return tiles;
    }

    private string? Frames(bool lows = true) => _state is { InGame: true, Fps: { } fps }
        ? string.Create(CultureInfo.InvariantCulture, $"{Math.Round(fps):0} fps") + (lows && _state.LowFps is { } low ? string.Create(CultureInfo.InvariantCulture, $"  ·  lows {Math.Round(low):0}") : "")
        : null;

    private static string LimitText(int limit) => limit >= 100 ? "Off" : string.Create(CultureInfo.InvariantCulture, $"{limit} %");

    private string PlanName() => (_state.Plans ?? []).FirstOrDefault(p => string.Equals(p.Id, _state.Plan, StringComparison.OrdinalIgnoreCase)).Name ?? "";

    /// <summary>Left and right on the bar.</summary>
    /// <returns>False at either end, and in a panel, where left and right adjust a row.</returns>
    public bool MoveTile(int delta)
    {
        if (!OnBar) return false;
        var next = Math.Clamp(Tile + Math.Sign(delta), 0, Math.Max(0, Tiles.Count - 1));
        if (next == Tile) return false;
        (_tile, _tileMoved) = (Tiles[next].Id, true);
        return true;
    }

    /// <summary>Up and down: through the rows of a panel. On the bar, up opens the tile's panel, which lies above it.</summary>
    /// <returns>False where there is nowhere to go.</returns>
    public bool Move(int delta)
    {
        if (OnBar) return delta < 0 && FocusedTile is { Opens: true } && Open();
        var next = Math.Clamp(Selected + Math.Sign(delta), 0, Math.Max(0, Items.Count - 1));
        if (next == Selected) return false;
        (_selected, _moved) = (Items[next].Id, true);
        return true;
    }

    private bool Open()
    {
        (Page, _tileMoved) = (_tile, true);
        Go(Page);
        return true;
    }

    private void Go(string page, string selected = "")
    {
        (Page, _selected, _moved) = (page, selected, selected.Length > 0);
        Build();
    }

    /// <summary>Left and right on the volume row, the brightness row or the limit row.</summary>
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

    /// <summary>The focused level from 0 to 1 where the focused row is one that left and right adjust, for drawing it as a track.</summary>
    public double? Level(QuickItem item) => item.Kind switch
    {
        QuickKind.Volume => _state.Muted ? 0 : _state.Volume,
        QuickKind.Brightness => _state.Brightness,
        QuickKind.Limit => _state.ProcessorLimit is { } limit ? (limit - 50) / 50.0 : null,
        _ => null,
    };

    /// <summary>The focused tile or row was chosen.</summary>
    /// <returns>What the caller has to carry out (back, close, show:ID, leave, hidden, sleep, restart, shutDown, wifi:on, wifi:off, bluetooth:on, bluetooth:off, plan:ID), or null when the menu dealt with it or there is nothing to do.</returns>
    public string? Press(out bool handled)
    {
        handled = true;
        if (OnBar)
        {
            switch (FocusedTile)
            {
                case { Opens: true }:
                    Open();
                    return null;
                case { Acts: true } tile:
                    return tile.Id;
                default:
                    handled = false;
                    return null;
            }
        }
        switch (Focused)
        {
            case null or { Kind: not QuickKind.Action }:
                handled = false;
                return null;
            case { Id: "plans" }:
                Go("plans");
                // The list of plans opens on the one in use.
                if (Items.FirstOrDefault(i => i.Value.Length > 0) is { } inUse) (_selected, _moved) = (inUse.Id, true);
                return null;
            case { Id: "wifi" }:
                return _state.Wifi == true ? "wifi:off" : "wifi:on";
            case { Id: "bluetooth" } when _state.Bluetooth == true:
                // Off could take the controller with it, so it is asked first.
                Go("bluetoothOff");
                return null;
            case { Id: "bluetooth" }:
                return "bluetooth:on";
            case { Id: "yes" } when Page == "bluetoothOff":
                Go("network", "bluetooth");
                return "bluetooth:off";
            case { Id: "restart" or "shutDown" } ask:
                Go(ask.Id);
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

    /// <returns>False on the bar, where going back means closing the menu.</returns>
    public bool Back()
    {
        switch (Page)
        {
            case Bar: return false;
            case "plans": Go("performance", "plans"); break;
            case "bluetoothOff": Go("network", "bluetooth"); break;
            case "restart" or "shutDown": Go("power", Page); break;
            default: Go(Bar); break;
        }
        return true;
    }

    private static string Percent(double level) => string.Create(CultureInfo.InvariantCulture, $"{Math.Round(level * 100):0} %");
}
