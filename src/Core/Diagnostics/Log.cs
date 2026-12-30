using System.Text.Json;
using System.Text.Json.Nodes;

namespace App.Core.Diagnostics;

public enum LogLevel { Debug, Info, Warn, Error }

public interface ILog
{
    void Write(LogLevel level, string evt, params ReadOnlySpan<(string Key, object? Value)> fields);
}

public static class LogExtensions
{
    public static void Info(this ILog log, string evt, params ReadOnlySpan<(string, object?)> fields) => log.Write(LogLevel.Info, evt, fields);
    public static void Warn(this ILog log, string evt, params ReadOnlySpan<(string, object?)> fields) => log.Write(LogLevel.Warn, evt, fields);
    public static void Error(this ILog log, string evt, params ReadOnlySpan<(string, object?)> fields) => log.Write(LogLevel.Error, evt, fields);
}

public sealed class NullLog : ILog
{
    public static readonly NullLog Instance = new();
    public void Write(LogLevel level, string evt, params ReadOnlySpan<(string Key, object? Value)> fields) { }
}

/// <summary>
/// One JSON object per line. All processes of a session share the session ID, so their logs can be joined.
/// Logging must never break the app: write failures are swallowed.
/// </summary>
public sealed class JsonLog : ILog, IDisposable
{
    private readonly Lock _gate = new();
    private readonly TextWriter _writer;
    private readonly string _process;
    private readonly string _sessionId;
    private readonly TimeProvider _time;

    public JsonLog(TextWriter writer, string process, string sessionId, TimeProvider? time = null)
    {
        (_writer, _process, _sessionId, _time) = (writer, process, sessionId, time ?? TimeProvider.System);
    }

    public static JsonLog ToFile(string directory, string process, string sessionId, int keepFiles = 40)
    {
        Directory.CreateDirectory(directory);
        foreach (var old in new DirectoryInfo(directory).GetFiles("*.jsonl").OrderByDescending(f => f.LastWriteTimeUtc).Skip(keepFiles))
        {
            try { old.Delete(); } catch (IOException) { }
        }
        var path = Path.Combine(directory, $"{DateTime.UtcNow:yyyyMMdd-HHmmss}-{process}-{sessionId}.jsonl");
        var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        return new(new StreamWriter(stream) { AutoFlush = true }, process, sessionId);
    }

    public void Write(LogLevel level, string evt, params ReadOnlySpan<(string Key, object? Value)> fields)
    {
        var line = new JsonObject
        {
            ["t"] = _time.GetUtcNow().UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"),
            ["session"] = _sessionId,
            ["process"] = _process,
            ["level"] = level.ToString().ToLowerInvariant(),
            ["event"] = evt,
        };
        foreach (var (key, value) in fields) line[key] = ToNode(value);
        lock (_gate)
        {
            try { _writer.WriteLine(line.ToJsonString()); }
            catch (Exception e) when (e is IOException or ObjectDisposedException) { }
        }
    }

    private static JsonNode? ToNode(object? value) => value switch
    {
        null => null,
        bool b => b,
        int i => i,
        uint i => i,
        long l => l,
        double d => d,
        TimeSpan t => t.TotalMilliseconds,
        Exception e => $"{e.GetType().Name}: {e.Message}",
        _ => value.ToString(),
    };

    public void Dispose() { lock (_gate) _writer.Dispose(); }
}
