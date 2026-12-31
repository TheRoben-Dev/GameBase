using System.Net;
using System.Security.Cryptography;
using System.Text;
using App.Core.Diagnostics;

namespace App.Core.Stores;

/// <summary>
/// Keeps pictures that were fetched for games of stores whose own files only name an address for them.
/// A picture is fetched once, only from hosts the store is known to use, and only if it really is a picture.
/// </summary>
public sealed class ArtCache(string cacheFolder, HttpClient http, ILog log, TimeProvider time)
{
    private const long MaxBytes = 16 * 1024 * 1024;
    private static readonly TimeSpan RetryMissing = TimeSpan.FromDays(7);
    private static readonly string[] Extensions = [".jpg", ".png", ".webp"];

    private string Folder(string store, string id) => Path.Combine(cacheFolder, store, SafeName(id));

    /// <summary>A game's id as a folder name: itself when it is plain, otherwise a name made from it.</summary>
    public static string SafeName(string id) =>
        StoreFolders.IsPlainId(id, 80) && !id.StartsWith('.') ? id : Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(id)))[..32];

    public string? Find(string store, string id, string kind)
    {
        foreach (var extension in Extensions)
        {
            var file = Path.Combine(Folder(store, id), kind + extension);
            if (File.Exists(file)) return file;
        }
        return null;
    }

    /// <param name="hosts">The host names pictures of this store may come from. A name with a leading dot allows every host below it.</param>
    public async Task<string?> FetchAsync(string store, string id, string kind, string? address, IReadOnlyList<string> hosts, CancellationToken ct)
    {
        if (Find(store, id, kind) is { } have) return have;
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(uri.UserInfo)
            || !hosts.Any(h => h.StartsWith('.') ? uri.Host.EndsWith(h, StringComparison.OrdinalIgnoreCase) : uri.Host.Equals(h, StringComparison.OrdinalIgnoreCase)))
            return null;
        var folder = Folder(store, id);
        var missing = Path.Combine(folder, kind + ".none");
        try
        {
            if (File.Exists(missing) && time.GetUtcNow() - File.GetLastWriteTimeUtc(missing) < RetryMissing) return null;
            using var response = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            byte[]? bytes = null;
            if (response.IsSuccessStatusCode && response.Content.Headers.ContentLength is null or <= MaxBytes) bytes = await ReadLimitedAsync(response, ct).ConfigureAwait(false);
            var extension = bytes switch
            {
                [0xFF, 0xD8, ..] => ".jpg",
                [0x89, 0x50, 0x4E, 0x47, ..] => ".png",
                [(byte)'R', (byte)'I', (byte)'F', (byte)'F', _, _, _, _, (byte)'W', (byte)'E', (byte)'B', (byte)'P', ..] => ".webp",
                _ => null,
            };
            Directory.CreateDirectory(folder);
            if (extension is null)
            {
                if (response.StatusCode != HttpStatusCode.NotFound) log.Warn("store.art.refused", ("store", store), ("kind", kind), ("status", (int)response.StatusCode));
                await File.WriteAllBytesAsync(missing, [], ct).ConfigureAwait(false);
                File.SetLastWriteTimeUtc(missing, time.GetUtcNow().UtcDateTime);
                return null;
            }
            var file = Path.Combine(folder, kind + extension);
            await File.WriteAllBytesAsync(file + ".part", bytes!, ct).ConfigureAwait(false);
            File.Move(file + ".part", file, overwrite: true);
            File.Delete(missing);
            log.Info("store.art.fetched", ("store", store), ("kind", kind), ("bytes", bytes!.Length));
            return file;
        }
        catch (HttpRequestException e) { log.Warn("store.art.unreachable", ("store", store), ("error", e.HttpRequestError.ToString())); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { log.Warn("store.art.timeout", ("store", store)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log.Warn("store.art.not-saved", ("store", store), ("error", e.GetType().Name)); }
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
