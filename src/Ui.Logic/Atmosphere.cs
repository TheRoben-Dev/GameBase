namespace App.Ui.Logic;

/// <summary>
/// The choices that give the home screen its mood: what moves in the background, whose colors it has, how strong
/// it is, and what is heard while nothing plays. Every name here is what ui.json holds, and every one has a label.
/// </summary>
public static class Atmosphere
{
    public const string Glow = "glow", Pictures = "pictures", GameColors = "game", Off = "off", Music = "music";

    /// <summary>In the order the settings step through them. The number a style has in the shader is its place here.</summary>
    public static readonly IReadOnlyList<(string Id, string Label)> Backdrops =
    [
        (Glow, "Soft light"), ("aurora", "Aurora"), ("stars", "Stars"), ("lights", "Floating lights"),
        ("waves", "Waves"), ("grid", "Grid"), (Pictures, "Your pictures"),
    ];

    public static readonly IReadOnlyList<(string Id, string Label)> Colors =
    [
        (GameColors, "From the game in focus"), ("midnight", "Midnight"), ("ember", "Ember"), ("forest", "Forest"),
        ("violet", "Violet"), ("rose", "Rose"), ("grey", "Grey"),
    ];

    public static readonly IReadOnlyList<(string Id, string Label)> Levels = [("calm", "Calm"), ("normal", "Normal"), ("vivid", "Vivid")];

    public static readonly IReadOnlyList<(string Id, string Label)> Ambiences =
    [
        (Off, "Off"), ("drift", "Drift"), ("deep", "Deep"), ("tide", "Tide"), ("rain", "Rain"), (Music, "Your music"),
    ];

    public static readonly IReadOnlyList<(string Id, string Label)> SoundSets = [("soft", "Soft"), ("glass", "Glass"), ("retro", "Retro")];

    public static string Label(IReadOnlyList<(string Id, string Label)> of, string id) => of.FirstOrDefault(c => c.Id == id).Label ?? of[0].Label;

    /// <summary>The name itself if it is one of the choices, and the first choice otherwise: a file can say anything.</summary>
    public static string Known(IReadOnlyList<(string Id, string Label)> of, string? id) => of.Any(c => c.Id == id) ? id! : of[0].Id;

    /// <summary>The choice after this one, leaving out what cannot be offered on this PC.</summary>
    public static string Next(IReadOnlyList<(string Id, string Label)> of, string id, Func<string, bool>? offered = null)
    {
        var at = Math.Max(0, IndexOf(of, id));
        for (var i = 1; i <= of.Count; i++)
        {
            var next = of[(at + i) % of.Count].Id;
            if (offered is null || offered(next)) return next;
        }
        return of[0].Id;
    }

    public static int IndexOf(IReadOnlyList<(string Id, string Label)> of, string id)
    {
        for (var i = 0; i < of.Count; i++) if (of[i].Id == id) return i;
        return -1;
    }

    /// <summary>The background's number for the shader.</summary>
    public static int StyleOf(string backdrop) => Math.Max(0, IndexOf(Backdrops, backdrop));

    /// <summary>How bright the background is drawn. Calm keeps it nearly dark, vivid lets the colors carry the screen.</summary>
    public static float Strength(string level) => level switch { "calm" => 0.62f, "vivid" => 1.5f, _ => 1f };

    /// <summary>The fixed colors of a theme, or null where the focused game decides.</summary>
    public static Palette? Theme(string colors) => colors switch
    {
        "midnight" => Palette.Neutral,
        "ember" => Hues(14, 38, 0.78f),
        "forest" => Hues(150, 178, 0.62f),
        "violet" => Hues(268, 300, 0.70f),
        "rose" => Hues(338, 8, 0.66f),
        "grey" => new(new(0.035f, 0.037f, 0.042f), new(0.26f, 0.27f, 0.30f), new(0.40f, 0.41f, 0.44f), new(0.82f, 0.84f, 0.88f)),
        _ => null,
    };

    // The same ranges of lightness as a game's own palette, so that text is as readable on a theme as on any cover's colors.
    private static Palette Hues(float first, float second, float saturation) => new(
        Rgb.FromHsl(first + 8, saturation * 0.7f, 0.07f), Rgb.FromHsl(first, saturation, 0.40f),
        Rgb.FromHsl(second, saturation * 0.9f, 0.52f), Rgb.FromHsl(second + 20, 0.85f, 0.72f));

    /// <summary>
    /// Whether the ambient sound belongs on the air: at home and in the menus, never under a game, and not while
    /// one starts or is in front with the quick menu over it. The game's own sound has the room then.
    /// </summary>
    public static bool AmbienceWanted(Stage stage, bool launching) => stage is Stage.Starting or Stage.Home && !launching;
}

/// <summary>The user's own pictures and music, found in two folders of the data folder.</summary>
/// <param name="Pictures">Full paths, sorted by name.</param>
public sealed record MediaFiles(IReadOnlyList<string> Pictures, IReadOnlyList<string> Music)
{
    public static readonly MediaFiles None = new([], []);
    public const string PictureFolder = "backgrounds", MusicFolder = "music";
    private static readonly string[] PictureKinds = [".png", ".jpg", ".jpeg", ".webp"], MusicKinds = [".ogg", ".mp3", ".wav"];
    /// <summary>More than this many files are not looked at. A folder of thousands should not slow the start.</summary>
    public const int Most = 200;

    /// <summary>Makes both folders if they are missing, so that there is a place to put files, and lists what is in them.</summary>
    public static MediaFiles Scan(string dataFolder)
    {
        return new(List(Path.Combine(dataFolder, PictureFolder), PictureKinds), List(Path.Combine(dataFolder, MusicFolder), MusicKinds));

        static IReadOnlyList<string> List(string folder, string[] kinds)
        {
            try
            {
                Directory.CreateDirectory(folder);
                return [.. Directory.EnumerateFiles(folder).Where(f => kinds.Contains(Path.GetExtension(f).ToLowerInvariant()))
                    .OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase).Take(Most)];
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException) { return []; }
        }
    }
}

/// <summary>Which of the user's pictures is shown, and when the next one comes. One picture simply stays.</summary>
public sealed class PictureShow(double secondsEach = 60)
{
    private double _shownFor;

    public int Index { get; private set; }

    /// <returns>True in the step in which the next picture is due.</returns>
    public bool Step(double dt, int count)
    {
        if (count <= 0) { (Index, _shownFor) = (0, 0); return false; }
        if (Index >= count) { (Index, _shownFor) = (0, 0); return true; }
        if (count == 1) return false;
        if ((_shownFor += dt) < secondsEach) return false;
        (_shownFor, Index) = (0, (Index + 1) % count);
        return true;
    }
}

/// <summary>The order in which the user's music plays: every piece once, in an order of chance, then again in another.</summary>
public sealed class Shuffle(uint seed)
{
    private Lcg _random = new(seed);
    private int[] _order = [];
    private int _at;

    public int Next(int count)
    {
        if (count <= 0) return -1;
        if (_order.Length != count || _at >= count)
        {
            var last = _order.Length == count && count > 1 ? _order[^1] : -1;
            _order = [.. Enumerable.Range(0, count)];
            for (var i = count - 1; i > 0; i--)
            {
                var j = (int)(_random.Next() * (i + 1));
                (_order[i], _order[j]) = (_order[j], _order[i]);
            }
            // The piece that just ended does not open the next round.
            if (_order[0] == last) (_order[0], _order[^1]) = (_order[^1], _order[0]);
            _at = 0;
        }
        return _order[_at++];
    }
}
