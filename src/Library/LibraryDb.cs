using System.Globalization;
using App.Core.Stores;
using Microsoft.Data.Sqlite;

namespace App.Library;

/// <summary>
/// The library's memory between starts, in one SQLite file. Everything in it can be fetched again, so a file
/// that cannot be read is set aside and a new one begun; nothing here is the only copy of anything.
/// </summary>
public sealed class LibraryDb : IDisposable
{
    private const int Schema = 1;
    private readonly Lock _gate = new();
    private readonly SqliteConnection _db;

    /// <summary>True when an unreadable file was found and set aside.</summary>
    public bool StartedAfresh { get; }

    /// <param name="path">The file, or null for a library that lives only as long as the process (the simulator).</param>
    public LibraryDb(string? path)
    {
        if (path is not null) Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        try
        {
            _db = Open(path);
        }
        catch (SqliteException) when (path is not null)
        {
            SqliteConnection.ClearAllPools();
            foreach (var file in new[] { path, path + "-wal", path + "-shm" })
                if (File.Exists(file)) File.Move(file, file + ".unreadable", overwrite: true);
            StartedAfresh = true;
            _db = Open(path);
        }
    }

    private static SqliteConnection Open(string? path)
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path ?? ":memory:", Pooling = false }.ToString());
        try
        {
            db.Open();
            Run(db, "PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL;");
            var version = Convert.ToInt32(Scalar(db, "PRAGMA user_version"), CultureInfo.InvariantCulture);
            // A file written by a newer version of the program is not ours to reinterpret. It is a cache: begin again.
            if (version > Schema) Run(db, "DROP TABLE IF EXISTS games; DROP TABLE IF EXISTS achievements; DROP TABLE IF EXISTS friends; DROP TABLE IF EXISTS notes;");
            Run(db, $"""
                CREATE TABLE IF NOT EXISTS games (
                    id TEXT PRIMARY KEY, store TEXT NOT NULL, store_game_id TEXT NOT NULL, title TEXT NOT NULL,
                    installed INTEGER NOT NULL, install_dir TEXT, state INTEGER NOT NULL, progress REAL, size_bytes INTEGER NOT NULL,
                    playtime_minutes INTEGER NOT NULL, last_played INTEGER, keep_explorer INTEGER NOT NULL, owned INTEGER NOT NULL,
                    cover TEXT, hero TEXT, logo TEXT, header TEXT);
                CREATE INDEX IF NOT EXISTS games_store ON games(store);
                CREATE TABLE IF NOT EXISTS achievements (
                    game_id TEXT NOT NULL, position INTEGER NOT NULL, id TEXT NOT NULL, name TEXT NOT NULL, description TEXT,
                    unlocked INTEGER NOT NULL, unlocked_at INTEGER, icon_url TEXT, hidden INTEGER NOT NULL, PRIMARY KEY (game_id, position));
                CREATE TABLE IF NOT EXISTS friends (
                    store TEXT NOT NULL, position INTEGER NOT NULL, id TEXT NOT NULL, name TEXT NOT NULL, status INTEGER NOT NULL,
                    game_title TEXT, game_id TEXT, avatar_url TEXT, last_seen INTEGER, PRIMARY KEY (store, position));
                CREATE TABLE IF NOT EXISTS notes (key TEXT PRIMARY KEY, value TEXT NOT NULL);
                PRAGMA user_version={Schema};
                """);
            return db;
        }
        catch
        {
            db.Dispose();
            throw;
        }
    }

    public IReadOnlyList<LibraryGame> LoadGames()
    {
        lock (_gate)
        {
            using var command = _db.CreateCommand();
            command.CommandText = "SELECT store, store_game_id, title, installed, install_dir, state, progress, size_bytes, playtime_minutes, last_played, keep_explorer, owned, cover, hero, logo, header FROM games";
            using var reader = command.ExecuteReader();
            var games = new List<LibraryGame>();
            while (reader.Read())
            {
                var state = reader.GetInt32(5);
                games.Add(new(new Game
                {
                    Store = reader.GetString(0), StoreGameId = reader.GetString(1), Title = reader.GetString(2), Installed = reader.GetInt64(3) != 0,
                    InstallDir = Text(reader, 4), State = Enum.IsDefined((InstallState)state) ? (InstallState)state : InstallState.Ready,
                    Progress = reader.IsDBNull(6) ? null : reader.GetDouble(6), SizeBytes = reader.GetInt64(7),
                    PlaytimeMinutes = reader.GetInt32(8), LastPlayed = Time(reader, 9), KeepExplorer = reader.GetInt64(10) != 0,
                }, new(Text(reader, 12), Text(reader, 13), Text(reader, 14), Text(reader, 15)), reader.GetInt64(11) != 0));
            }
            return games;
        }
    }

    /// <summary>Replaces everything known about one store's games, in one step.</summary>
    public void SaveStore(string store, IReadOnlyCollection<LibraryGame> games)
    {
        lock (_gate)
        {
            using var transaction = _db.BeginTransaction();
            Run(_db, "DELETE FROM games WHERE store=$store", transaction, ("$store", store));
            using var insert = _db.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = "INSERT OR REPLACE INTO games VALUES ($id,$store,$sid,$title,$installed,$dir,$state,$progress,$size,$playtime,$played,$keep,$owned,$cover,$hero,$logo,$header)";
            var names = new[] { "$id", "$store", "$sid", "$title", "$installed", "$dir", "$state", "$progress", "$size", "$playtime", "$played", "$keep", "$owned", "$cover", "$hero", "$logo", "$header" };
            var parameters = names.Select(n => insert.Parameters.Add(n, SqliteType.Text)).ToArray();
            foreach (var entry in games.Where(g => g.Game.Store == store))
            {
                var g = entry.Game;
                object?[] values = [g.Id, g.Store, g.StoreGameId, g.Title, g.Installed ? 1 : 0, g.InstallDir, (int)g.State, g.Progress, g.SizeBytes, g.PlaytimeMinutes,
                    g.LastPlayed?.ToUnixTimeSeconds(), g.KeepExplorer ? 1 : 0, entry.Owned ? 1 : 0, entry.Art.Cover, entry.Art.Hero, entry.Art.Logo, entry.Art.Header];
                for (var i = 0; i < values.Length; i++) parameters[i].Value = values[i] ?? DBNull.Value;
                insert.ExecuteNonQuery();
            }
            transaction.Commit();
        }
    }

    public void SaveArt(string gameId, GameArt art)
    {
        lock (_gate)
            Run(_db, "UPDATE games SET cover=$cover, hero=$hero, logo=$logo, header=$header WHERE id=$id", null,
                ("$cover", art.Cover), ("$hero", art.Hero), ("$logo", art.Logo), ("$header", art.Header), ("$id", gameId));
    }

    public IReadOnlyList<Achievement> LoadAchievements(string gameId)
    {
        lock (_gate)
        {
            using var command = _db.CreateCommand();
            command.CommandText = "SELECT id, name, description, unlocked, unlocked_at, icon_url, hidden FROM achievements WHERE game_id=$game ORDER BY position";
            command.Parameters.AddWithValue("$game", gameId);
            using var reader = command.ExecuteReader();
            var list = new List<Achievement>();
            while (reader.Read())
                list.Add(new(reader.GetString(0), reader.GetString(1), Text(reader, 2), reader.GetInt64(3) != 0, Time(reader, 4), Text(reader, 5), reader.GetInt64(6) != 0));
            return list;
        }
    }

    public void SaveAchievements(string gameId, IReadOnlyList<Achievement> achievements)
    {
        lock (_gate)
        {
            using var transaction = _db.BeginTransaction();
            Run(_db, "DELETE FROM achievements WHERE game_id=$game", transaction, ("$game", gameId));
            for (var i = 0; i < achievements.Count; i++)
            {
                var a = achievements[i];
                Run(_db, "INSERT INTO achievements VALUES ($game,$position,$id,$name,$description,$unlocked,$at,$icon,$hidden)", transaction,
                    ("$game", gameId), ("$position", i), ("$id", a.Id), ("$name", a.Name), ("$description", a.Description), ("$unlocked", a.Unlocked ? 1 : 0),
                    ("$at", a.UnlockedAt?.ToUnixTimeSeconds()), ("$icon", a.IconUrl), ("$hidden", a.Hidden ? 1 : 0));
            }
            transaction.Commit();
        }
    }

    public IReadOnlyList<Friend> LoadFriends(string store)
    {
        lock (_gate)
        {
            using var command = _db.CreateCommand();
            command.CommandText = "SELECT id, name, status, game_title, game_id, avatar_url, last_seen FROM friends WHERE store=$store ORDER BY position";
            command.Parameters.AddWithValue("$store", store);
            using var reader = command.ExecuteReader();
            var list = new List<Friend>();
            while (reader.Read())
            {
                var status = reader.GetInt32(2);
                list.Add(new(store, reader.GetString(0), reader.GetString(1), Enum.IsDefined((FriendStatus)status) ? (FriendStatus)status : FriendStatus.Offline,
                    Text(reader, 3), Text(reader, 4), Text(reader, 5), Time(reader, 6)));
            }
            return list;
        }
    }

    public void SaveFriends(string store, IReadOnlyList<Friend> friends)
    {
        lock (_gate)
        {
            using var transaction = _db.BeginTransaction();
            Run(_db, "DELETE FROM friends WHERE store=$store", transaction, ("$store", store));
            for (var i = 0; i < friends.Count; i++)
            {
                var f = friends[i];
                Run(_db, "INSERT INTO friends VALUES ($store,$position,$id,$name,$status,$title,$game,$avatar,$seen)", transaction,
                    ("$store", store), ("$position", i), ("$id", f.Id), ("$name", f.Name), ("$status", (int)f.Status), ("$title", f.GameTitle),
                    ("$game", f.GameId), ("$avatar", f.AvatarUrl), ("$seen", f.LastSeen?.ToUnixTimeSeconds()));
            }
            transaction.Commit();
        }
    }

    /// <summary>Small facts with a name, such as when something was last refreshed.</summary>
    public string? GetNote(string key)
    {
        lock (_gate) return Scalar(_db, "SELECT value FROM notes WHERE key=$key", ("$key", key)) as string;
    }

    public void SetNote(string key, string value)
    {
        lock (_gate) Run(_db, "INSERT INTO notes VALUES ($key,$value) ON CONFLICT(key) DO UPDATE SET value=excluded.value", null, ("$key", key), ("$value", value));
    }

    public void Dispose()
    {
        lock (_gate) _db.Dispose();
    }

    private static string? Text(SqliteDataReader reader, int column) => reader.IsDBNull(column) ? null : reader.GetString(column);

    private static DateTimeOffset? Time(SqliteDataReader reader, int column) =>
        reader.IsDBNull(column) || reader.GetInt64(column) is not (> 0 and < 253402300800) ? null : DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(column));

    private static void Run(SqliteConnection db, string sql, SqliteTransaction? transaction = null, params ReadOnlySpan<(string Name, object? Value)> values)
    {
        using var command = db.CreateCommand();
        command.CommandText = sql;
        command.Transaction = transaction;
        foreach (var (name, value) in values) command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        command.ExecuteNonQuery();
    }

    private static object? Scalar(SqliteConnection db, string sql, params ReadOnlySpan<(string Name, object? Value)> values)
    {
        using var command = db.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in values) command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return command.ExecuteScalar();
    }
}
