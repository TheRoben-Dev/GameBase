using System.Text.Json;
using System.Text.Json.Nodes;

namespace App.Ui.Logic;

/// <summary>What the user can change about how the UI looks, moves and sounds. Stored as ui.json in the data folder.</summary>
public sealed record UiSettings
{
    /// <summary>Movement becomes short crossfades. For people whom large motion on a big screen makes unwell.</summary>
    public bool ReducedMotion { get; init; }
    /// <summary>Multiplies every text size. 1 is tuned for a TV seen from the couch.</summary>
    public float TextScale { get; init; } = 1f;
    /// <summary>Volume of the UI's own sounds, 0 to 1. Games are not affected.</summary>
    public float UiVolume { get; init; } = 0.7f;
    public bool Haptics { get; init; } = true;
    /// <summary>What moves behind the home screen: one of <see cref="Atmosphere.Backdrops"/>.</summary>
    public string Backdrop { get; init; } = Atmosphere.Glow;
    /// <summary>Whose colors the background has: the focused game's, or one of the fixed themes in <see cref="Atmosphere.Colors"/>.</summary>
    public string Colors { get; init; } = Atmosphere.GameColors;
    /// <summary>How strong the background is: one of <see cref="Atmosphere.Levels"/>.</summary>
    public string BackdropLevel { get; init; } = "normal";
    /// <summary>What is heard at home while nothing plays: one of <see cref="Atmosphere.Ambiences"/>.</summary>
    public string Ambience { get; init; } = "drift";
    /// <summary>Volume of the ambient sound, 0 to 1. Apart from the UI's short sounds, so either can be had without the other.</summary>
    public float AmbienceVolume { get; init; } = 0.4f;
    /// <summary>The style of the UI's short sounds: one of <see cref="Atmosphere.SoundSets"/>.</summary>
    public string SoundSet { get; init; } = "soft";
    /// <summary>"auto" picks a larger scale on handheld-sized screens. A number forces one.</summary>
    public string Scale { get; init; } = "auto";
    /// <summary>Controller buttons that differ from the usual ones, as <see cref="ButtonMap"/> writes them. Empty means none do.</summary>
    public string Buttons { get; init; } = "";
    /// <summary>The first-time setup was seen to its end.</summary>
    public bool SetupDone { get; init; }
    /// <summary>The setup was seen in the demo. Kept apart, so that the demo never answers for the real first start.</summary>
    public bool DemoSetupDone { get; init; }

    /// <summary>A missing or damaged file gives the defaults. Values outside their range are pulled back into it.</summary>
    public static UiSettings Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return new();
            return Parse(File.ReadAllText(path));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new(); }
    }

    public static UiSettings Parse(string json)
    {
        try
        {
            var options = new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
            if (JsonNode.Parse(json, documentOptions: options) is not JsonObject o) return new();
            var defaults = new UiSettings();
            return new()
            {
                ReducedMotion = Read(o, "reducedMotion", defaults.ReducedMotion),
                TextScale = Math.Clamp(Read(o, "textScale", defaults.TextScale), 0.85f, 1.6f),
                UiVolume = Math.Clamp(Read(o, "uiVolume", defaults.UiVolume), 0f, 1f),
                Haptics = Read(o, "haptics", defaults.Haptics),
                Backdrop = Atmosphere.Known(Atmosphere.Backdrops, Read(o, "backdrop", defaults.Backdrop)),
                Colors = Atmosphere.Known(Atmosphere.Colors, Read(o, "colors", defaults.Colors)),
                BackdropLevel = Atmosphere.Levels.Any(l => l.Id == Read(o, "backdropLevel", "")) ? Read(o, "backdropLevel", "") : defaults.BackdropLevel,
                Ambience = Atmosphere.Ambiences.Any(a => a.Id == Read(o, "ambience", "")) ? Read(o, "ambience", "") : defaults.Ambience,
                AmbienceVolume = Math.Clamp(Read(o, "ambienceVolume", defaults.AmbienceVolume), 0f, 1f),
                SoundSet = Atmosphere.Known(Atmosphere.SoundSets, Read(o, "soundSet", defaults.SoundSet)),
                Scale = Read(o, "scale", defaults.Scale),
                Buttons = ButtonMap.Format(ButtonMap.Parse(o["buttons"] is JsonObject buttons
                    ? string.Join(",", buttons.Where(b => b.Value is JsonValue v && v.TryGetValue<int>(out _)).Select(b => $"{b.Key}:{b.Value}")) : "")),
                SetupDone = Read(o, "setupDone", defaults.SetupDone),
                DemoSetupDone = Read(o, "demoSetupDone", defaults.DemoSetupDone),
            };
        }
        catch (JsonException) { return new(); }
    }

    public string ToJson()
    {
        var buttons = new JsonObject();
        foreach (var (action, button) in ButtonMap.Parse(Buttons).Where(b => ButtonMap.Defaults[b.Key] != b.Value)) buttons[action] = button;
        var o = new JsonObject
        {
            ["reducedMotion"] = ReducedMotion, ["textScale"] = MathF.Round(TextScale, 2), ["uiVolume"] = MathF.Round(UiVolume, 2), ["haptics"] = Haptics,
            ["backdrop"] = Backdrop, ["colors"] = Colors, ["backdropLevel"] = BackdropLevel,
            ["ambience"] = Ambience, ["ambienceVolume"] = MathF.Round(AmbienceVolume, 2), ["soundSet"] = SoundSet,
            ["scale"] = Scale, ["buttons"] = buttons, ["setupDone"] = SetupDone, ["demoSetupDone"] = DemoSetupDone,
        };
        return o.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>Written beside the file and moved over it, so a crash can't leave half a file.</summary>
    /// <returns>False when the file could not be written. The settings then hold until the program ends.</returns>
    public bool Save(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            File.WriteAllText(path + ".new", ToJson());
            File.Move(path + ".new", path, overwrite: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    private static T Read<T>(JsonObject o, string name, T fallback)
    {
        try { return o[name] is JsonValue v && v.TryGetValue<T>(out var value) ? value : fallback; }
        catch (InvalidOperationException) { return fallback; }
    }
}

/// <summary>
/// The layout is designed in units, 1080 of which are the height of a 16:9 screen, and the engine scales units to
/// pixels. This adds the one thing resolution alone can't tell: how large the screen is in the hand or on the wall.
/// </summary>
public static class LayoutScale
{
    /// <param name="dpi">Dots per inch as the system reports them. 0 or nonsense when it doesn't know.</param>
    /// <returns>The factor by which everything is drawn larger than on a TV or monitor.</returns>
    public static float For(int heightPixels, int dpi, UiSettings settings)
    {
        if (float.TryParse(settings.Scale, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var forced))
            return Math.Clamp(forced, 0.75f, 2f);
        // Systems report 72 or 96 when they don't know the real density, so those say nothing about the screen's size.
        if (dpi is <= 100 or > 600 || heightPixels <= 0) return 1f;
        var heightInches = (float)heightPixels / dpi;
        // A handheld's screen is about 4 inches high and held at arm's length. Monitors start around 10.
        return heightInches < 6f ? 1.3f : 1f;
    }
}
