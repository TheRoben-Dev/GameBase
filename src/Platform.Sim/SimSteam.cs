using System.Globalization;
using System.Text;
using App.Core.Stores;

namespace App.Platform.Sim;

/// <summary>
/// A Steam installation made of real files in a folder, written the way the Steam client writes them, plus
/// a stand-in for the client that reacts to steam:// addresses. The real Steam store code reads these files
/// and talks to this client, so it runs unchanged on macOS and Linux.
/// </summary>
public sealed class SimSteam
{
    public const ulong UserId = 76561197960265728 + 4242;
    private readonly SimWorld _world;
    private readonly Dictionary<uint, (string Name, string Library)> _apps = [];

    public string Root { get; }
    public string SecondLibrary { get; }
    /// <summary>The scenario each started game plays; "normal" unless set.</summary>
    public Dictionary<uint, string> Scenarios { get; } = [];

    public SimSteam(SimWorld world, string folder)
    {
        _world = world;
        Root = Path.Combine(folder, "Steam");
        SecondLibrary = Path.Combine(folder, "SteamLibrary");
        Directory.CreateDirectory(Path.Combine(Root, "steamapps", "common"));
        Directory.CreateDirectory(Path.Combine(Root, "config"));
        Directory.CreateDirectory(Path.Combine(SecondLibrary, "steamapps", "common"));
        File.WriteAllText(Path.Combine(Root, "steam.exe"), "");
        WriteLibraries();
        File.WriteAllText(Path.Combine(Root, "config", "loginusers.vdf"), $$"""
            "users"
            {
            	"76561197960265999"
            	{
            		"AccountName"		"older"
            		"PersonaName"		"Someone Else"
            		"MostRecent"		"0"
            		"Timestamp"		"1700000000"
            	}
            	"{{UserId}}"
            	{
            		"AccountName"		"simplayer"
            		"PersonaName"		"Sim \"Player\""
            		"RememberPassword"		"1"
            		"MostRecent"		"1"
            		"Timestamp"		"1790000000"
            	}
            }
            """);
        world.SteamFolder = Root;
        world.SteamAsked += Asked;
    }

    /// <summary>Writes an appmanifest the way Steam does. 4 is "fully installed"; 1026 is an update that is downloading.</summary>
    public void AddApp(uint id, string name, int stateFlags = 4, bool secondLibrary = false, long toDownload = 0, long downloaded = 0, long lastPlayed = 0)
    {
        var library = secondLibrary ? SecondLibrary : Root;
        var folder = Clean(name);
        Directory.CreateDirectory(Path.Combine(library, "steamapps", "common", folder));
        File.WriteAllText(Path.Combine(library, "steamapps", $"appmanifest_{id}.acf"), $$"""
            "AppState"
            {
            	"appid"		"{{id}}"
            	"universe"		"1"
            	"LauncherPath"		"{{Escape(Path.Combine(Root, "steam.exe"))}}"
            	"name"		"{{Escape(name)}}"
            	"StateFlags"		"{{stateFlags}}"
            	"installdir"		"{{folder}}"
            	"LastUpdated"		"1780000000"
            	"LastPlayed"		"{{lastPlayed}}"
            	"SizeOnDisk"		"{{(long)id * 1_000_000}}"
            	"StagingSize"		"0"
            	"buildid"		"1234567"
            	"LastOwner"		"{{UserId}}"
            	"UpdateResult"		"0"
            	"BytesToDownload"		"{{toDownload}}"
            	"BytesDownloaded"		"{{downloaded}}"
            	"BytesToStage"		"{{toDownload}}"
            	"BytesStaged"		"{{downloaded / 2}}"
            	"TargetBuildID"		"1234567"
            	"AutoUpdateBehavior"		"0"
            	"InstalledDepots"
            	{
            		"{{id + 1}}"
            		{
            			"manifest"		"1111111111111111111"
            			"size"		"{{(long)id * 1_000_000}}"
            		}
            	}
            	"UserConfig"
            	{
            		"language"		"english"
            	}
            }
            """);
        _apps[id] = (name, library);
        WriteLibraries();
    }

    public void RemoveApp(uint id)
    {
        if (!_apps.Remove(id, out var app)) return;
        File.Delete(Path.Combine(app.Library, "steamapps", $"appmanifest_{id}.acf"));
        WriteLibraries();
    }

