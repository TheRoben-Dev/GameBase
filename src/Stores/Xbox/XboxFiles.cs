using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using App.Core.Platform;
using App.Core.Stores;

namespace App.Stores.Xbox;

/// <param name="FamilyName">The package family, the part of a package's name that stays the same across versions.</param>
/// <param name="AppId">The application inside the package that is the game.</param>
/// <param name="Folders">Where the game's files are: the package's folder, and where that folder really is when it is a link.</param>
public sealed record XboxGame(string FamilyName, string AppId, string Title, IReadOnlyList<string> Folders, string? Logo)
{
    /// <summary>What Windows starts an app by: the family, an exclamation mark, the app.</summary>
    public string AppUserModelId => $"{FamilyName}!{AppId}";
}

/// <summary>What a game's MicrosoftGame.config says. https://learn.microsoft.com/gaming/gdk/docs/features/common/game-config/microsoftgameconfig-overview</summary>
public sealed record GameConfig(string IdentityName, string Publisher, string AppId, string? DisplayName, string? Logo);

/// <summary>
/// Games installed by the Xbox app, Game Pass included. Every game built for it carries a MicrosoftGame.config
/// file, which is what tells a game from the other packaged apps on a PC. Two ways find them: Windows' own
/// note of the packages registered for the user, and the XboxGames folder the Xbox app makes on each drive.
/// </summary>
public static class XboxFiles
{
    /// <summary>Where Windows notes the packages registered for the signed-in user.</summary>
    public const string PackagesKey = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";

    public static IReadOnlyList<XboxGame> Installed(IRegistryReader registry, IReadOnlyList<string> drives, string method)
    {
        var games = new Dictionary<string, XboxGame>(StringComparer.OrdinalIgnoreCase);
        if (method is "auto" or "registry")
        {
            foreach (var fullName in registry.SubKeys(RegistryRoot.CurrentUser, PackagesKey))
            {
                var root = InstalledPrograms.Folder(registry.Value(RegistryRoot.CurrentUser, PackagesKey + "\\" + fullName, "PackageRootFolder"));
                if (root is null || ReadConfig(root) is not { } config) continue;
                // A full name is Name_Version_Architecture_ResourceId_PublisherId. The family is the first and the last part.
                var parts = fullName.Split('_');
                var family = parts.Length == 5 && parts[0].Length > 0 && parts[4].Length == 13 ? $"{parts[0]}_{parts[4]}" : FamilyName(config.IdentityName, config.Publisher);
                var registered = registry.Value(RegistryRoot.CurrentUser, PackagesKey + "\\" + fullName, "DisplayName");
                if (Game(family, config, root, registered) is { } game) games.TryAdd(game.FamilyName, game);
            }
        }
        if (method is "auto" or "folders")
        {
            foreach (var drive in drives)
            {
                try
                {
                    var library = Path.Combine(drive, "XboxGames");
                    if (!Directory.Exists(library)) continue;
                    foreach (var folder in Directory.EnumerateDirectories(library).Take(2000))
                    {
                        var content = Path.Combine(folder, "Content");
                        if (ReadConfig(content) is not { } config) continue;
                        if (Game(FamilyName(config.IdentityName, config.Publisher), config, content, null) is { } game) games.TryAdd(game.FamilyName, game);
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
        return [.. games.Values];
    }

    private static XboxGame? Game(string family, GameConfig config, string root, string? registeredName)
    {
        var folders = new List<string> { root };
        try
        {
            // Under WindowsApps a game's folder is often a link to X:\XboxGames\Name\Content, and that is where its programs run from.
            if (Directory.ResolveLinkTarget(root, returnFinalTarget: true) is { Exists: true } target) folders.Add(target.FullName);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        // Names can be references into the package's language files. Those can't be read from outside, so the
        // next plain name is taken: the one Windows registered, then the folder the Xbox app made for the game.
        var title = new[] { config.DisplayName, registeredName }.FirstOrDefault(IsPlainName);
        if (title is null)
        {
            var content = folders[^1].TrimEnd(Path.DirectorySeparatorChar);
            title = Path.GetFileName(content).Equals("Content", StringComparison.OrdinalIgnoreCase) && Path.GetFileName(Path.GetDirectoryName(content)) is { Length: > 0 } parent
                ? parent : config.IdentityName[(config.IdentityName.IndexOf('.') + 1)..];
        }
        title = Titles.Clean(title);
        if (title.Length == 0 || !IsFamily(family) || !StoreFolders.IsPlainId(config.AppId, 64)) return null;
        return new(family, config.AppId, title, folders, StoreFolders.Inside(root, config.Logo));
    }

    private static bool IsPlainName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && !name.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase) && !name.StartsWith("@{", StringComparison.Ordinal);

    private static bool IsFamily(string family) => family.Length is > 14 and <= 80 && family.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_');

    public static GameConfig? ReadConfig(string folder)
    {
        try
        {
            var file = Path.Combine(folder, "MicrosoftGame.config");
            if (!File.Exists(file) || new FileInfo(file).Length > 2_000_000) return null;
            using var reader = XmlReader.Create(file, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            var game = XDocument.Load(reader).Root;
            if (game is null || game.Name.LocalName != "Game") return null;
            XElement? Child(XElement parent, string name) => parent.Elements().FirstOrDefault(e => e.Name.LocalName == name);
            var identity = Child(game, "Identity");
            var name = identity?.Attribute("Name")?.Value;
            var publisher = identity?.Attribute("Publisher")?.Value;
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(publisher)) return null;
            // The first program that is not for developers only. Without an Id of its own it is "Game".
            var executable = Child(game, "ExecutableList")?.Elements().FirstOrDefault(e => e.Name.LocalName == "Executable" && e.Attribute("IsDevOnly")?.Value.Trim().ToLowerInvariant() != "true");
            var visuals = Child(game, "ShellVisuals");
            return new(name, publisher, executable?.Attribute("Id")?.Value is { Length: > 0 } id ? id : "Game",
                executable?.Attribute("OverrideDisplayName")?.Value ?? visuals?.Attribute("DefaultDisplayName")?.Value,
                visuals?.Attribute("Square480x480Logo")?.Value ?? visuals?.Attribute("Square150x150Logo")?.Value ?? visuals?.Attribute("StoreLogo")?.Value);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or XmlException or ArgumentException or NotSupportedException) { return null; }
    }

    /// <summary>
    /// A package family name from the two things the identity states: the name, an underscore, and the publisher
    /// id. The publisher id is the first 64 bits of the SHA-256 of the publisher (as UTF-16), written as 13
    /// characters of 5 bits each. https://learn.microsoft.com/windows/apps/desktop/modernize/package-identity-overview
    /// </summary>
    public static string FamilyName(string identityName, string publisher)
    {
        const string alphabet = "0123456789abcdefghjkmnpqrstvwxyz";
        var hash = SHA256.HashData(Encoding.Unicode.GetBytes(publisher));
        var id = new StringBuilder(13);
        // 64 bits and one zero bit to fill the thirteenth character.
        var bits = new System.Numerics.BigInteger(hash.AsSpan(0, 8), isUnsigned: true, isBigEndian: true) << 1;
        for (var i = 12; i >= 0; i--) id.Append(alphabet[(int)((bits >> (i * 5)) & 31)]);
        return $"{identityName}_{id}";
    }
}
