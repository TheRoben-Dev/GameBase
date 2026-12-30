using System.Globalization;
using System.Net;
using App.Core.Diagnostics;
using App.Core.Stores;

namespace App.Stores.Steam;

/// <summary>
/// Finds a Steam game's pictures: first in the files the Steam client already has, then in our own folder,
/// and only then, if allowed, on Steam's public image servers, from where they are kept in our folder.
/// The picture kinds and sizes are Valve's library assets: https://partner.steamgames.com/doc/store/assets/libraryassets
/// </summary>
public sealed class SteamArt(Func<string?> steamFolder, string cacheFolder, HttpClient http, ILog log, TimeProvider time)
{
    public const string ImageHost = "https://cdn.cloudflare.steamstatic.com";
    private const long MaxBytes = 16 * 1024 * 1024;
    private static readonly TimeSpan RetryMissing = TimeSpan.FromDays(7);

    // What the client's files are called, newest layout first. Valve does not document the folder; the names are
    // the ones its image servers use, and both layouts below exist in the field.
    private static readonly (string Kind, string[] Names, string[] Remote)[] Kinds =
    [
        ("cover", ["library_600x900.jpg", "library_capsule.jpg", "library_600x900.png"], ["library_600x900_2x.jpg", "library_600x900.jpg"]),
        ("hero", ["library_hero.jpg", "library_hero.png"], ["library_hero.jpg"]),
        ("logo", ["logo.png"], ["logo.png"]),
        ("header", ["header.jpg", "library_header.jpg"], ["header.jpg"]),
    ];

    /// <summary>What is on this PC right now. Never touches the network.</summary>
    public GameArt Local(uint appId)
    {
        var found = new string?[Kinds.Length];
        for (var i = 0; i < Kinds.Length; i++) found[i] = InSteam(appId, Kinds[i].Names) ?? InOurs(appId, Kinds[i].Kind);
        return new(found[0], found[1], found[2], found[3]);
    }

    public async Task<GameArt> GetAsync(uint appId, bool mayDownload, CancellationToken ct)
    {
        var art = Local(appId);
        if (!mayDownload) return art;
        // The cover and the wide background are what the screens are built from. The others are extras that are
        // only used when Steam already has them.
        if (art.Cover is null) art = art with { Cover = await DownloadAsync(appId, Kinds[0], ct).ConfigureAwait(false) };
        if (art.Hero is null) art = art with { Hero = await DownloadAsync(appId, Kinds[1], ct).ConfigureAwait(false) };
        if (art.Cover is null && art.Header is null) art = art with { Header = await DownloadAsync(appId, Kinds[3], ct).ConfigureAwait(false) };
        return art;
    }

    private string? InSteam(uint appId, string[] names)
    {
        if (steamFolder() is not { } steam) return null;
        var cache = Path.Combine(steam, "appcache", "librarycache");
        var id = appId.ToString(CultureInfo.InvariantCulture);
        try
        {
            var own = Path.Combine(cache, id);
            if (Directory.Exists(own))
            {
                foreach (var name in names)
                {
                    var direct = Path.Combine(own, name);
                    if (File.Exists(direct)) return direct;
                }
                // Newer clients put each picture into a folder named after its content.
                foreach (var sub in Directory.EnumerateDirectories(own).Take(64))
                    foreach (var name in names)
                    {
                        var nested = Path.Combine(sub, name);
                        if (File.Exists(nested)) return nested;
                    }
            }
            foreach (var name in names)
            {
                var flat = Path.Combine(cache, $"{id}_{name}");
                if (File.Exists(flat)) return flat;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return null;
    }

    private string Ours(uint appId) => Path.Combine(cacheFolder, "steam", appId.ToString(CultureInfo.InvariantCulture));

    private string? InOurs(uint appId, string kind)
    {
        foreach (var extension in new[] { ".jpg", ".png" })
        {
            var file = Path.Combine(Ours(appId), kind + extension);
            if (File.Exists(file)) return file;
        }
        return null;
    }

    private async Task<string?> DownloadAsync(uint appId, (string Kind, string[] Names, string[] Remote) kind, CancellationToken ct)
    {
        var folder = Ours(appId);
        var missing = Path.Combine(folder, kind.Kind + ".none");
        try
        {
            // Many apps have no library pictures at all. Asking again at every start would be pointless traffic.
            if (File.Exists(missing) && time.GetUtcNow() - File.GetLastWriteTimeUtc(missing) < RetryMissing) return null;
            foreach (var remote in kind.Remote)
            {
                using var response = await http.GetAsync($"{ImageHost}/steam/apps/{appId}/{remote}", HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                if (response.StatusCode == HttpStatusCode.NotFound) continue;
                if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > MaxBytes)
                {
                    log.Warn("steam.art.refused", ("app", appId), ("kind", kind.Kind), ("status", (int)response.StatusCode));
                    return null;
                }
                var bytes = await ReadLimitedAsync(response, ct).ConfigureAwait(false);
                var extension = bytes is [0xFF, 0xD8, ..] ? ".jpg" : bytes is [0x89, 0x50, 0x4E, 0x47, ..] ? ".png" : null;
                if (extension is null)
                {
                    log.Warn("steam.art.not-a-picture", ("app", appId), ("kind", kind.Kind));
                    return null;
                }
                Directory.CreateDirectory(folder);
                var file = Path.Combine(folder, kind.Kind + extension);
                var temp = file + ".part";
                await File.WriteAllBytesAsync(temp, bytes, ct).ConfigureAwait(false);
                File.Move(temp, file, overwrite: true);
                File.Delete(missing);
                log.Info("steam.art.fetched", ("app", appId), ("kind", kind.Kind), ("bytes", bytes.Length));
                return file;
            }
            Directory.CreateDirectory(folder);
            await File.WriteAllBytesAsync(missing, [], ct).ConfigureAwait(false);
            File.SetLastWriteTimeUtc(missing, time.GetUtcNow().UtcDateTime);
        }
        catch (HttpRequestException e)
        {
            log.Warn("steam.art.unreachable", ("app", appId), ("error", e.HttpRequestError.ToString()));
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            log.Warn("steam.art.timeout", ("app", appId));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.Warn("steam.art.not-saved", ("app", appId), ("error", e.GetType().Name));
        }
        return null;
    }

    private static async Task<byte[]> ReadLimitedAsync(HttpResponseMessage response, CancellationToken ct)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > MaxBytes) throw new IOException("The picture is larger than any library picture should be.");
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }
}
