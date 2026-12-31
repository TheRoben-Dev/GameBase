using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using App.Core.Stores;

namespace App.Stores.Manual;

/// <summary>A program the user put on the list themselves.</summary>
public sealed record ManualGame(string Id, string Title, string Program, string? Arguments, string? WorkingDirectory);

/// <summary>
/// An emulator and the folder its games are in. Every file in the folder with one of the endings becomes a
/// game, started as the emulator with the file's path where the arguments say {rom}.
/// </summary>
public sealed record Emulator(string Name, string Program, string Arguments, string Folder, IReadOnlyList<string> Extensions);

/// <summary>A game file found in an emulator's folder.</summary>
public sealed record RomGame(string Id, string Title, string File, Emulator Emulator);

/// <summary>
/// The user's own list, in "manual.json" beside the settings:
/// { "games": [ { "id", "title", "program", "arguments", "workingDirectory" } ],
///   "emulators": [ { "name", "program", "arguments": "-f {rom}", "folder", "extensions": [".iso"] } ] }
/// Games are added from the UI; emulators are written into the file by hand, because a command line is not
/// something to type with a controller. The file is read again whenever it changed.
/// </summary>
public sealed partial class ManualList(string path)
{
    public const int MostGames = 500, MostEmulators = 40, MostRomsPerEmulator = 5000, MaxText = 400;
    private readonly Lock _gate = new();
    private DateTime _readAt;
    private long _readLength = -1;
    private List<ManualGame> _games = [];
    private List<Emulator> _emulators = [];

    public IReadOnlyList<ManualGame> Games { get { lock (_gate) { Load(); return [.. _games]; } } }
    public IReadOnlyList<Emulator> Emulators { get { lock (_gate) { Load(); return [.. _emulators]; } } }

    /// <summary>The id a program gets on the list. The same program with the same arguments is the same game.</summary>
    public static string IdFor(string program, string? arguments) => Hash(program.ToLowerInvariant() + "\n" + (arguments ?? ""));

