using System.IO.Pipes;
using System.Text.Json;
using System.Threading.Channels;
using App.Core;
using App.Core.Diagnostics;
using App.Core.Platform;
using App.Core.Session;
using App.Core.Stores;
using App.Platform.Sim;
using App.Protocol;

namespace App.Host;

/// <summary>Accepts UI connections, validates every request and translates between the protocol and the engine.</summary>
public sealed class HostServer(string pipeName, string sessionId, string platform, SessionEngine engine,
    IReadOnlyList<IStoreProvider> stores, ILog log, Func<Hello, (WindowHandle Window, int Pid)>? mapUi = null,
    Action<Core.Input.InputSignal>? simulateSignal = null, DiagnosticsExport? diagnostics = null,
    Core.Updates.Updater? updater = null, Action? startDemo = null)
{
    private const int MaxClients = 4;
    private readonly Lock _gate = new();
    private readonly List<Channel<HostMessage>> _clients = [];
    private CancellationToken _stop;
    private volatile IReadOnlyDictionary<string, (Game Game, IStoreProvider Store)> _games =
        new Dictionary<string, (Game, IStoreProvider)>();

    /// <summary>Loads every store. A failing store is logged and skipped.</summary>
    public async Task LoadLibraryAsync(CancellationToken ct)
    {
        var games = new Dictionary<string, (Game, IStoreProvider)>();
        foreach (var store in stores)
        {
            try
            {
                await foreach (var game in store.GetInstalledAsync(ct)) games[game.Id] = (game, store);
                if (store.Features.HasFlag(StoreFeatures.OwnedGames))
                    await foreach (var game in store.GetOwnedAsync(ct)) games.TryAdd(game.Id, (game, store));
            }
            catch (Exception e) when (e is not OperationCanceledException) { log.Warn("store.failed", ("store", store.Id), ("error", e)); }
        }
        _games = games;
        log.Info("library.loaded", ("games", games.Count));
    }

    public async Task RunAsync(CancellationToken ct)
    {
        _stop = ct;
        engine.Changed += Broadcast;
        engine.Signal += BroadcastSignal;
        if (updater is not null) updater.Changed += BroadcastUpdates;
        var connections = new List<Task>();
        try
        {
            while (!ct.IsCancellationRequested)
            {
                connections.RemoveAll(c => c.IsCompleted);
                if (connections.Count >= MaxClients) { await Task.WhenAny(connections).WaitAsync(ct); continue; }
                var pipe = new NamedPipeServerStream(pipeName, PipeDirection.InOut, MaxClients, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                try { await pipe.WaitForConnectionAsync(ct); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    log.Warn("ipc.accept-failed", ("error", e));
                    await pipe.DisposeAsync();
                    await Task.Delay(100, ct);
                    continue;
                }
                catch { await pipe.DisposeAsync(); throw; }
                connections.Add(ServeAsync(pipe, ct));
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            engine.Changed -= Broadcast;
            engine.Signal -= BroadcastSignal;
            if (updater is not null) updater.Changed -= BroadcastUpdates;
        }
        await Task.WhenAll(connections);
    }

    private async Task ServeAsync(NamedPipeServerStream pipe, CancellationToken stop)
    {
        // A client that stops reading must not grow the host's memory or stall others, so its queue is bounded.
        var outbox = Channel.CreateBounded<HostMessage>(256);
        using var closed = CancellationTokenSource.CreateLinkedTokenSource(stop);
        var writer = Task.Run(async () =>
        {
            try
            {
                await foreach (var message in outbox.Reader.ReadAllAsync(closed.Token))
                    await Frames.WriteAsync(pipe, message, ProtocolJson.Default.HostMessage, closed.Token);
            }
            catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException) { await closed.CancelAsync(); }
        }, CancellationToken.None);

        var greeted = false;
        try
        {
            while (await Frames.ReadAsync(pipe, ProtocolJson.Default.Request, ProtocolInfo.MaxRequestBytes, closed.Token) is { } request)
            {
                if (!greeted)
                {
                    var refusal = request is not Hello h ? "The first message must be hello"
                        : h.Protocol != ProtocolInfo.Version ? $"Host speaks protocol {ProtocolInfo.Version}, client {h.Protocol}" : null;
                    if (refusal is not null)
                    {
                        outbox.Writer.TryWrite(new Failure("protocol", refusal) { Seq = request.Seq });
                        break;
                    }
                    greeted = true;
                    lock (_gate) _clients.Add(outbox);
                }
                var reply = Handle(request) with { Seq = request.Seq };
                if (request.Seq != 0 && !outbox.Writer.TryWrite(reply)) break;
                if (request is Hello) outbox.Writer.TryWrite(ToMessage(engine.View));
            }
        }
        catch (ProtocolException e)
        {
            // After a bad frame the stream position can't be trusted, so the connection ends.
            log.Warn("ipc.bad-frame", ("error", e));
            outbox.Writer.TryWrite(new Failure("protocol", e.Message));
        }
        catch (Exception e) when (e is IOException or OperationCanceledException) { }
        finally
        {
            lock (_gate) _clients.Remove(outbox);
            outbox.Writer.TryComplete();
            await Task.WhenAny(writer, Task.Delay(1000, CancellationToken.None));
            await closed.CancelAsync();
            await pipe.DisposeAsync();
            await writer;
        }
    }

    private HostMessage Handle(Request request)
    {
        switch (request)
        {
            case Hello hello:
                // The simulator maps the UI to a window in its own world, because it can't see real ones.
                var (window, pid) = mapUi?.Invoke(hello) ?? (new(hello.WindowHandle), hello.ProcessId);
                if (!window.IsNone) engine.SetUiWindow(window, pid);
                return new Welcome(ProtocolInfo.Version, AppInfo.Name, AppInfo.Version, sessionId, platform,
                    stores.OfType<SimStore>().Any() ? SimScenarios.All : [], Features);
            case GetLibrary:
                return new LibraryData([.. _games.Values.Select(g => new GameDto(g.Game.Id, g.Game.Store, g.Game.Title,
                    g.Game.Installed, g.Game.PlaytimeMinutes, g.Game.LastPlayed))]);
            case EnterSession:
                engine.Enter();
                return new Ack();
            case ExitSession:
                engine.Exit("ui");
                return new Ack();
            case LaunchGame launch:
                if (launch.GameId.Length > ProtocolInfo.MaxIdLength || !_games.TryGetValue(launch.GameId, out var entry))
                    return new Failure("not-found", "Unknown game");
                if (!entry.Game.Installed) return new Failure("invalid", "The game is not installed");
                engine.StartGame(entry.Game, ct => entry.Store.LaunchAsync(entry.Game, ct));
                return new Ack();
            case ChooseLaunch choose:
                LaunchChoice? choice = choose.Choice switch
                {
                    "keepWaiting" => LaunchChoice.KeepWaiting,
                    "showWindows" => LaunchChoice.ShowWindows,
                    "cancel" => LaunchChoice.Cancel,
                    _ => null,
                };
                if (choice is null) return new Failure("invalid", "Unknown choice");
                engine.Choose(choice.Value);
                return new Ack();
            case OpenUi: engine.OpenUi(); return new Ack();
            case ReturnToGame: engine.ReturnToGame(); return new Ack();
            case CloseGame close: engine.CloseGame(close.Force); return new Ack();
            case ResolveAttention resolve: engine.ResolveAttention(resolve.Id, resolve.Show); return new Ack();
            case ExportDiagnostics export:
                if (diagnostics is null) return new Failure("unsupported", "No diagnostics export in this host");
                try
                {
                    var result = export.Preview ? diagnostics.Preview() : diagnostics.Write();
                    log.Info("diagnostics.export", ("preview", export.Preview), ("files", result.Entries.Count));
                    return new DiagnosticsData(result.Path, [.. result.Entries.Select(e => new DiagnosticsEntryDto(e.Name, e.Bytes, e.Contains))]);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    log.Warn("diagnostics.failed", ("error", e));
                    return new Failure("failed", "The diagnostics file could not be written");
                }
            case ReportFrames frames:
                if (frames.When is not ("startup" or "idle" or "leaving") || frames.Frames < 0 || frames.Missed < 0
                    || !new[] { frames.WorstFrameMs, frames.WorstWorkMs, frames.AverageWorkMs, frames.RefreshHz }.All(v => double.IsFinite(v) && v >= 0))
                    return new Failure("invalid", "Not a frame report");
                log.Info("ui.frames", ("when", frames.When), ("frames", frames.Frames), ("missed", frames.Missed), ("worstFrameMs", Math.Round(frames.WorstFrameMs, 1)),
                    ("worstWorkMs", Math.Round(frames.WorstWorkMs, 2)), ("averageWorkMs", Math.Round(frames.AverageWorkMs, 3)), ("refreshHz", Math.Round(frames.RefreshHz, 1)));
                return new Ack();
            case StartDemo:
                if (startDemo is null) return new Failure("unsupported", "No demo in this host");
                log.Info("demo.requested");
                startDemo();
                return new Ack();
            case GetUpdates:
                return updater is null ? new Failure("unsupported", "No updates in this host") : ToMessage(updater.Status);
            case ChooseUpdates choose:
                if (updater is not { Status.Supported: true }) return new Failure("unsupported", "No updates in this host");
                updater.Choose(choose.Automatic, _stop);
                return ToMessage(updater.Status);
            case SimControl sim:
                if (stores.OfType<SimStore>().FirstOrDefault() is not { } store) return new Failure("unsupported", "Not a simulator host");
                if (sim.Scenario is not null && !SimScenarios.All.Contains(sim.Scenario)) return new Failure("invalid", "Unknown scenario");
                if (sim.Signal is not (null or "menu" or "exit" or "pointer")) return new Failure("invalid", "Unknown signal");
                if (sim.Signal is null) store.ForcedScenario = sim.Scenario;
                else simulateSignal?.Invoke(sim.Signal switch
                {
                    "menu" => Core.Input.InputSignal.Menu,
                    "pointer" => Core.Input.InputSignal.Pointer,
                    _ => Core.Input.InputSignal.Exit,
                });
                return new Ack();
            default:
                return new Failure("unsupported", "Unknown request");
        }
    }

    private string[] Features => [.. new[] { startDemo is not null ? "demo" : null, updater is { Status.Supported: true } ? "updates" : null }.OfType<string>()];

    private void BroadcastUpdates(Core.Updates.UpdateStatus status) => Send(ToMessage(status));

    private static UpdatesChanged ToMessage(Core.Updates.UpdateStatus s) => new(Camel(s.Choice), s.Current, s.Available, s.Ready, s.Problem);

    private void BroadcastSignal(Core.Input.InputSignal signal) => Send(new InputSignaled(Camel(signal)));

    private void Broadcast(SessionView view) => Send(ToMessage(view));

    private void Send(HostMessage message)
    {
        lock (_gate)
            foreach (var client in _clients)
                if (!client.Writer.TryWrite(message)) client.Writer.TryComplete();
    }

    private static SessionChanged ToMessage(SessionView v) => new(Camel(v.State), v.GameId, v.Phase is { } p ? Camel(p) : null,
        v.LaunchTimedOut, v.Online, [.. v.Attention.Select(a => new AttentionDto(a.Id, a.Process, a.Title, a.Reason))], v.LastError, v.Guarded, v.Notices);

    private static string Camel<T>(T value) where T : struct, Enum => JsonNamingPolicy.CamelCase.ConvertName(value.ToString());
}
