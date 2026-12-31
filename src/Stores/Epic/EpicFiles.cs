using System.Text.Json;
using App.Core.Stores;

namespace App.Stores.Epic;

/// <param name="AppName">Epic's id for the game, the one its launcher's addresses use.</param>
public sealed record EpicInstalled(string AppName, string Title, string Folder, string? Namespace, string? CatalogItemId, bool Incomplete, long SizeBytes);

/// <summary>
/// Installed Epic games, from the manifest files the Epic Games Launcher keeps for all users of the PC:
/// one ".item" file of JSON per installed game. The rules for what is a game and what is an add-on or an
/// engine plugin follow Playnite's Epic plugin (MIT, see THIRD_PARTY_NOTICES.md).
/// </summary>
public static class EpicFiles
{
    public static string ManifestFolder(string programData) => Path.Combine(programData, "Epic", "EpicGamesLauncher", "Data", "Manifests");

    public static IReadOnlyList<EpicInstalled> Installed(string programData)
    {
        var games = new Dictionary<string, EpicInstalled>(StringComparer.OrdinalIgnoreCase);
        IEnumerable<string> files;
        try
        {
            var folder = ManifestFolder(programData);
            if (!Directory.Exists(folder)) return [];
            files = Directory.EnumerateFiles(folder, "*.item").Take(5000).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
        foreach (var file in files)
            if (Read(file) is { } game) games.TryAdd(game.AppName, game);
        return [.. games.Values];
    }

    public static EpicInstalled? Read(string file)
    {
        try
        {
            if (new FileInfo(file).Length > 4_000_000) return null;
            using var document = JsonDocument.Parse(File.ReadAllText(file), new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            var appName = Text(root, "AppName");
            if (!StoreFolders.IsPlainId(appName)) return null;
            var categories = List(root, "AppCategories");
            // Add-ons that can't be started by themselves.
            if (categories.Contains("addons") && !categories.Contains("addons/launchable")) return null;
            // Parts of the Unreal Engine, which the same launcher installs.
            if (categories.Any(c => c is "plugins" or "plugins/engine" or "engines") || List(root, "CompatibleApps").Any(a => a.StartsWith("UE_", StringComparison.Ordinal))
                || (Text(root, "TechnicalType")?.Contains("plugins/engine", StringComparison.Ordinal) ?? false) || appName!.StartsWith("UE_", StringComparison.Ordinal)) return null;
            var folder = InstalledPrograms.Folder(Text(root, "InstallLocation"));
            if (!StoreFolders.Exists(folder)) return null;
            var title = Titles.Clean(Text(root, "DisplayName") is { Length: > 0 } name ? name : Path.GetFileName(folder!));
            if (title.Length == 0) return null;
            var ns = Text(root, "CatalogNamespace");
            var item = Text(root, "CatalogItemId");
            return new(appName!, title, folder!, StoreFolders.IsPlainId(ns) ? ns : null, StoreFolders.IsPlainId(item) ? item : null,
                root.TryGetProperty("bIsIncompleteInstall", out var incomplete) && incomplete.ValueKind == JsonValueKind.True,
                root.TryGetProperty("InstallSize", out var size) && size.ValueKind == JsonValueKind.Number && size.TryGetInt64(out var bytes) ? Math.Max(0, bytes) : 0);
        }
        // People edit these files by hand when they move games; a broken one is skipped, as the launcher does.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException) { return null; }
    }

    /// <summary>
    /// The launcher's address for starting a game, without the launcher's window.
    /// The three ids are joined by an encoded colon, as the launcher's own desktop shortcuts have them.
    /// </summary>
    public static string LaunchAddress(EpicInstalled game) => game is { Namespace: not null, CatalogItemId: not null }
        ? $"com.epicgames.launcher://apps/{game.Namespace}%3A{game.CatalogItemId}%3A{game.AppName}?action=launch&silent=true"
        : $"com.epicgames.launcher://apps/{game.AppName}?action=launch&silent=true";

    public const string LibraryAddress = "com.epicgames.launcher://store/library";

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static List<string> List(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array
            ? [.. value.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.String).Select(v => v.GetString()!)] : [];
}
