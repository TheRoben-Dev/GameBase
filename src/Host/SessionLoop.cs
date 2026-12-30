using App.Core.Session;

namespace App.Host;

/// <summary>Owns the session thread. Steps on new work at once, and otherwise at a slow fixed pace.</summary>
public static class SessionLoop
{
    private static readonly TimeSpan Idle = TimeSpan.FromMilliseconds(100);

    public static Task RunAsync(SessionEngine engine, Action? beforeStep, CancellationToken ct) => Task.Factory.StartNew(() =>
    {
        using var wake = new AutoResetEvent(false);
        void Wake() { try { wake.Set(); } catch (ObjectDisposedException) { } }
        engine.WorkAvailable += Wake;
        using var registration = ct.Register(Wake);
        try
        {
            while (!ct.IsCancellationRequested)
            {
                beforeStep?.Invoke();
                engine.Step();
                wake.WaitOne(Idle);
            }
        }
        finally { engine.WorkAvailable -= Wake; }
    }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
}
