using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace App.Stores.Gog;

/// <param name="Cover">The address of an upright cover picture, as Galaxy noted it.</param>
/// <param name="Background">The address of a wide background picture.</param>
public sealed record GalaxyGame(string Id, string Title, int PlaytimeMinutes, DateTimeOffset? LastPlayed, string? Cover, string? Background);

/// <summary>
/// What GOG Galaxy 2 knows about the account's GOG games, read from a copy of the database Galaxy keeps on
/// the PC. GOG does not document the file; the tables used here are the ones Galaxy has had since 2.0, and
/// every one of them is looked for before it is used, so a changed file means "nothing known", not an error.
/// The account stays Galaxy's business: this program never sees a GOG password or token.
/// </summary>
public static class GalaxyDb
{
    public const string RelativePath = @"GOG.com\Galaxy\storage\galaxy-2.0.db";

    /// <param name="original">Galaxy's own file. It is never opened, only copied.</param>
    /// <param name="copy">Where the copy is kept between looks.</param>
    /// <returns>Null when there is no such file, or it is not what Galaxy 2 writes.</returns>
    /// <param name="failed">Told why the file could not be read, for the log.</param>
    public static IReadOnlyList<GalaxyGame>? Read(string original, string copy, Action<Exception>? failed = null)
    {
        try
        {
            if (!File.Exists(original)) return null;
            // Copied only when Galaxy changed it. A library of thousands of games is tens of megabytes. Galaxy
            // writes its latest changes into the files beside the database first, so all three are looked at.
            string[] suffixes = ["", "-wal", "-shm"];
            var stamp = string.Join('|', suffixes.Select(suffix => new FileInfo(original + suffix)).Select(f => f.Exists ? $"{f.Length}:{f.LastWriteTimeUtc.Ticks}" : "-"));
            var stampFile = copy + ".stamp";
            if (!File.Exists(copy) || !File.Exists(stampFile) || File.ReadAllText(stampFile) != stamp)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(copy))!);
                File.Delete(stampFile);
                foreach (var suffix in suffixes)
                {
                    if (File.Exists(original + suffix)) Copy(original + suffix, copy + suffix);
                    else File.Delete(copy + suffix);
                }
                File.WriteAllText(stampFile, stamp);
            }
            return ReadCopy(copy);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SqliteException or NotSupportedException)
        {
            failed?.Invoke(e);
            return null;
        }
    }

    // Galaxy has the file open while it runs, so the copy must not ask for it exclusively.
    private static void Copy(string from, string to)
    {
        using var source = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var target = new FileStream(to, FileMode.Create, FileAccess.Write, FileShare.None);
        source.CopyTo(target);
    }

    public static IReadOnlyList<GalaxyGame>? ReadCopy(string file)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Pooling = false }.ToString());
        db.Open();
        var tables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var list = db.CreateCommand())
        {
            list.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table'";
            using var reader = list.ExecuteReader();
            while (reader.Read()) tables.Add(reader.GetString(0));
        }
        if (!new[] { "ProductPurchaseDates", "GamePieces", "GamePieceTypes" }.All(tables.Contains)) return null;

        string Piece(string type) =>
            $"(SELECT p.value FROM GamePieces p JOIN GamePieceTypes t ON t.id = p.gamePieceTypeId WHERE p.releaseKey = d.gameReleaseKey AND t.type = '{type}' LIMIT 1)";
        var minutes = tables.Contains("GameTimes") ? "(SELECT MAX(minutesInGame) FROM GameTimes WHERE releaseKey = d.gameReleaseKey)" : "NULL";
        var played = tables.Contains("LastPlayedDates") ? "(SELECT MAX(lastPlayedDate) FROM LastPlayedDates WHERE gameReleaseKey = d.gameReleaseKey)" : "NULL";
        var hidden = tables.Contains("UserReleaseProperties") ? "(SELECT MAX(isHidden) FROM UserReleaseProperties WHERE releaseKey = d.gameReleaseKey)" : "NULL";

        var games = new Dictionary<string, GalaxyGame>(StringComparer.Ordinal);
        var addOns = new HashSet<string>(StringComparer.Ordinal);
        using var command = db.CreateCommand();
        command.CommandText = $"""
            SELECT DISTINCT d.gameReleaseKey, {Piece("title")}, {Piece("originalTitle")}, {Piece("dlcs")}, {Piece("originalImages")}, {minutes}, {played}, {hidden}
            FROM ProductPurchaseDates d WHERE d.gameReleaseKey LIKE 'gog\_%' ESCAPE '\'
            """;
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                var id = reader.GetString(0)["gog_".Length..];
                if (id.Length is 0 or > 20 || !id.All(char.IsAsciiDigit)) continue;
                foreach (var addOn in Strings(Json(reader, 3), "dlcs")) addOns.Add(addOn.StartsWith("gog_", StringComparison.Ordinal) ? addOn["gog_".Length..] : addOn);
                if (!reader.IsDBNull(7) && reader.GetInt64(7) != 0) continue;
                var title = Field(Json(reader, 1), "title") ?? Field(Json(reader, 2), "title");
                if (string.IsNullOrWhiteSpace(title)) continue;
                var images = Json(reader, 4);
                games[id] = new(id, App.Core.Stores.Titles.Clean(title), reader.IsDBNull(5) ? 0 : (int)Math.Clamp(reader.GetInt64(5), 0, int.MaxValue),
                    When(reader, 6), Field(images, "verticalCover"), Field(images, "background"));
            }
        }
        foreach (var addOn in addOns) games.Remove(addOn);
        return [.. games.Values];
    }

    private static JsonElement? Json(SqliteDataReader reader, int column)
    {
        if (reader.IsDBNull(column)) return null;
        try
        {
            using var document = JsonDocument.Parse(reader.GetString(column));
            return document.RootElement.ValueKind == JsonValueKind.Object ? document.RootElement.Clone() : null;
        }
        catch (Exception e) when (e is JsonException or InvalidCastException) { return null; }
    }

    private static string? Field(JsonElement? json, string name) =>
        json is { } o && o.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static IReadOnlyList<string> Strings(JsonElement? json, string name) =>
        json is { } o && o.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array
            ? [.. value.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.String).Select(v => v.GetString()!)] : [];

    // Galaxy has written the date as text and as seconds since 1970 in different versions.
    private static DateTimeOffset? When(SqliteDataReader reader, int column)
    {
        if (reader.IsDBNull(column)) return null;
        var value = reader.GetValue(column);
        if (value is long seconds) return seconds > 0 && seconds < 4_102_444_800 ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null;
        return value is string text && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at)
            && at.Year > 1990 ? at : null;
    }
}
