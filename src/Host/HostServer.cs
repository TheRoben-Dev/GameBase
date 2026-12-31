using System.Diagnostics;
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
    App.Library.LibraryService library, ILog log, Func<Hello, (WindowHandle Window, int Pid)>? mapUi = null,
    Action<Core.Input.InputSignal>? simulateSignal = null, DiagnosticsExport? diagnostics = null,
    Core.Updates.Updater? updater = null, Action? startDemo = null, Action? refreshLibrary = null,
    Action<Core.Input.PadState>? reportPad = null, string? settingsFile = null, IAudioControl? audio = null, Func<PowerAction, bool>? power = null,
    Core.Config.GameChoices? choices = null, IProgramList? programs = null, bool strictDesktop = false, IDisplayController? display = null,
    IQuickSettings? quick = null, SessionPower? plans = null, IFrameMeter? frames = null, bool processorLimit = false,
    IProcessTracker? processes = null, bool askSessionInSimulator = false, Core.Config.PinLock? hiddenPin = null)
{
    // The hidden games are part of the library only between the right PIN and the next lock.
    private volatile bool _hiddenUnlocked;
    private const int MaxClients = 4;
    private readonly Lock _gate = new();
    private readonly List<Channel<HostMessage>> _clients = [];
    private CancellationToken _stop;
    private long _libraryDue;
    private IReadOnlyList<StartMenuProgram> _programs = [];
    private long? _programsAt;

    public async Task RunAsync(CancellationToken ct)
    {
        _stop = ct;
        engine.Changed += Broadcast;
        engine.Signal += BroadcastSignal;
        if (updater is not null) updater.Changed += BroadcastUpdates;
        library.Changed += LibraryChanged;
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
        // What asks Windows or a file for something waits its turn here, one after the other and off the reading
        // loop. Whatever such a request runs into, the loop goes on reading: leaving, starting and ending a game and
        // the menu over a game never stand behind it.
        var slow = Task.CompletedTask;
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
                if (HandleLater(request) is { } later)
                {
                    // Answers that need a store's servers come when they come; the connection stays free meanwhile.
                    _ = ReplyLater(later, request, outbox.Writer);
                    continue;
                }
                if (!Urgent(request))
                {
                    var queued = request;
                    slow = slow.ContinueWith(_ => { if (queued.Seq != 0) outbox.Writer.TryWrite(Answer(queued)); else Answer(queued); },
                        CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
                    continue;
                }
                // A game starts with what was set just before it, such as its display. That is given a moment to
                // be stored, and no more than a moment.
                if (request is LaunchGame && !slow.IsCompleted) await Task.WhenAny(slow, Task.Delay(500, closed.Token));
                var reply = Answer(request);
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

    /// <summary>Requests that only hand the session engine a command, or read what is in memory. They are answered at once, in the order they came.</summary>
    private static bool Urgent(Request request) => request is Hello or GetLibrary or EnterSession or ExitSession or LaunchGame or ChooseLaunch
        or OpenUi or ReturnToGame or CloseGame or ResolveAttention or TypeText or ReportPad or ReportFrames or PowerOff or StartDemo or SimControl;

    private static readonly TimeSpan SlowRequest = TimeSpan.FromSeconds(3);

    /// <summary>Handles one request. A request that fails costs its own answer and nothing else; one that takes long is named in the log while it still runs.</summary>
    private HostMessage Answer(Request request)
    {
        var name = request.GetType().Name;
        var done = 0;
        var started = Stopwatch.GetTimestamp();
        if (!Urgent(request))
            _ = Task.Delay(SlowRequest).ContinueWith(_ => { if (Volatile.Read(ref done) == 0) log.Warn("ipc.request-slow", ("request", name), ("running", true)); }, TaskScheduler.Default);
        try { return Handle(request) with { Seq = request.Seq }; }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            log.Warn("ipc.request-failed", ("request", name), ("error", e));
            return new Failure("failed", "The request could not be answered") { Seq = request.Seq };
        }
        finally
        {
            Volatile.Write(ref done, 1);
            if (Stopwatch.GetElapsedTime(started) is var took && took > TimeSpan.FromSeconds(1))
                log.Warn("ipc.request-slow", ("request", name), ("ms", (int)took.TotalMilliseconds));
            else if (request is EnterSession or ExitSession or LaunchGame or PowerOff or StartDemo) log.Info("ipc.request", ("request", name));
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
                // A UI that starts, or starts again, begins without the hidden games.
                _hiddenUnlocked = false;
                return new Welcome(ProtocolInfo.Version, AppInfo.Name, AppInfo.Version, sessionId, platform,
                    library.Stores.OfType<SimStore>().Any() ? SimScenarios.All : [], Features);
            case GetLibrary:
                return ToMessage(library);
            case RefreshLibrary:
                refreshLibrary?.Invoke();
                return new Ack();
            case InstallGame install:
                if (Installer(install.GameId) is not var (installer, toInstall)) return new Failure("not-found", "Unknown game, or a store that cannot install");
                return Asked(installer.Install(toInstall));
            case UninstallGame uninstall:
                if (Installer(uninstall.GameId) is not var (uninstaller, toRemove)) return new Failure("not-found", "Unknown game, or a store that cannot install");
                if (engine.View.GameId == uninstall.GameId) return new Failure("invalid", "The game is running");
                return Asked(uninstaller.Uninstall(toRemove));
            case OpenInStore open:
                return OpenInStore(open);
            case SignOutStore signOut:
                if (library.Stores.FirstOrDefault(s => s.Id == signOut.Store) is not IStoreSignIn account) return new Failure("not-found", "Unknown store, or one without sign-in");
                account.SignOut();
                refreshLibrary?.Invoke();
                return new Ack();
            case EnterSession:
                engine.Enter();
                return new Ack();
            case ExitSession:
                engine.Exit("ui");
                return new Ack();
            case LaunchGame launch:
                if (launch.GameId.Length > ProtocolInfo.MaxIdLength || library.Find(launch.GameId) is not { } entry || library.StoreOf(entry) is not { } launcher)
                    return new Failure("not-found", "Unknown game");
                if (!entry.Game.Installed) return new Failure("invalid", "The game is not installed");
                // Windows starts a packaged app itself, on the user's own desktop. From a session desktop nobody would see it.
                if (strictDesktop && entry.Game.Store == StoreIds.Xbox) return new Failure("strict", "Packaged apps can't run in strict mode");
                // The user's own setting for this game adds to what its store says about it.
                var toStart = entry.Game with { KeepExplorer = Choice(entry.Game.Id).KeepShell ?? entry.Game.KeepExplorer, Display = Choice(entry.Game.Id).Display };
                engine.StartGame(toStart, ct => launcher.LaunchAsync(entry.Game, ct));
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
            case GetInterrupters:
                if (processes is null) return new Failure("unsupported", "This host can't see what is running");
                return new InterruptersData([.. Core.Focus.Interrupters.On(processes.Snapshot().Select(p => p.Name))
                    .Select(i => new InterrupterDto(i.Program.Id, i.Program.Name, Camel(i.Program.Kind), i.Program.Does, i.Program.TurnOff, i.Running, i.Program.SettingsUri is not null))]);
            case OpenInterrupterSettings open:
                // The address comes from our own list and never from the request.
                if (processes is null || Core.Focus.Interrupters.Find(open.Id) is not { SettingsUri: { } address }) return new Failure("not-found", "Nothing to open for that");
                engine.WelcomeNextWindow();
                try { processes.OpenUri(address); }
                catch (Exception e) when (e is global::System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
                {
                    log.Warn("interrupters.open-failed", ("id", open.Id), ("error", e.Message));
                    return new Failure("failed", "Windows did not open its settings");
                }
                log.Info("interrupters.opened", ("id", open.Id));
                return new Ack();
            case TypeText typed:
                if (typed.Text is not null && !Core.Input.TypedText.IsValid(typed.Text)) return new Failure("invalid", "One line of at most 256 characters");
                engine.TypeText(typed.Text);
                return new Ack();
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
            case ReportPad pad:
                if (reportPad is null) return new Failure("unsupported", "Controller reports are switched off in this host");
                if (!Core.Input.ReportedPad.IsValid(pad.Buttons, pad.LeftX, pad.LeftY, pad.RightX, pad.RightY)) return new Failure("invalid", "Not a controller state");
                reportPad(new((Core.Input.PadButtons)pad.Buttons, (float)pad.LeftX, (float)pad.LeftY, (float)pad.RightX, (float)pad.RightY));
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
            case GetSettings:
                return settingsFile is null ? new Failure("unsupported", "No settings in this host") : Settings();
            case SetSetting set:
                if (settingsFile is null) return new Failure("unsupported", "No settings in this host");
                if (set.Name.Length > 64 || set.Value.Length > 64) return new Failure("invalid", "Not a setting");
                try
                {
                    if (!Core.Config.UserSettings.TrySet(settingsFile, set.Name, set.Value)) return new Failure("invalid", "Not a setting, or not a value it takes");
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    log.Warn("settings.not-saved", ("name", set.Name), ("error", e));
                    return new Failure("failed", "The setting could not be saved");
                }
                log.Info("settings.changed", ("name", set.Name), ("value", set.Value));
                return Settings();
            case SetGameCollection collection:
                if (choices is null) return new Failure("unsupported", "No collections in this host");
                if (collection.GameId.Length > ProtocolInfo.MaxIdLength || library.Find(collection.GameId) is null) return new Failure("not-found", "Unknown game");
                if (collection.Collection.Length > 200 || !choices.SetCollection(collection.GameId, collection.Collection, collection.Member))
                    return new Failure("invalid", "Not a name for a collection, or no room for another one");
                // The game is out of a collection only when none of its copies is in it.
                if (!collection.Member)
                    foreach (var copy in Copies(collection.GameId).Where(c => c.Id != collection.GameId)) choices.SetCollection(copy.Id, collection.Collection, false);
                Send(ToMessage(library));
                return new Ack();
            case ChooseCopy copy:
                if (choices is null) return new Failure("unsupported", "No choices in this host");
                if (copy.GameId.Length > ProtocolInfo.MaxIdLength || Copies(copy.GameId) is not { Count: > 1 } siblings) return new Failure("not-found", "Unknown game, or one that only one store has");
                if (!choices.SetPreferred(copy.GameId, siblings.Select(c => c.Id))) return new Failure("failed", "The choice could not be saved");
                Send(ToMessage(library));
                return new Ack();
            case SetGameMatch match:
                if (choices is null) return new Failure("unsupported", "No choices in this host");
                if (match.GameId.Length > ProtocolInfo.MaxIdLength || library.Find(match.GameId) is not { } matched) return new Failure("not-found", "Unknown game");
                if (match.SameAs is { } other)
                {
                    if (match.Separate || other.Length > ProtocolInfo.MaxIdLength || other == match.GameId || library.Find(other) is null) return new Failure("invalid", "Not a game this one can be the same as");
                    // A game has one copy per store. Two entries of one store stay two games.
                    var mine = Copies(match.GameId);
                    if (mine.All(c => c.Id != other) && Copies(other).Any(c => mine.Any(m => m.Game.Store == c.Game.Store)))
                        return new Failure("invalid", "Both have a copy from the same store");
                }
                var saved = match.Separate ? choices.SetSeparate(match.GameId, true)
                    : match.SameAs is not null ? choices.SetSameAs(match.GameId, match.SameAs)
                    : choices.SetSeparate(match.GameId, false) && choices.SetSameAs(match.GameId, null);
                if (!saved) return new Failure("failed", "The choice could not be saved");
                log.Info("library.match-corrected", ("game", matched.Id), ("sameAs", match.SameAs), ("separate", match.Separate));
                Send(ToMessage(library));
                return new Ack();
            case RemoveGame remove:
                if (remove.GameId.Length > ProtocolInfo.MaxIdLength || library.Find(remove.GameId) is not { } listed || library.StoreOf(listed) is not IStoreRemovable list)
                    return new Failure("not-found", "Unknown game, or not one the user added");
                if (engine.View.GameId == remove.GameId) return new Failure("invalid", "The game is running");
                if (!list.Remove(listed.Game)) return new Failure("failed", "It could not be taken off the list");
                choices?.Forget(listed.Id);
                log.Info("library.removed", ("game", listed.Id));
                refreshLibrary?.Invoke();
                return new Ack();
            case SetGameOption option:
                if (choices is null) return new Failure("unsupported", "No game settings in this host");
                if (option.GameId.Length > ProtocolInfo.MaxIdLength || library.Find(option.GameId) is null) return new Failure("not-found", "Unknown game");
                if (option.Option == "hidden")
                {
                    // One answer for the whole game: every copy carries it, so that no other copy says otherwise.
                    var copies = Copies(option.GameId);
                    var byStore = copies.Any(library.HiddenInStore);
                    // Hiding needs no PIN. Showing again does, also for a program that knows the game's id without having been shown it.
                    if (!option.On && !_hiddenUnlocked && App.Library.MergedLibrary.HiddenBy(copies, Choice, hiddenPin is null ? null : library.HiddenInStore) is not null)
                        return new Failure("locked", "The hidden games are locked");
                    var kept = true;
                    foreach (var copy in copies) kept &= choices.SetHidden(copy.Id, option.On == byStore ? null : option.On);
                    if (!kept) return new Failure("failed", "The setting could not be saved");
                    log.Info("library.hidden-changed", ("hidden", option.On));
                    Send(ToMessage(library));
                    return new Ack();
                }
                if (option.Option != "keepShell") return new Failure("invalid", "Unknown setting");
                // What the store wants anyway is not written down as the user's wish, so that it follows the store if that changes.
                if (!choices.SetKeepShell(option.GameId, option.On == library.Find(option.GameId)!.Game.KeepExplorer ? null : option.On)) return new Failure("failed", "The setting could not be saved");
                Send(ToMessage(library));
                return new Ack();
            case GetHiddenLock:
                if (hiddenPin is null || choices is null) return new Failure("unsupported", "No hidden games in this host");
                return HiddenState();
            case UnlockHidden unlock:
                if (hiddenPin is null || choices is null) return new Failure("unsupported", "No hidden games in this host");
                switch (hiddenPin.Check(unlock.Pin.Length <= 16 ? unlock.Pin : ""))
                {
                    case Core.Config.PinAnswer.NoPin: return new Failure("no-pin", "No PIN was chosen yet");
                    case Core.Config.PinAnswer.Wait: return new Failure("wait", hiddenPin.WaitSeconds.ToString(global::System.Globalization.CultureInfo.InvariantCulture));
                    case Core.Config.PinAnswer.Wrong:
                        log.Info("hidden.wrong-pin");
                        return hiddenPin.WaitSeconds > 0 ? new Failure("wait", hiddenPin.WaitSeconds.ToString(global::System.Globalization.CultureInfo.InvariantCulture)) : new Failure("wrong-pin", "Not the PIN");
                }
                _hiddenUnlocked = true;
                log.Info("hidden.unlocked");
                Send(ToMessage(library));
                return HiddenState();
            case LockHidden:
                if (_hiddenUnlocked)
                {
                    _hiddenUnlocked = false;
                    log.Info("hidden.locked");
                    Send(ToMessage(library));
                }
                return new Ack();
            case SetHiddenPin pin:
                if (hiddenPin is null || choices is null) return new Failure("unsupported", "No hidden games in this host");
                if (!Core.Config.PinLock.IsPin(pin.New)) return new Failure("invalid", "A PIN is four or six digits");
                if (hiddenPin.HasPin)
                {
                    switch (hiddenPin.Check(pin.Old is { Length: <= 16 } old ? old : ""))
                    {
                        case Core.Config.PinAnswer.Wait: return new Failure("wait", hiddenPin.WaitSeconds.ToString(global::System.Globalization.CultureInfo.InvariantCulture));
                        case Core.Config.PinAnswer.Wrong:
                            log.Info("hidden.wrong-pin");
                            return hiddenPin.WaitSeconds > 0 ? new Failure("wait", hiddenPin.WaitSeconds.ToString(global::System.Globalization.CultureInfo.InvariantCulture)) : new Failure("wrong-pin", "Not the PIN");
                    }
                }
                if (!hiddenPin.Set(pin.New)) return new Failure("failed", "The PIN could not be saved");
                log.Info("hidden.pin-set");
                return HiddenState();
            case GetDisplayModes:
                if (display is null || choices is null) return new Failure("unsupported", "No display settings in this host");
                if (MainDisplay() is not { } main) return new Failure("failed", "No display was found");
                return new DisplayModes([.. display.Modes(main.Device).Select(m => new DisplayModeDto(m.Width, m.Height, m.RefreshHz))], main.Width, main.Height, main.RefreshHz, main.Hdr);
            case SetGameDisplay wanted:
                if (display is null || choices is null) return new Failure("unsupported", "No display settings in this host");
                if (wanted.GameId.Length > ProtocolInfo.MaxIdLength || library.Find(wanted.GameId) is null) return new Failure("not-found", "Unknown game");
                var wish = new GameDisplay(wanted.Width, wanted.Height, wanted.RefreshHz, wanted.Hdr);
                if (!wish.Valid) return new Failure("invalid", "Not a display setting");
                if (!wish.Empty)
                {
                    if (MainDisplay() is not { } screen) return new Failure("failed", "No display was found");
                    // Nothing is stored that this display does not list itself. What it lists when the game starts is asked again then.
                    var offered = display.Modes(screen.Device);
                    if (wish.Width is not null && !offered.Any(m => m.Width == wish.Width && m.Height == wish.Height && (wish.RefreshHz is null || m.RefreshHz == wish.RefreshHz))
                        || wish.Width is null && wish.RefreshHz is not null && !offered.Any(m => m.RefreshHz == wish.RefreshHz))
                        return new Failure("invalid", "The display does not list that");
                    if (wish.Hdr is not null && screen.Hdr is null) return new Failure("invalid", "This display has no HDR");
                }
                if (!choices.SetDisplay(wanted.GameId, wish)) return new Failure("failed", "The setting could not be saved");
                log.Info("game.display-set", ("game", wanted.GameId), ("width", wish.Width), ("height", wish.Height), ("hz", wish.RefreshHz), ("hdr", wish.Hdr));
                Send(ToMessage(library));
                return new Ack();
            case GetSystem:
                return System();
            case SetVolume volume:
                if (audio is null) return new Failure("unsupported", "No volume in this host");
                if (!double.IsFinite(volume.Level) || volume.Level is < 0 or > 1) return new Failure("invalid", "The volume is a number from 0 to 1");
                try
                {
                    if (!audio.Set((float)volume.Level)) return new Failure("failed", "The volume could not be changed");
                }
                catch (Exception e)
                {
                    log.Warn("system.volume-failed", ("error", e));
                    return new Failure("failed", "The volume could not be changed");
                }
                return System();
            case SetBrightness brightness:
                if (quick is null) return new Failure("unsupported", "No brightness in this host");
                if (!double.IsFinite(brightness.Level) || brightness.Level is < 0 or > 1) return new Failure("invalid", "The brightness is a number from 0 to 1");
                if (Quick().Brightness is null) return new Failure("unsupported", "No screen here lets its brightness be set");
                try
                {
                    if (!quick.SetBrightness(brightness.Level)) return new Failure("failed", "The brightness could not be changed");
                }
                catch (Exception e)
                {
                    log.Warn("system.brightness-failed", ("error", e));
                    return new Failure("failed", "The brightness could not be changed");
                }
                return System();
            case SetRadio radio:
                RadioKind? kind = radio.Radio switch { "wifi" => RadioKind.Wifi, "bluetooth" => RadioKind.Bluetooth, _ => null };
                if (kind is null) return new Failure("invalid", "Unknown radio");
                if (quick is null || (kind == RadioKind.Wifi ? Quick().Wifi : Quick().Bluetooth) is null) return new Failure("unsupported", "This PC has no such radio to switch");
                log.Info("system.radio-asked", ("radio", radio.Radio), ("on", radio.On));
                try
                {
                    if (!quick.SetRadio(kind.Value, radio.On)) return new Failure("failed", "Windows did not switch it");
                }
                catch (Exception e)
                {
                    log.Warn("system.radio-failed", ("error", e));
                    return new Failure("failed", "Windows did not switch it");
                }
                return System();
            case SetPowerPlan plan:
                // Only inside a guarded session, whose snapshot holds the plan from before and puts it back.
                if (plans is null || !engine.View.Guarded) return new Failure("unsupported", "No power plans in this host");
                if (!Guid.TryParse(plan.Id, out var planId) || !Plans().Any(p => p.Id == planId)) return new Failure("invalid", "Not one of this PC's power plans");
                return plans.Choose(planId) ? System() : new Failure("failed", "Windows did not take that power plan");
            case SetProcessorLimit limit:
                if (plans is null || !processorLimit || !engine.View.Guarded) return new Failure("unsupported", "No processor limit in this host");
                if (!SessionPower.Limits.Contains(limit.Percent)) return new Failure("invalid", "The limit is 100, 90, 80, 70, 60 or 50");
                return plans.SetLimit(limit.Percent) ? System() : new Failure("failed", "Windows did not take that limit");
            case PowerOff off:
                PowerAction? action = off.Action switch { "sleep" => PowerAction.Sleep, "restart" => PowerAction.Restart, "shutDown" => PowerAction.ShutDown, _ => null };
                if (action is null) return new Failure("invalid", "Unknown power action");
                if (power is null) return new Failure("unsupported", "No power actions in this host");
                log.Info("system.power-asked", ("action", off.Action));
                return power(action.Value) ? new Ack() : new Failure("failed", "That could not be done");
            case SimControl sim:
                if (library.Stores.OfType<SimStore>().FirstOrDefault() is not { } store) return new Failure("unsupported", "Not a simulator host");
                if (sim.Scenario is not null && !SimScenarios.All.Contains(sim.Scenario)) return new Failure("invalid", "Unknown scenario");
                if (sim.Signal is not (null or "menu" or "exit" or "pointer" or "type")) return new Failure("invalid", "Unknown signal");
                if (sim.Signal is null) store.ForcedScenario = sim.Scenario;
                else simulateSignal?.Invoke(sim.Signal switch
                {
                    "menu" => Core.Input.InputSignal.Menu,
                    "pointer" => Core.Input.InputSignal.Pointer,
                    "type" => Core.Input.InputSignal.Type,
                    _ => Core.Input.InputSignal.Exit,
                });
                return new Ack();
            default:
                return new Failure("unsupported", "Unknown request");
        }
    }

    private Task<HostMessage>? HandleLater(Request request) => request switch
    {
        GetAchievements r when r.GameId.Length <= ProtocolInfo.MaxIdLength => AchievementsAsync(r.GameId),
        GetFriends => FriendsAsync(),
        GetPrograms => Task.Run(Programs),
        AddProgram r => Task.Run(() => AddProgram(r)),
        SignInStore r => SignInAsync(r),
        _ => null,
    };

    private async Task ReplyLater(Task<HostMessage> work, Request request, ChannelWriter<HostMessage> outbox)
    {
        HostMessage reply;
        try { reply = await work.ConfigureAwait(false); }
        catch (OperationCanceledException) { return; }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            log.Warn("ipc.request-failed", ("request", request.GetType().Name), ("error", e));
            reply = new Failure("failed", "The request could not be answered");
        }
        if (request.Seq != 0) outbox.TryWrite(reply with { Seq = request.Seq });
    }

    private async Task<HostMessage> AchievementsAsync(string gameId)
    {
        if (library.Find(gameId) is null) return new Failure("not-found", "Unknown game");
        var (list, problem, fresh) = await library.AchievementsAsync(gameId, TimeSpan.FromMinutes(10), _stop).ConfigureAwait(false);
        return new AchievementsData(gameId, [.. list.Select(a => new AchievementDto(a.Id, a.Name, a.Description, a.Unlocked, a.UnlockedAt, a.IconUrl, a.Hidden))], Name(problem), fresh);
    }

    /// <summary>Steam's client and the program that draws its windows.</summary>
    private const string SteamWindows = "^steam(webhelper)?$";
    // What the friends were called when the UI last asked: Steam names a chat window after the friend.
    private volatile IReadOnlyDictionary<(string, string), string> _friendNames = new Dictionary<(string, string), string>();

    private async Task<HostMessage> FriendsAsync()
    {
        var (list, problem, fresh) = await library.FriendsAsync(TimeSpan.FromSeconds(60), _stop).ConfigureAwait(false);
        _friendNames = list.GroupBy(f => (f.Store, f.Id)).ToDictionary(g => g.Key, g => g.First().Name);
        // The pictures that are here go along. The others are fetched meanwhile and are there the next time the UI asks.
        _ = Task.Run(async () =>
        {
            try { await library.FetchAvatarsAsync(list, _stop).ConfigureAwait(false); }
            catch (OperationCanceledException) { }
            catch (Exception e) when (e is not OutOfMemoryException) { log.Warn("friends.avatars-failed", ("error", e.GetType().Name)); }
        }, _stop);
        return new FriendsData([.. list.Select(f => new FriendDto(f.Store, f.Id, f.Name, Camel(f.Status), f.GameTitle, f.GameId, f.AvatarUrl, f.LastSeen, library.AvatarFile(f)))], Name(problem), fresh);
    }

    private async Task<HostMessage> SignInAsync(SignInStore request)
    {
        if (library.Stores.FirstOrDefault(s => s.Id == request.Store) is not IStoreSignIn account) return new Failure("not-found", "Unknown store, or one without sign-in");
        if (request.Secret.Length > 512 || request.Account is { Length: > 64 }) return new Failure("invalid", "Not something a store hands out");
        var answer = await account.SignInAsync(request.Secret, request.Account, _stop).ConfigureAwait(false);
        if (!answer.Ok) return new Failure(Name(answer.Problem) ?? "failed", "The store did not accept it");
        refreshLibrary?.Invoke();
        return new SignedIn(request.Store, answer.Value ?? "");
    }

    private IStoreUserList? UserList => library.Stores.OfType<IStoreUserList>().FirstOrDefault();

    /// <summary>The Start menu as it is now. Reading it opens a few hundred small files, so one reading serves a minute.</summary>
    private IReadOnlyList<StartMenuProgram> StartMenu()
    {
        lock (_gate)
            if (_programsAt is { } at && Environment.TickCount64 - at < 60_000) return _programs;
        var list = programs!.StartMenu();
        lock (_gate)
        {
            _programs = list;
            _programsAt = Environment.TickCount64;
        }
        return list;
    }

    private HostMessage Programs()
    {
        if (programs is null || UserList is not { } list) return new Failure("unsupported", "No programs to add in this host");
        var store = ((IStoreProvider)list).Id;
        return new ProgramsData([.. StartMenu().Select(p => (Program: p, Id: list.IdFor(p))).DistinctBy(p => p.Id, StringComparer.Ordinal).Take(2000)
            .Select(p => new ProgramDto(p.Id, p.Program.Name, $"{store}:{p.Id}", library.Find($"{store}:{p.Id}") is not null))]);
    }

    private HostMessage AddProgram(AddProgram request)
    {
        if (programs is null || UserList is not { } list) return new Failure("unsupported", "No programs to add in this host");
        // Only what the Start menu holds right now can be added. The UI names it; it never sends a path.
        if (request.ProgramId.Length > ProtocolInfo.MaxIdLength || StartMenu().FirstOrDefault(p => list.IdFor(p) == request.ProgramId) is not { } program)
            return new Failure("not-found", "Not a program in the Start menu");
        if (list.Add(program) is not { } id) return new Failure("failed", "It could not be added");
        log.Info("library.added", ("program", program.Name));
        refreshLibrary?.Invoke();
        return new GameAdded($"{((IStoreProvider)list).Id}:{id}");
    }

    private IReadOnlyList<App.Library.LibraryGame> Copies(string gameId) => App.Library.MergedLibrary.CopiesOf(library.Games, Choice, gameId);

    private Core.Config.GameChoice Choice(string gameId) => choices?.For(gameId) ?? Core.Config.GameChoice.None;

    private SystemData System()
    {
        AudioLevel? level = null;
        try { level = audio?.Read(); }
        catch (Exception e) { log.Warn("system.volume-failed", ("error", e)); }
        var facts = Quick();
        // One plan is nothing to choose from, and outside a guarded session nothing would put the old one back.
        var offered = engine.View.Guarded ? Plans() : [];
        FrameStats? rate = null;
        try { rate = frames?.Read(); }
        catch (Exception e) { log.Warn("system.frames-failed", ("error", e.Message)); }
        return new(level?.Level, level?.Muted ?? false, power is null ? [] : ["sleep", "restart", "shutDown"], facts.Brightness, facts.Wifi, facts.Bluetooth,
            offered.Count > 1 ? [.. offered.Select(p => new PowerPlanDto(p.Id.ToString(), p.Name))] : null, offered.Count > 1 ? plans?.Plan?.ToString() : null,
            rate?.Fps, rate?.LowFps, processorLimit && plans is not null && engine.View.Guarded ? plans.Limit : null);
    }

    private QuickFacts Quick()
    {
        try { return quick?.Read() ?? QuickFacts.None; }
        catch (Exception e) { log.Warn("system.quick-failed", ("error", e.Message)); return QuickFacts.None; }
    }

    private IReadOnlyList<PowerPlan> Plans()
    {
        try { return plans?.Plans() ?? []; }
        catch (Exception e) { log.Warn("system.plans-failed", ("error", e.Message)); return []; }
    }

    private SettingsData Settings() =>
        new([.. Core.Config.UserSettings.Read(settingsFile!, platform != "simulator").Select(s => new SettingDto(s.Name, s.Value, s.Allowed))],
            // The simulator has nothing to decide, unless a scripted run wants to see the question.
            (platform != "simulator" || askSessionInSimulator) && !Core.Config.UserSettings.SessionDecided(settingsFile!));

    private (IStoreInstaller, Game)? Installer(string gameId) =>
        gameId.Length <= ProtocolInfo.MaxIdLength && library.Find(gameId) is { } game && library.StoreOf(game) is IStoreInstaller installer
            && library.StoreOf(game)!.Features.HasFlag(StoreFeatures.Install) ? (installer, game.Game) : null;

    /// <summary>After a store was asked to install or remove something, the library looks again soon and often for a while.</summary>
    private HostMessage Asked(bool accepted)
    {
        if (accepted) refreshLibrary?.Invoke();
        return Accepted(accepted);
    }

    private static HostMessage Accepted(bool accepted) => accepted ? new Ack() : new Failure("failed", "The store's program did not take the request");

    // Only Steam has a client to hand things to so far. Other stores answer "unsupported" until they do.
    private HostMessage OpenInStore(OpenInStore open)
    {
        if (library.Stores.FirstOrDefault(s => s.Id == open.Store) is not App.Stores.Steam.SteamStore steam) return new Failure("unsupported", "This store has nothing to open");
        ulong id = 0;
        if (open.What is "storePage" or "workshop" or "hub")
        {
            if (open.GameId is not { Length: <= ProtocolInfo.MaxIdLength } gameId || library.Find(gameId) is not { } game || game.Game.Store != steam.Id || !ulong.TryParse(game.Game.StoreGameId, out id))
                return new Failure("not-found", "Unknown game");
        }
        // Steam answers with a window of its own. It is expected, so it may come before our screen and stay there.
        var friendName = open.What == "chat" ? _friendNames.GetValueOrDefault((open.Store, open.FriendId ?? "")) : null;
        if (open.What is "storePage" or "workshop" or "hub" or "downloads" or "friends" || (open.What == "chat" && open.FriendId is { Length: <= 32 }))
            engine.InviteWindow(SteamWindows, open.What switch { "chat" => friendName, "friends" => "Friends", _ => "Steam" });
        switch (open.What)
        {
            case "storePage": return Accepted(steam.Open(SteamAction.StorePage, id));
            case "workshop": return Accepted(steam.Open(SteamAction.Workshop, id));
            case "hub": return Accepted(steam.Open(SteamAction.GameHub, id));
            case "downloads": return Accepted(steam.Open(SteamAction.Downloads));
            case "friends": return Accepted(steam.Open(SteamAction.Friends));
            case "chat":
                return open.FriendId is { Length: <= 32 } friend ? Accepted(steam.OpenChat(new(steam.Id, friend, "", FriendStatus.Offline, null, null, null, null)))
                    : new Failure("invalid", "No friend named");
            default: return new Failure("invalid", "Unknown thing to open");
        }
    }

    // Pictures arrive one by one while they download. The library is sent at most once a second.
    private void LibraryChanged()
    {
        var now = Environment.TickCount64;
        var due = Interlocked.Read(ref _libraryDue);
        if (due > now) return;
        if (Interlocked.CompareExchange(ref _libraryDue, now + 1000, due) != due) return;
        _ = Task.Delay(due == 0 ? 0 : 1000, _stop).ContinueWith(_ => Send(ToMessage(library)), _stop, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
    }

    private DisplayState? MainDisplay()
    {
        try { return display?.Capture() is { } all ? all.FirstOrDefault(d => d.Primary) ?? all.FirstOrDefault() : null; }
        catch (Exception e) { log.Warn("display.read-failed", ("error", e.Message)); return null; }
    }

    private HiddenLock HiddenState() => new(hiddenPin?.HasPin ?? false, _hiddenUnlocked, hiddenPin?.WaitSeconds ?? 0);

    private static GameDisplayDto? Dto(GameDisplay? wish) => wish is { Empty: false } ? new(wish.Width, wish.Height, wish.RefreshHz, wish.Hdr) : null;

    private LibraryData ToMessage(App.Library.LibraryService library) => new(
        [.. App.Library.MergedLibrary.Build(library.Games, Choice, hiddenPin is null || choices is null ? null : library.HiddenInStore)
            .Where(g => !g.Hidden || _hiddenUnlocked)
            .OrderByDescending(g => g.LastPlayed ?? DateTimeOffset.MinValue).ThenBy(g => g.Shown.Game.Title, StringComparer.OrdinalIgnoreCase).ThenBy(g => g.Id, StringComparer.Ordinal)
            .Select(g => new GameDto(g.Id, g.Shown.Game.Store, g.Shown.Game.Title, g.Shown.Game.Installed, g.PlaytimeMinutes, g.LastPlayed,
                Camel(g.Shown.Game.State), g.Shown.Game.Progress, g.Shown.Owned, g.Shown.Game.SizeBytes, g.Cover, g.Hero,
                g.Collections.Count > 0 ? g.Collections : null, Choice(g.Id).KeepShell ?? g.Shown.Game.KeepExplorer,
                g.Copies.Count > 1 ? [.. g.Copies.Select(c => new CopyDto(c.Id, c.Game.Store, c.Game.Installed, Camel(c.Game.State)))] : null,
                Dto(Choice(g.Id).Display), g.HiddenBy))],
        [.. library.Stores.Select(s => new StoreDto(s.Id,
            [.. Enum.GetValues<StoreFeatures>().Where(f => f != StoreFeatures.None && s.Features.HasFlag(f)).Select(Camel), .. s is IStoreUserList ? ["userList"] : Array.Empty<string>()],
            s is not IStoreClient client || client.ClientInstalled, s is not IStoreSignIn account || account.SignedIn,
            library.Problems.TryGetValue(s.Id, out var problem) ? Name(problem) : null))]);

    private static string? Name(StoreProblem problem) => problem == StoreProblem.None ? null : Camel(problem);

    private string[] Features => [.. new[] { startDemo is not null ? "demo" : null, updater is { Status.Supported: true } ? "updates" : null, "stores",
        reportPad is not null ? "pads" : null, settingsFile is not null ? "settings" : null, "system", choices is not null ? "choices" : null, choices is not null ? "copies" : null,
        programs is not null && library.Stores.OfType<IStoreUserList>().Any() ? "programs" : null, strictDesktop ? "strict" : null,
        display is not null && choices is not null ? "gameDisplay" : null, processes is not null ? "interrupters" : null,
        hiddenPin is not null && choices is not null ? "hidden" : null }.OfType<string>()];

    private void BroadcastUpdates(Core.Updates.UpdateStatus status) => Send(ToMessage(status));

    private static UpdatesChanged ToMessage(Core.Updates.UpdateStatus s) => new(Camel(s.Choice), s.Current, s.Available, s.Ready, s.Problem);

    private void BroadcastSignal(Core.Input.InputSignal signal) =>
        Send(new InputSignaled(Camel(signal), signal == Core.Input.InputSignal.Type ? engine.TypeTitle : null));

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
