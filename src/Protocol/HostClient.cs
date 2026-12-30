using System.Collections.Concurrent;
using System.IO.Pipes;

namespace App.Protocol;

/// <summary>
/// The UI's end of the connection. .NET implements named pipes with Unix sockets on macOS and Linux, so one transport
/// serves every platform. CurrentUserOnly makes both ends check that the peer runs as the same user:
/// https://learn.microsoft.com/dotnet/api/system.io.pipes.pipeoptions
/// </summary>
public sealed class HostClient : IAsyncDisposable
{
    private readonly NamedPipeClientStream _pipe;
    private readonly ConcurrentDictionary<int, TaskCompletionSource<HostMessage>> _waiting = new();
    private readonly SemaphoreSlim _write = new(1, 1);
    private readonly CancellationTokenSource _stop = new();
    private Task _reader = Task.CompletedTask;
    private int _seq;

    private HostClient(NamedPipeClientStream pipe) => _pipe = pipe;

    public Welcome Welcome { get; private set; } = null!;
    /// <summary>Unrequested messages, raised on a background thread.</summary>
    public event Action<HostMessage>? Received;
    public event Action<Exception?>? Disconnected;

    public static async Task<HostClient> ConnectAsync(string pipeName, string clientName, long windowHandle,
        TimeSpan timeout, CancellationToken ct = default, Action<HostMessage>? received = null)
    {
        var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        var client = new HostClient(pipe);
        if (received is not null) client.Received += received;
        try
        {
            await pipe.ConnectAsync(timeout, ct);
            client._reader = Task.Run(client.ReadLoopAsync, CancellationToken.None);
            var reply = await client.SendAsync(new Hello(ProtocolInfo.Version, clientName, Environment.ProcessId, windowHandle), ct);
            client.Welcome = (Welcome)reply;
            return client;
        }
        catch
        {
            await client.DisposeAsync();
            throw;
        }
    }

    /// <exception cref="ProtocolException">The host rejected the request or the connection was lost.</exception>
    public async Task<HostMessage> SendAsync(Request request, CancellationToken ct = default)
    {
        var seq = Interlocked.Increment(ref _seq);
        var reply = new TaskCompletionSource<HostMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        _waiting[seq] = reply;
        try
        {
            await _write.WaitAsync(ct);
            try { await Frames.WriteAsync(_pipe, request with { Seq = seq }, ProtocolJson.Default.Request, ct); }
            finally { _write.Release(); }
            if (_reader.IsCompleted) throw new ProtocolException("Not connected to the host");
            var message = await reply.Task.WaitAsync(ct);
            return message is Failure f ? throw new ProtocolException($"{f.Code}: {f.Message}") : message;
        }
        catch (IOException e) { throw new ProtocolException("Connection to the host was lost", e); }
        finally { _waiting.TryRemove(seq, out _); }
    }

    private async Task ReadLoopAsync()
    {
        Exception? error = null;
        try
        {
            while (await Frames.ReadAsync(_pipe, ProtocolJson.Default.HostMessage, ProtocolInfo.MaxEventBytes, _stop.Token) is { } message)
            {
                if (message.Seq != 0 && _waiting.TryRemove(message.Seq, out var waiter)) waiter.TrySetResult(message);
                else if (message.Seq == 0) Received?.Invoke(message);
            }
        }
        catch (Exception e) when (e is IOException or ProtocolException or OperationCanceledException or ObjectDisposedException) { error = e; }
        foreach (var waiter in _waiting.Values) waiter.TrySetException(new ProtocolException("Connection to the host was lost", error));
        if (!_stop.IsCancellationRequested) Disconnected?.Invoke(error);
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        await _pipe.DisposeAsync();
        await _reader;
    }
}
