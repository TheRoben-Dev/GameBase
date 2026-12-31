namespace App.Ui.Logic;

/// <summary>
/// Which controller button does what in the UI. Buttons are numbered as the engine numbers them, by where they
/// sit: 0 is the lower face button on every controller. Directions stay on the D-pad and the stick.
/// </summary>
public static class ButtonMap
{
    public const string Accept = "accept", Cancel = "cancel", X = "x", Y = "y", Menu = "menu", Previous = "previous", Next = "next";

    public static IReadOnlyDictionary<string, int> Defaults { get; } = new Dictionary<string, int>
    {
        [Accept] = 0, [Cancel] = 1, [X] = 2, [Y] = 3, [Menu] = 6, [Previous] = 9, [Next] = 10,
    };

    /// <summary>The actions in the order the settings list them, with what they are called there.</summary>
    public static IReadOnlyList<(string Action, string Title)> Actions { get; } =
    [
        (Accept, "Confirm"), (Cancel, "Back"), (X, "Second action"), (Y, "Third action"), (Menu, "Menu"), (Previous, "Section to the left"), (Next, "Section to the right"),
    ];

    /// <summary>A button that may be given a job: not the D-pad, which steers, and not the middle button, which belongs to the system.</summary>
    public static bool CanUse(int button) => button is >= 0 and <= 20 and not (5 or >= 11 and <= 14);

    public static string NameOf(int button) => button switch
    {
        0 => "A", 1 => "B", 2 => "X", 3 => "Y", 4 => "Back", 5 => "Guide", 6 => "Start", 7 => "LS", 8 => "RS", 9 => "LB", 10 => "RB",
        11 => "Up", 12 => "Down", 13 => "Left", 14 => "Right", 15 => "Share", >= 16 and <= 19 => $"P{button - 15}", 20 => "Pad",
        _ => $"Button {button}",
    };

    /// <summary>Reads "accept:1,cancel:0". Whatever is missing or makes no sense keeps its usual button, and no two actions share one.</summary>
    public static IReadOnlyDictionary<string, int> Parse(string text)
    {
        var map = new Dictionary<string, int>(Defaults);
        foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (part.Split(':') is [var action, var number] && Defaults.ContainsKey(action) && int.TryParse(number, out var button) && CanUse(button))
                map = new(Assign(map, action, button));
        }
        return map;
    }

    public static string Format(IReadOnlyDictionary<string, int> map) =>
        string.Join(",", Actions.Where(a => map.TryGetValue(a.Action, out var button) && button != Defaults[a.Action]).Select(a => $"{a.Action}:{map[a.Action]}"));

    /// <summary>Gives an action a button. An action that had that button gets the one this action gives up, so nothing is left without.</summary>
    public static IReadOnlyDictionary<string, int> Assign(IReadOnlyDictionary<string, int> map, string action, int button)
    {
        var next = new Dictionary<string, int>(map);
        if (!Defaults.ContainsKey(action) || !CanUse(button)) return next;
        var old = next[action];
        foreach (var other in next.Keys.Where(k => k != action && next[k] == button).ToList()) next[other] = old;
        next[action] = button;
        return next;
    }
}