    private static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];

    /// <returns>The new entry, the one that was already there for this program, or null when it can't be kept.</returns>
    public ManualGame? Add(string title, string program, string? arguments, string? workingDirectory)
    {
        title = Titles.Clean(title);
        if (title.Length is 0 or > 120 || program.Length is 0 or > MaxText || arguments?.Length > MaxText || workingDirectory?.Length > MaxText) return null;
        lock (_gate)
        {
            Load();
            var id = IdFor(program, arguments);
            if (_games.FirstOrDefault(g => g.Id == id) is { } known) return known;
            if (_games.Count >= MostGames) return null;
            var game = new ManualGame(id, title, program, string.IsNullOrWhiteSpace(arguments) ? null : arguments, string.IsNullOrWhiteSpace(workingDirectory) ? null : workingDirectory);
            _games.Add(game);
            return Save() ? game : null;
        }
    }

    public bool Remove(string id)
    {
        lock (_gate)
        {
            Load();
            return _games.RemoveAll(g => g.Id == id) > 0 && Save();
        }
    }

    /// <summary>The game files in every emulator's folder, as they are right now.</summary>
    public IReadOnlyList<RomGame> Roms()
    {
        var roms = new Dictionary<string, RomGame>(StringComparer.Ordinal);
        foreach (var emulator in Emulators)
        {
            try
            {
                if (!File.Exists(emulator.Program) || !Directory.Exists(emulator.Folder)) continue;
                var files = Directory.EnumerateFiles(emulator.Folder, "*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true })
                    .Where(f => emulator.Extensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase)).Take(MostRomsPerEmulator);
                foreach (var file in files)
                {
                    var title = RomTitle(Path.GetFileNameWithoutExtension(file));
                    if (title.Length > 0) roms.TryAdd("rom-" + Hash(emulator.Program.ToLowerInvariant() + "\n" + file.ToLowerInvariant()), new("rom-" + Hash(emulator.Program.ToLowerInvariant() + "\n" + file.ToLowerInvariant()), title, file, emulator));
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return [.. roms.Values];
    }

    [GeneratedRegex(@"\s*[\(\[][^\)\]]*[\)\]]")]
    private static partial Regex Tags();

    /// <summary>A game file's name as a title: "Some_Game (USA) [!]" becomes "Some Game".</summary>
    public static string RomTitle(string fileName) => Titles.Clean(Tags().Replace(fileName.Replace('_', ' '), ""));

    /// <summary>The emulator's arguments with the game file in the place of {rom}. Without that word the file comes last.</summary>
    public static IReadOnlyList<string> RomArguments(Emulator emulator, string file)
    {
        var arguments = Arguments.Split(emulator.Arguments).Select(a => a.Replace("{rom}", file, StringComparison.OrdinalIgnoreCase)).ToList();
        if (!emulator.Arguments.Contains("{rom}", StringComparison.OrdinalIgnoreCase)) arguments.Add(file);
        return arguments;
    }

    private void Load()
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) { (_games, _emulators, _readLength) = ([], [], -1); return; }
            if (info.LastWriteTimeUtc == _readAt && info.Length == _readLength) return;
            (_readAt, _readLength) = (info.LastWriteTimeUtc, info.Length);
            (_games, _emulators) = ([], []);
            if (info.Length > 4_000_000) return;
            var root = JsonNode.Parse(File.ReadAllText(path), documentOptions: new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            foreach (var node in (root?["games"] as JsonArray ?? []).OfType<JsonObject>().Take(MostGames))
            {
                if (Text(node, "program") is not { } program || Titles.Clean(Text(node, "title") ?? NameOf(program)) is not { Length: > 0 } title) continue;
                var arguments = Text(node, "arguments");
                var id = Text(node, "id") is { } given && StoreFolders.IsPlainId(given, 40) ? given : IdFor(program, arguments);
                if (_games.All(g => g.Id != id)) _games.Add(new(id, title, program, arguments, Text(node, "workingDirectory")));
            }
            foreach (var node in (root?["emulators"] as JsonArray ?? []).OfType<JsonObject>().Take(MostEmulators))
            {
                if (Text(node, "program") is not { } program || Text(node, "folder") is not { } folder) continue;
                var extensions = (node["extensions"] as JsonArray ?? []).Select(e => e is JsonValue v && v.TryGetValue<string>(out var text) ? text.Trim() : "")
                    .Where(e => e.Length is > 1 and <= 12).Select(e => e.StartsWith('.') ? e : "." + e).ToList();
                if (extensions.Count == 0) continue;
                _emulators.Add(new(Text(node, "name") ?? NameOf(program), program, Text(node, "arguments") ?? "{rom}", folder, extensions));
            }
        }
        // A file that can't be read, or that someone left half-written, is an empty list until it is whole again.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { (_games, _emulators) = ([], []); }
    }

    // A program's name without its folders and ending, whichever way the slashes lean.
    private static string NameOf(string program) => Path.GetFileNameWithoutExtension(program[(program.LastIndexOfAny(['\\', '/']) + 1)..]);

    private static string? Text(JsonObject node, string name) =>
        node[name] is JsonValue value && value.TryGetValue<string>(out var text) && text.Trim() is { Length: > 0 and <= MaxText } clean ? clean : null;

    private bool Save()
    {
        var games = new JsonArray();
        foreach (var game in _games)
        {
            var o = new JsonObject { ["id"] = game.Id, ["title"] = game.Title, ["program"] = game.Program };
            if (game.Arguments is not null) o["arguments"] = game.Arguments;
            if (game.WorkingDirectory is not null) o["workingDirectory"] = game.WorkingDirectory;
            games.Add(o);
        }
        var emulators = new JsonArray();
        foreach (var e in _emulators)
            emulators.Add(new JsonObject
            {
                ["name"] = e.Name, ["program"] = e.Program, ["arguments"] = e.Arguments, ["folder"] = e.Folder,
                ["extensions"] = new JsonArray([.. e.Extensions.Select(x => (JsonNode)x)]),
            });
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            File.WriteAllText(path + ".new", new JsonObject { ["games"] = games, ["emulators"] = emulators }.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            File.Move(path + ".new", path, overwrite: true);
            var info = new FileInfo(path);
            (_readAt, _readLength) = (info.LastWriteTimeUtc, info.Length);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
