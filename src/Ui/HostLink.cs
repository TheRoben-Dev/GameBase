using System.Collections.Concurrent;
using App.Protocol;

namespace App.Ui;

/// <summary>
/// The UI's connection to the Host. All pipe work happens on background threads; everything that comes back is
/// queued and handed out by <see cref="Pump"/> on the main thread, so no frame ever waits for the Host.
/// </summary>
public sealed class HostLink : IDisposable
{
    private readonly ConcurrentQueue<Action> _main = new();
    private readonly CancellationTokenSource _stop = new();
    private HostClient? _client;

    public Welcome? Welcome { get; private set; }
    public bool Lost { get; private set; }

    public event Action<Welcome>? Ready;
    public event Action<HostMessage>? Message;
    /// <summary>The Host is gone, or never answered. The desktop is being restored without us; the UI closes.</summary>
    public event Action<string>? Gone;

    public void Connect(string pipe, long windowHandle, TimeSpan patience)
    {
        Task.Run(async () =>
        {
            var deadline = DateTime.UtcNow + patience;
            while (!_stop.IsCancellationRequested)
            {
                try
                {
                    var client = await HostClient.ConnectAsync(pipe, "ui", windowHandle, TimeSpan.FromSeconds(2), _stop.Token,
                        message => _main.Enqueue(() => Message?.Invoke(message)));
                    client.Disconnected += _ => _main.Enqueue(() => Fail("connection lost"));
                    _client = client;
                    _main.Enqueue(() => { Welcome = client.Welcome; Ready?.Invoke(client.Welcome); });
                    return;
                }
                catch (OperationCanceledException) { return; }
                catch (Exception e) when (e is TimeoutException or IOException or ProtocolException or UnauthorizedAccessException)
                {
                    if (DateTime.UtcNow > deadline || e is ProtocolException)
                    {
                        _main.Enqueue(() => Fail(e is ProtocolException ? e.Message : "no host answered"));
                        return;
                    }
                    await Task.Delay(250);
                }
            }
        });
    }

    private void Fail(string reason)
    {
        if (Lost) return;
        Lost = true;
        Gone?.Invoke(reason);
    }

    /// <summary>Sends a request. The answer, or the failure, arrives on the main thread.</summary>
    public void Send(Request request, Action<HostMessage>? reply = null, Action<string>? failed = null)
    {
        if (_client is not { } client || Lost) return;
        Task.Run(async () =>
        {
            try
            {
                var answer = await client.SendAsync(request, _stop.Token);
                if (reply is not null) _main.Enqueue(() => reply(answer));
            }
            catch (OperationCanceledException) { }
            catch (ProtocolException e)
            {
                if (failed is not null) _main.Enqueue(() => failed(e.Message));
            }
        });
    }

    /// <summary>Runs what has arrived since the last frame. Called once per frame on the main thread.</summary>
    public void Pump()
    {
        while (_main.TryDequeue(out var action)) action();
    }

    public void Dispose()
    {
        _stop.Cancel();
        // The pipe is closed in the background, so that quitting never waits for a Host that no longer answers.
        if (_client is { } client) Task.Run(async () => { try { await client.DisposeAsync(); } catch (Exception) { } });
    }
}
