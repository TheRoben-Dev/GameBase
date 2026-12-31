using System.Text.Json;
using System.Text.RegularExpressions;
using App.Core.Stores;

namespace App.Stores.Gog;

/// <summary>How a GOG game starts, from the file GOG's installer leaves in the game's folder.</summary>
public sealed record GogPlayTask(string Program, IReadOnlyList<string> Arguments, string? WorkingDirectory);

public sealed record GogInstalled(string Id, string Title, string Folder, GogPlayTask Task);

/// <summary>
/// Installed GOG games, with or without GOG Galaxy. GOG's installers enter each game into Windows' list of
/// installed programs under "<id>_is1" and leave a "goggame-<id>.info" file in its folder, which names the
/// program to start. The same two sources Playnite's GOG plugin reads (MIT, see THIRD_PARTY_NOTICES.md).
/// </summary>
public static partial class GogFiles
{
    [GeneratedRegex(@"^(\d{1,20})_is1$")]
    private static partial Regex GameKey();

    public static IReadOnlyList<GogInstalled> Installed(IEnumerable<InstalledProgram> programs)
    {
        var games = new Dictionary<string, GogInstalled>(StringComparer.Ordinal);
        foreach (var program in programs)
        {
            if (program.Publisher != "GOG.com" || GameKey().Match(program.Key) is not { Success: true } match) continue;
            if (!StoreFolders.Exists(program.InstallLocation)) continue;
            var id = match.Groups[1].Value;
            if (ReadInfo(id, program.InstallLocation!, program.Name) is { } game) games.TryAdd(id, game);
        }
        return [.. games.Values];
    }

    /// <summary>Null for add-ons (they name another game as their root, or have nothing to start) and for unreadable files.</summary>
    public static GogInstalled? ReadInfo(string id, string folder, string fallbackTitle)
    {
        try
        {
            var file = Path.Combine(folder, $"goggame-{id}.info");
            if (!File.Exists(file) || new FileInfo(file).Length > 1_000_000) return null;
            using var document = JsonDocument.Parse(File.ReadAllText(file), new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (Text(root, "rootGameId") is { Length: > 0 } rootId && rootId != id) return null;
            if (!root.TryGetProperty("playTasks", out var tasks) || tasks.ValueKind != JsonValueKind.Array) return null;
            foreach (var task in tasks.EnumerateArray())
            {
                if (task.ValueKind != JsonValueKind.Object || !task.TryGetProperty("isPrimary", out var primary) || primary.ValueKind != JsonValueKind.True) continue;
                // A primary task that is a web link starts nothing.
                if (Text(task, "type") is { } type && type != "FileTask") continue;
                if (StoreFolders.Inside(folder, Text(task, "path")) is not { } program) continue;
                var workingDirectory = Text(task, "workingDir") is { Length: > 0 } relative && Path.GetFullPath(Path.Combine(folder, Separators(relative))) is var full
                    && full.StartsWith(Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase) && Directory.Exists(full) ? full : Path.GetDirectoryName(program);
                var title = Titles.Clean(Text(root, "name") is { Length: > 0 } name ? name : fallbackTitle);
                if (title.Length == 0) return null;
                return new(id, title, folder, new(program, Arguments.Split(Text(task, "arguments")), workingDirectory));
            }
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException) { return null; }
    }

    private static string Separators(string path) => path.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
