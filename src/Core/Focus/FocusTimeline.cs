using System.Text.Json;
using System.Text.Json.Serialization;
using App.Core.Platform;

namespace App.Core.Focus;

/// <summary>One foreground change and what was done about it. Holds everything needed to replay the decision.</summary>
public sealed record FocusRecord
{
    public required DateTimeOffset At { get; init; }
    public required string State { get; init; }
    public string? GameId { get; init; }
    public required WindowInfo Window { get; init; }
    /// <summary>What the window's process was to the session: "own", "game" or "other". Rules can't know this, so a replay needs it.</summary>
    public string Relation { get; init; } = "other";
    public required WindowClass Class { get; init; }
    public required string Rule { get; init; }
    public required FocusAction Action { get; init; }
    /// <summary>The way focus was taken back, when it had to be.</summary>
    public string? Method { get; init; }
    public bool? Restored { get; init; }
    public double TookMs { get; init; }
}

/// <summary>Recent foreground changes in memory, and optionally every one of them in a JSON Lines file.</summary>
public sealed class FocusTimeline(TextWriter? writer = null, int capacity = 2000)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly Queue<FocusRecord> _records = new();

    public IReadOnlyCollection<FocusRecord> Records => _records;

    public void Add(FocusRecord record)
    {
        if (_records.Count == capacity) _records.Dequeue();
        _records.Enqueue(record);
        try { writer?.WriteLine(Serialize(record)); } catch (IOException) { }
    }

    public static string Serialize(FocusRecord record) => JsonSerializer.Serialize(record, Json);

    public static IEnumerable<FocusRecord> Read(TextReader reader)
    {
        while (reader.ReadLine() is { } line)
            if (line.Length > 0 && JsonSerializer.Deserialize<FocusRecord>(line, Json) is { } record) yield return record;
    }
}
