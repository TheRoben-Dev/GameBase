using System.Globalization;

namespace App.Stores.Steam;

/// <summary>
/// The bits of an app's StateFlags, as the Steam client writes them into appmanifest files. Valve does not
/// document them; the names are the client's own (EAppState) as used by tools that read these files, for example
/// https://docs.rs/steamlocate/latest/steamlocate/app/enum.StateFlag.html
/// </summary>
[Flags]
public enum SteamAppFlags
{
    None = 0,
    Uninstalled = 1, UpdateRequired = 2, FullyInstalled = 4, Encrypted = 8, Locked = 16, FilesMissing = 32,
    AppRunning = 64, FilesCorrupt = 128, UpdateRunning = 256, UpdatePaused = 512, UpdateStarted = 1024,
    Uninstalling = 2048, BackupRunning = 4096, Reconfiguring = 1 << 16, Validating = 1 << 17, AddingFiles = 1 << 18,
    Preallocating = 1 << 19, Downloading = 1 << 20, Staging = 1 << 21, Committing = 1 << 22, UpdateStopping = 1 << 23,
}

/// <summary>What the user needs to know about an installed app's state.</summary>
public enum SteamInstallState
{
    /// <summary>Complete and current. It can be started.</summary>
    Ready,
    /// <summary>Steam knows of an update that has not started. Steam updates before it starts the game.</summary>
    UpdateWaiting,
    /// <summary>Steam is downloading or installing right now.</summary>
    Working,
    Paused,
    /// <summary>Files are missing or damaged. Steam repairs that itself when asked to start or verify.</summary>
    NeedsRepair,
    Uninstalling,
}

/// <summary>One appmanifest_*.acf file.</summary>
/// <param name="Folder">The game's folder, whether or not it exists yet.</param>
public sealed record SteamApp(
    uint AppId, string Name, string Folder, SteamAppFlags Flags, long SizeOnDisk,
    long BytesToDownload, long BytesDownloaded, long BytesToStage, long BytesStaged,
    DateTimeOffset? LastUpdated, DateTimeOffset? LastPlayed, string ManifestPath)
{
    public SteamInstallState State
    {
        get
        {
            const SteamAppFlags working = SteamAppFlags.UpdateRunning | SteamAppFlags.UpdateStarted | SteamAppFlags.Validating | SteamAppFlags.AddingFiles
                | SteamAppFlags.Preallocating | SteamAppFlags.Downloading | SteamAppFlags.Staging | SteamAppFlags.Committing | SteamAppFlags.Reconfiguring;
            if (Flags.HasFlag(SteamAppFlags.Uninstalling)) return SteamInstallState.Uninstalling;
            if (Flags.HasFlag(SteamAppFlags.UpdatePaused)) return SteamInstallState.Paused;
            if ((Flags & working) != 0) return SteamInstallState.Working;
            if ((Flags & (SteamAppFlags.FilesMissing | SteamAppFlags.FilesCorrupt)) != 0) return SteamInstallState.NeedsRepair;
            if (Flags.HasFlag(SteamAppFlags.UpdateRequired) || !Flags.HasFlag(SteamAppFlags.FullyInstalled)) return SteamInstallState.UpdateWaiting;
            return SteamInstallState.Ready;
        }
    }

    /// <summary>
    /// How far a download or installation is, from 0 to 1, or null when the file gives no numbers. The manifest
    /// is only rewritten now and then, so this lags behind and is to be shown as approximate.
    /// </summary>
    public double? Progress
    {
        get
        {
            if (State is SteamInstallState.Ready or SteamInstallState.Uninstalling) return null;
            long total = BytesToDownload + BytesToStage, done = Math.Min(BytesDownloaded, BytesToDownload) + Math.Min(BytesStaged, BytesToStage);
            return total <= 0 ? null : Math.Clamp((double)done / total, 0, 1);
        }
    }
}

/// <summary>A Steam account that has signed in on this PC.</summary>
public sealed record SteamUser(ulong SteamId, string AccountName, string PersonaName, bool MostRecent, DateTimeOffset? LastLogin)
{
    /// <summary>The number Steam names the account's folder under userdata with: the low 32 bits of the SteamID.</summary>
    public uint AccountId => (uint)(SteamId & 0xFFFFFFFF);
}

/// <summary>What Steam itself has recorded locally about the user and one app. Available without a key or a network.</summary>
public readonly record struct SteamLocalPlay(int PlaytimeMinutes, DateTimeOffset? LastPlayed);