    /// <summary>What the client remembers locally about the user's play, per app: minutes and the last start.</summary>
    public void SetLocalPlay(IReadOnlyDictionary<uint, (int Minutes, long LastPlayed)> play)
    {
        var apps = new StringBuilder();
        foreach (var (id, p) in play)
            apps.Append(CultureInfo.InvariantCulture, $"\t\t\t\t\t\"{id}\"\n\t\t\t\t\t{{\n\t\t\t\t\t\t\"LastPlayed\"\t\t\"{p.LastPlayed}\"\n\t\t\t\t\t\t\"Playtime\"\t\t\"{p.Minutes}\"\n\t\t\t\t\t\t\"cloud\"\n\t\t\t\t\t\t{{\n\t\t\t\t\t\t\t\"last_sync_state\"\t\t\"synchronized\"\n\t\t\t\t\t\t}}\n\t\t\t\t\t}}\n");
        var folder = Path.Combine(Root, "userdata", (UserId & 0xFFFFFFFF).ToString(CultureInfo.InvariantCulture), "config");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "localconfig.vdf"),
            "\"UserLocalConfigStore\"\n{\n\t\"friends\"\n\t{\n\t\t\"PersonaName\"\t\t\"Sim\"\n\t}\n\t\"Software\"\n\t{\n\t\t\"Valve\"\n\t\t{\n\t\t\t\"Steam\"\n\t\t\t{\n\t\t\t\t\"apps\"\n\t\t\t\t{\n"
            + apps + "\t\t\t\t}\n\t\t\t}\n\t\t}\n\t}\n}\n");
    }

    /// <summary>Writes the account's collections the way the Steam client mirrors them on disk, with these apps in the hidden one.</summary>
    /// <param name="removed">Apps the collection lists as taken out again.</param>
    public string SetHidden(IEnumerable<uint> added, IEnumerable<uint>? removed = null)
    {
        var folder = Path.Combine(Root, "userdata", (UserId & 0xFFFFFFFF).ToString(CultureInfo.InvariantCulture), "config", "cloudstorage");
        Directory.CreateDirectory(folder);
        // The collection itself is JSON inside a JSON string, as the client writes it.
        static string Entry(string id, string name, IEnumerable<uint> apps, IEnumerable<uint> gone)
        {
            var value = System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object> { ["id"] = id, ["name"] = name, ["added"] = apps.ToArray(), ["removed"] = gone.ToArray() });
            var entry = new Dictionary<string, object>
            {
                ["key"] = "user-collections." + id, ["timestamp"] = 1780000000, ["value"] = value, ["version"] = "7",
                ["conflictResolutionMethod"] = "custom", ["strMethodId"] = "union-collections",
            };
            return "[" + System.Text.Json.JsonSerializer.Serialize("user-collections." + id) + "," + System.Text.Json.JsonSerializer.Serialize(entry) + "]";
        }
        const string deleted = "[\"user-collections.uc-AbC123\",{\"key\":\"user-collections.uc-AbC123\",\"timestamp\":1780000001,\"is_deleted\":true,\"version\":\"8\"}]";
        var file = Path.Combine(folder, "cloud-storage-namespace-1.json");
        File.WriteAllText(file, "[" + Entry("favorite", "Favorites", [440], []) + "," + Entry("hidden", "Hidden", added, removed ?? []) + "," + deleted + "]");
        return file;
    }

    /// <summary>Puts a picture where the Steam client keeps its library pictures, in the newer or the older layout.</summary>
    public string AddArt(uint id, string name, byte[] content, bool olderLayout = false)
    {
        var cache = Path.Combine(Root, "appcache", "librarycache");
        var file = olderLayout ? Path.Combine(cache, $"{id}_{name}") : Path.Combine(cache, id.ToString(CultureInfo.InvariantCulture), "0a1b2c3d4e5f", name);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file, content);
        return file;
    }

    private void WriteLibraries()
    {
        string Apps(string library) => string.Concat(_apps.Where(a => a.Value.Library == library)
            .Select(a => $"\t\t\t\"{a.Key}\"\t\t\"{(long)a.Key * 1_000_000}\"\n"));
        File.WriteAllText(Path.Combine(Root, "steamapps", "libraryfolders.vdf"),
            "\"libraryfolders\"\n{\n"
            + $"\t\"0\"\n\t{{\n\t\t\"path\"\t\t\"{Escape(Root)}\"\n\t\t\"label\"\t\t\"\"\n\t\t\"contentid\"\t\t\"1234567890123456789\"\n\t\t\"totalsize\"\t\t\"0\"\n\t\t\"apps\"\n\t\t{{\n{Apps(Root)}\t\t}}\n\t}}\n"
            + $"\t\"1\"\n\t{{\n\t\t\"path\"\t\t\"{Escape(SecondLibrary)}\"\n\t\t\"label\"\t\t\"Games\"\n\t\t\"apps\"\n\t\t{{\n{Apps(SecondLibrary)}\t\t}}\n\t}}\n"
            + "}\n");
    }

    // The stand-in for the client: starting a game plays a scripted launch, as the simulator's own store does.
    private void Asked(string what)
    {
        const string run = "steam://rungameid/";
        if (!what.StartsWith(run, StringComparison.Ordinal) || !uint.TryParse(what[run.Length..], out var id) || !_apps.TryGetValue(id, out var app)) return;
        var game = new Game
        {
            Store = "steam", StoreGameId = id.ToString(CultureInfo.InvariantCulture), Title = app.Name, Installed = true,
            InstallDir = Path.Combine(app.Library, "steamapps", "common", Clean(app.Name)),
        };
        SimScenarios.Start(_world, game, Scenarios.GetValueOrDefault(id, SimScenarios.Normal));
    }

    private static string Clean(string name) => string.Concat(name.Where(c => char.IsLetterOrDigit(c) || c == ' ')).Trim();
    private static string Escape(string text) => text.Replace("\\", "\\\\").Replace("\"", "\\\"");
}
