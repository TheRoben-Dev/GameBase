using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using App.Core.Diagnostics;
using App.Core.Platform;
using App.Core.Stores;

namespace App.Stores.Ea;

public sealed record EaGame(string Id, string Title, string Folder, string Program);

/// <summary>
/// Installed EA games. The EA app keeps its own list encrypted with a key made from the PC's hardware, which
/// this program does not touch. Every EA game does carry a plain "__Installer\installerdata.xml" in its
/// folder, with its titles and the program to start, and is entered in Windows' list of installed programs.
/// </summary>
public static class EaFiles
{
    public static IReadOnlyList<EaGame> Installed(IEnumerable<InstalledProgram> programs)
    {
        var games = new Dictionary<string, EaGame>(StringComparer.OrdinalIgnoreCase);
        foreach (var program in programs)
        {
            // The same game bought on Steam has the same file in its folder, and is Steam's to list and to start.
            if (program.Key.StartsWith("Steam App ", StringComparison.OrdinalIgnoreCase) || !StoreFolders.Exists(program.InstallLocation)) continue;
            if (Read(program.InstallLocation!, program.Name) is { } game) games.TryAdd(game.Folder, game);
        }
        return [.. games.Values];
    }

    public static EaGame? Read(string folder, string fallbackTitle)
    {
        try
        {
            var file = Path.Combine(folder, "__Installer", "installerdata.xml");
            if (!File.Exists(file) || new FileInfo(file).Length > 4_000_000) return null;
            using var reader = XmlReader.Create(file, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            var manifest = XDocument.Load(reader).Root;
            if (manifest is null) return null;
            IEnumerable<XElement> All(string name) => manifest.Descendants().Where(e => e.Name.LocalName == name);

            string? program = null;
            foreach (var launcher in All("launcher"))
            {
                if (launcher.Elements().FirstOrDefault(e => e.Name.LocalName == "trial")?.Value.Trim() == "1") continue;
                // "[HKEY_LOCAL_MACHINE\SOFTWARE\Maker\Game\Install Dir]game.exe": the bracket stands for the game's folder.
                var path = launcher.Elements().FirstOrDefault(e => e.Name.LocalName == "filePath")?.Value.Trim();
                if (path is null) continue;
                var relative = path.StartsWith('[') && path.IndexOf(']') is > 0 and var end ? path[(end + 1)..] : path;
                program = StoreFolders.Inside(folder, relative.TrimStart('\\', '/'));
                if (program is not null) break;
            }
            if (program is null || !program.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return null;

            var titles = All("gameTitle").ToList();
            var title = Titles.Clean((titles.FirstOrDefault(t => t.Attribute("locale")?.Value == "en_US") ?? titles.FirstOrDefault())?.Value is { Length: > 0 } named ? named : fallbackTitle);
            if (title.Length == 0) return null;
            var contentId = All("contentID").Select(c => c.Value.Trim()).FirstOrDefault(c => c.Length > 0);
            var id = StoreFolders.IsPlainId(contentId, 64) ? contentId! : Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(folder.ToLowerInvariant())))[..16];
            return new(id, title, folder, program);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or XmlException or ArgumentException or NotSupportedException) { return null; }
    }
}

/// <summary>
/// EA as a store: what is installed, and starting it. The EA app offers no address for starting a game, so
/// the game's own program is started; it hands over to the EA app where it needs it, and the game is then
/// whatever runs from its folder.
/// </summary>
public sealed class EaStore(StorePlaces places) : IStoreProvider, IStoreClient
{
    public string Id => StoreIds.Ea;
    public StoreFeatures Features => StoreFeatures.None;
    public bool ClientInstalled => places.Programs().Any(p => p.Name is "EA app" or "EA Desktop" or "Origin");

    public async IAsyncEnumerable<Game> GetInstalledAsync([EnumeratorCancellation] CancellationToken ct)
    {
        var games = await Task.Run(() => EaFiles.Installed(places.Programs()), ct).ConfigureAwait(false);
        foreach (var game in games)
            yield return new() { Store = Id, StoreGameId = game.Id, Title = game.Title, Installed = true, State = InstallState.Ready, InstallDir = game.Folder };
    }

#pragma warning disable CS1998 // Nothing to await: installed games only.
    public async IAsyncEnumerable<Game> GetOwnedAsync([EnumeratorCancellation] CancellationToken ct) { yield break; }
#pragma warning restore CS1998

    public Task<LaunchSession> LaunchAsync(Game game, CancellationToken ct)
    {
        if (game.Store != Id || game.InstallDir is not { } folder || EaFiles.Read(folder, game.Title) is not { } installed)
            throw new InvalidOperationException("The EA game's own start file is missing.");
        var (root, job) = places.Start(Id, new ProcessLaunch(installed.Program, [], Path.GetDirectoryName(installed.Program)));
        places.Log.Info("ea.launch", ("game", game.Id));
        return Task.FromResult(new LaunchSession { Game = game, Root = root, JobId = job, InstallDirs = [folder] });
    }
}