/// <summary>
/// Reads what the Steam client keeps in plain files under its own folder. Nothing here writes, and nothing
/// talks to the Steam process. Every method returns what it can read and skips what it can't.
/// </summary>
public sealed class SteamFiles(string root)
{
    public string Root { get; } = root;

    public bool Exists => Directory.Exists(Path.Combine(Root, "steamapps")) || File.Exists(Path.Combine(Root, "steam.exe"));

    /// <summary>Every folder that holds a "steamapps" folder with games: Steam's own, then the libraries the user added on other drives.</summary>
    public IReadOnlyList<string> Libraries()
    {
        var found = new List<string> { Root };
        // The list moved from config to steamapps in 2021; an installation can have either or both.
        foreach (var file in new[] { Path.Combine(Root, "steamapps", "libraryfolders.vdf"), Path.Combine(Root, "config", "libraryfolders.vdf") })
        {
            if (Vdf.ParseFile(file)?["libraryfolders"] is not { } list) continue;
            foreach (var (key, node) in list.Children)
            {
                if (!int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out _)) continue;
                // Newer files have a block per library with a "path"; older ones have the path as the value itself.
                var path = node.Value ?? node.Text("path");
                if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)) continue;
                path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
                if (!found.Contains(path, PathComparer)) found.Add(path);
            }
        }
        return found;
    }

    public IReadOnlyList<SteamApp> Apps()
    {
        var apps = new Dictionary<uint, SteamApp>();
        foreach (var library in Libraries())
        {
            var folder = Path.Combine(library, "steamapps");
            IEnumerable<string> manifests;
            try { manifests = Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "appmanifest_*.acf").ToList() : []; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            foreach (var manifest in manifests)
                if (ReadManifest(manifest, folder) is { } app) apps.TryAdd(app.AppId, app);
        }
        return [.. apps.Values.OrderBy(a => a.AppId)];
    }

    public static SteamApp? ReadManifest(string manifestPath, string steamappsFolder)
    {
        if (Vdf.ParseFile(manifestPath)?["AppState"] is not { } state) return null;
        if (!uint.TryParse(state.Text("appid"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id == 0) return null;
        var installDir = state.Text("installdir");
        // The folder name comes from a file. It must stay a single name below "common".
        if (string.IsNullOrWhiteSpace(installDir) || installDir.IndexOfAny(['/', '\\', ':']) >= 0 || installDir is "." or "..") return null;
        return new(id, state.Text("name") ?? $"App {id}", Path.Combine(steamappsFolder, "common", installDir),
            (SteamAppFlags)(int)Math.Clamp(state.Number("StateFlags"), 0, int.MaxValue), state.Number("SizeOnDisk"),
            state.Number("BytesToDownload"), state.Number("BytesDownloaded"), state.Number("BytesToStage"), state.Number("BytesStaged"),
            Time(state.Number("LastUpdated")), Time(state.Number("LastPlayed")), manifestPath);
    }

    /// <summary>The accounts that have signed in here, the one that signed in last first.</summary>
    public IReadOnlyList<SteamUser> Users()
    {
        if (Vdf.ParseFile(Path.Combine(Root, "config", "loginusers.vdf"))?["users"] is not { } users) return [];
        var found = new List<SteamUser>();
        foreach (var (key, node) in users.Children)
        {
            if (!ulong.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || !IsPersonId(id)) continue;
            found.Add(new(id, node.Text("AccountName") ?? "", node.Text("PersonaName") ?? "", node.Text("MostRecent") == "1", Time(node.Number("Timestamp"))));
        }
        return [.. found.OrderByDescending(u => u.MostRecent).ThenByDescending(u => u.LastLogin)];
    }

    /// <summary>Playtime and last start per app, as the Steam client recorded them for this account on this PC.</summary>
    public IReadOnlyDictionary<uint, SteamLocalPlay> LocalPlay(SteamUser user)
    {
        var result = new Dictionary<uint, SteamLocalPlay>();
        var file = Path.Combine(Root, "userdata", user.AccountId.ToString(CultureInfo.InvariantCulture), "config", "localconfig.vdf");
        if (Vdf.ParseFile(file)?.Find("UserLocalConfigStore", "Software", "Valve", "Steam", "apps") is not { } apps) return result;
        foreach (var (key, node) in apps.Children)
        {
            if (!uint.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var id)) continue;
            var minutes = (int)Math.Clamp(node.Number("Playtime"), 0, int.MaxValue);
            var last = Time(node.Number("LastPlayed"));
            if (minutes > 0 || last is not null) result[id] = new(minutes, last);
        }
        return result;
    }

    /// <summary>
    /// The apps this account hid in the Steam client's library, or null when no file says anything about it.
    /// Valve documents none of this. Since the library of 2019 the client keeps collections, the hidden one among
    /// them, in a key-value store that it syncs between PCs, and mirrors it in plain text in
    /// userdata/ID/config/cloudstorage/cloud-storage-namespace-1.json: an array of [key, entry] pairs, where the
    /// entry of "user-collections.hidden" carries a "value" that is itself JSON with the lists "added" and
    /// "removed". Before that, an app's block in userdata/ID/7/remote/sharedconfig.vdf carried "hidden" "1"; that
    /// file is only asked when the newer one is not there, because the client stopped updating it.
    /// </summary>
    public IReadOnlySet<uint>? HiddenApps(SteamUser user)
    {
        var folder = Path.Combine(Root, "userdata", user.AccountId.ToString(CultureInfo.InvariantCulture));
        if (ReadFile(Path.Combine(folder, "config", "cloudstorage", "cloud-storage-namespace-1.json")) is { } json && HiddenFromCloudStorage(json) is { } hidden) return hidden;
        if (Vdf.ParseFile(Path.Combine(folder, "7", "remote", "sharedconfig.vdf"))?.Find("UserRoamingConfigStore", "Software", "Valve", "Steam", "apps") is not { } apps) return null;
        var old = new HashSet<uint>();
        foreach (var (key, node) in apps.Children)
            if (uint.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0 && node.Text("hidden") == "1") old.Add(id);
        return old;
    }

    /// <summary>The hidden collection out of the text of cloud-storage-namespace-1.json. Null for text that is not that file.</summary>
    public static IReadOnlySet<uint>? HiddenFromCloudStorage(string json)
    {
        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(json, new() { MaxDepth = 16, AllowTrailingCommas = true });
            if (document.RootElement.ValueKind != System.Text.Json.JsonValueKind.Array) return null;
            var hidden = new HashSet<uint>();
            foreach (var pair in document.RootElement.EnumerateArray())
            {
                if (pair.ValueKind != System.Text.Json.JsonValueKind.Array || pair.GetArrayLength() != 2) continue;
                var (key, entry) = (pair[0], pair[1]);
                if (key.ValueKind != System.Text.Json.JsonValueKind.String || key.GetString() != "user-collections.hidden" || entry.ValueKind != System.Text.Json.JsonValueKind.Object) continue;
                // A collection that was deleted leaves an entry without a value behind.
                if (entry.TryGetProperty("is_deleted", out var deleted) && deleted.ValueKind == System.Text.Json.JsonValueKind.True) continue;
                if (!entry.TryGetProperty("value", out var value) || value.ValueKind != System.Text.Json.JsonValueKind.String) continue;
                using var collection = System.Text.Json.JsonDocument.Parse(value.GetString()!, new() { MaxDepth = 8 });
                if (collection.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object) continue;
                var removed = Ids(collection.RootElement, "removed").ToHashSet();
                foreach (var id in Ids(collection.RootElement, "added")) if (!removed.Contains(id)) hidden.Add(id);
            }
            // The file is there and readable: no entry means that nothing is hidden.
            return hidden;
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or InvalidOperationException) { return null; }

        static IEnumerable<uint> Ids(System.Text.Json.JsonElement collection, string name)
        {
            if (!collection.TryGetProperty(name, out var list) || list.ValueKind != System.Text.Json.JsonValueKind.Array) yield break;
            foreach (var item in list.EnumerateArray())
                if (item.ValueKind == System.Text.Json.JsonValueKind.Number && item.TryGetUInt32(out var id) && id > 0) yield return id;
        }
    }

    // Steam may be writing the file at this moment, so it is opened without asking for it alone.
    private static string? ReadFile(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > Vdf.MaxLength) return null;
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>SteamIDs of individual accounts in the public universe start at this value. https://developer.valvesoftware.com/wiki/SteamID</summary>
    public const ulong FirstPersonId = 76561197960265728;

    public static bool IsPersonId(ulong id) => id > FirstPersonId && id < FirstPersonId + uint.MaxValue;

    private static DateTimeOffset? Time(long unixSeconds) =>
        unixSeconds is > 0 and < 253402300800 ? DateTimeOffset.FromUnixTimeSeconds(unixSeconds) : null;

    private static StringComparer PathComparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
}
