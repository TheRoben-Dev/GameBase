using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace App.Protocol;

public sealed class ProtocolException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>A frame is a 4-byte little-endian length followed by that many bytes of UTF-8 JSON.</summary>
public static class Frames
{
    public static async Task WriteAsync<T>(Stream stream, T message, JsonTypeInfo<T> type, CancellationToken ct)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(message, type);
        var frame = new byte[4 + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, body.Length);
        body.CopyTo(frame, 4);
        await stream.WriteAsync(frame, ct);
        await stream.FlushAsync(ct);
    }

    /// <returns>Null when the peer closed the connection between frames.</returns>
    /// <exception cref="ProtocolException">The frame is oversized, cut off or not a known message.</exception>
    public static async Task<T?> ReadAsync<T>(Stream stream, JsonTypeInfo<T> type, int maxBytes, CancellationToken ct) where T : class
    {
        var header = new byte[4];
        var read = await stream.ReadAtLeastAsync(header, 4, throwOnEndOfStream: false, ct);
        if (read == 0) return null;
        if (read < 4) throw new ProtocolException("Connection closed inside a frame header");
        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length <= 0 || length > maxBytes) throw new ProtocolException($"Frame length {length} is outside 1..{maxBytes}");
        var body = new byte[length];
        try { await stream.ReadExactlyAsync(body, ct); }
        catch (EndOfStreamException e) { throw new ProtocolException("Connection closed inside a frame", e); }
        try { return JsonSerializer.Deserialize(body, type) ?? throw new ProtocolException("Empty message"); }
        catch (Exception e) when (e is JsonException or NotSupportedException)
        { throw new ProtocolException("Message could not be read", e); }
    }
}
