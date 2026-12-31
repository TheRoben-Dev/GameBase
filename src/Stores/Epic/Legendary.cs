using System.Text.Json;
using App.Core.Stores;

namespace App.Stores.Epic;

public sealed record LegendaryGame(string AppName, string Title, string? Cover, string? Wide);

/// <summary>
/// Legendary, the free command-line program for Epic's store (https://github.com/derrod/legendary, GPL-3.0).
/// It is not part of this program and is never installed by it. When the user has it and signed in with it,
/// "legendary list --json" tells which games the Epic account owns. It runs as a program of its own; nothing
/// of it is linked into this one, and the account's sign-in stays in Legendary's own files.
/// </summary>
public static class Legendary
{
    /// <summary>Where Legendary is: the path from the settings, the folders of PATH, or the copy inside the Heroic launcher.</summary>
    public static (string Program, IReadOnlyDictionary<string, string> Environment)? Find(string? configured, string localAppData, string roamingAppData)
    {
        var none = new Dictionary<string, string>();
        if (!string.IsNullOrWhiteSpace(configured)) return File.Exists(configured) ? (Path.GetFullPath(configured), none) : null;
        if (ToolRunner.OnPath(OperatingSystem.IsWindows() ? "legendary.exe" : "legendary") is { } onPath) return (onPath, none);
        // Heroic (https://heroicgameslauncher.com) brings its own copy and keeps that copy's sign-in in its own folder.
        foreach (var relative in new[] { @"Programs\heroic\resources\app.asar.unpacked\build\bin\x64\win32\legendary.exe", @"Programs\heroic\resources\app.asar.unpacked\build\bin\win32\legendary.exe" })
        {
            var program = Path.Combine(localAppData, relative.Replace('\\', Path.DirectorySeparatorChar));
            if (!File.Exists(program)) continue;
            var config = Path.Combine(roamingAppData, "heroic", "legendaryConfig", "legendary");
            return (program, Directory.Exists(config) ? new Dictionary<string, string> { ["LEGENDARY_CONFIG_PATH"] = config } : none);
        }
        return null;
    }

    /// <summary>The answer of "legendary list --json": an array of games, each with app_name, app_title and Epic's catalog entry as metadata.</summary>
    public static IReadOnlyList<LegendaryGame>? ParseList(string json)
    {
        try
        {
            // Legendary prints its log to the other stream, but a line before the JSON is skipped all the same.
            var start = json.IndexOf('[');
            if (start < 0) return null;
            using var document = JsonDocument.Parse(json[start..]);
            if (document.RootElement.ValueKind != JsonValueKind.Array) return null;
            var games = new List<LegendaryGame>();
            foreach (var game in document.RootElement.EnumerateArray())
            {
                if (game.ValueKind != JsonValueKind.Object) continue;
                var appName = Text(game, "app_name");
                var title = Text(game, "app_title");
                if (!StoreFolders.IsPlainId(appName) || string.IsNullOrWhiteSpace(title)) continue;
                string? cover = null, wide = null;
                if (game.TryGetProperty("metadata", out var metadata) && metadata.ValueKind == JsonValueKind.Object
                    && metadata.TryGetProperty("keyImages", out var images) && images.ValueKind == JsonValueKind.Array)
                {
                    foreach (var image in images.EnumerateArray().Where(i => i.ValueKind == JsonValueKind.Object))
                    {
                        // Epic's names for the upright and the wide box picture.
                        if (Text(image, "type") == "DieselGameBoxTall") cover ??= Text(image, "url");
                        else if (Text(image, "type") == "DieselGameBox") wide ??= Text(image, "url");
                    }
                }
                games.Add(new(appName!, Titles.Clean(title), cover, wide));
            }
            return games;
        }
        catch (JsonException) { return null; }
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
