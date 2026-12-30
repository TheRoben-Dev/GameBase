using System.Text.Json;
using App.Core.Platform;

namespace App.Core.Safety;

/// <summary>The system state from before a session. It is written to disk before anything is changed.</summary>
public sealed record SessionSnapshot
{
    public int Version { get; init; } = 1;
    public required string SessionId { get; init; }
    public required DateTimeOffset TakenAt { get; init; }
    public IReadOnlyList<DisplayState> Displays { get; init; } = [];
    public Guid? PowerPlan { get; init; }
    /// <summary>False for people who run a different shell. Explorer is then not started on restore.</summary>
    public bool ShellWasRunning { get; init; } = true;

    public static SessionSnapshot Capture(string sessionId, PlatformServices os, DateTimeOffset now, Action<string, Exception> failed)
    {
        T Try<T>(string what, Func<T> read, T fallback)
        {
            try { return read(); }
            catch (Exception e) { failed(what, e); return fallback; }
        }
        return new()
        {
            SessionId = sessionId,
            TakenAt = now,
            Displays = Try("display", os.Display.Capture, []),
            PowerPlan = Try("power", () => os.Power.ActivePlan, null),
            ShellWasRunning = Try("shell", () => os.Shell.State == ShellState.Running, true),
        };
    }
}

/// <summary>
/// The snapshot file. While it exists, a session has changed the system and a restore is still owed.
/// </summary>
public sealed class SnapshotStore(string path)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public string Path => path;
    public bool Exists => File.Exists(path);

    /// <summary>Writes through to the disk and replaces the file in one step, so a crash can't leave half a file.</summary>
    public void Save(SessionSnapshot snapshot)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        var temporary = path + ".tmp";
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, snapshot, Json);
            stream.Flush(flushToDisk: true);
        }
        File.Move(temporary, path, overwrite: true);
    }

    /// <summary>Null when there is no file or it can't be read. A damaged file still means that a restore is owed.</summary>
    public SessionSnapshot? Load()
    {
        try { return Exists ? JsonSerializer.Deserialize<SessionSnapshot>(File.ReadAllText(path), Json) : null; }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }

    public void Delete()
    {
        try { File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
