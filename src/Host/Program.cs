using App.Core;
using App.Core.Config;
using App.Core.Diagnostics;
using App.Core.Focus;
using App.Core.Games;
using App.Core.Platform;
using App.Core.Safety;
using App.Core.Session;
using App.Core.Stores;
using App.Core.Updates;
using App.Host;
using App.Library;
using App.Platform.Sim;
using App.Protocol;
using System.Runtime.InteropServices;

string Usage = """
    Options:
      --simulate     Run against a simulated Windows with a fake library. Works on macOS and Linux.
      --safe-mode    Never close Explorer or change system settings. This is how every session runs until the
                     full session is chosen in the setup or the settings.
      --full         Run the full session this time, whatever the setting says: Explorer is closed for the session.
      --restore      Put the desktop back as it was before the last session, then exit.
      --self-test    Check each system feature and print pass, fail or skipped. Changes nothing.
                     Add --with-explorer to also close and restore Explorer once.
      --frames NAME|PID [--for SECONDS]
                     Measure a running program's frame rate with PresentMon and print it.
      --export-diagnostics [FILE]
                     Write one zip file with logs, settings and a system summary, with names and secrets removed,
                     and list what is in it. Nothing is sent anywhere.
      --replay FILE  Run a recorded focus timeline (logs/focus-*.jsonl) through the current window rules and
                     print what would be decided differently now. Add --rules FILE to try another rules file, and
                     --in-simulator to play the windows back in a simulated Windows with the whole session engine.
      --demo         The simulator with its fake library, on its own pipe, for looking at the UI. Nothing real is
                     started or changed.
      --ui PROGRAM   Start this program as the UI, and start it again if it ends during a session. Without this
                     option the Host starts the UI that was installed next to it, if there is one.
                     Add --ui-arg VALUE, once per value, for arguments that come before the Host's own. That
                     also works for the installed UI.
      --no-ui        Start no UI. One can be started by hand.
      --no-strict    Run the session the normal way even if strict mode is switched on in config.json.
      --leave        Ask the running copy to leave its session and put the desktop back, then exit.
      --pipe NAME    Use another pipe name.
      --version      Print the version.
    """ + "\n" + StoreCommand.Usage;

var paths = AppPaths.Default();
// A portable copy keeps its data beside itself. The programs it starts (the UI, the Watchdog) are told where.
if (AppPaths.PortableData(AppContext.BaseDirectory) is { } portable && portable == paths.Root)
    Environment.SetEnvironmentVariable(AppInfo.HomeVariable, paths.Root);
// First of all: the installer and the updater start this program with arguments of their own.
HostPlatform.InstalledStartup(paths, FeatureFlags.Load(paths.Config));
HostPlatform.UseParentConsole();
if (args is ["--tell", var telling]) { HostPlatform.ShowMessage(telling); return 0; }
if (args.Contains("--version")) { Console.WriteLine($"{AppInfo.Name} {AppInfo.Version}"); return 0; }
if (args.Contains("--help")) { Console.WriteLine(Usage); return 0; }

var demo = args.Contains("--demo");
var simulate = demo || args.Contains("--simulate");
// The demo has its own pipe, so that it can run while a real Host is still putting the desktop back.
var pipeName = Option("--pipe") ?? AppInfo.PipeName(demo ? "demo" : "host");
var sessionId = Guid.NewGuid().ToString("N")[..12];
using var log = JsonLog.ToFile(paths.Logs, "host", sessionId);
var flags = FeatureFlags.Load(paths.Config, w => log.Warn("config", ("message", w)));

if (args.Contains("--leave"))
{
    try
    {
        using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var gone = new TaskCompletionSource();
        await using var running = await HostClient.ConnectAsync(pipeName, "cli", 0, TimeSpan.FromSeconds(2), patience.Token,
            message => { if (message is SessionChanged { State: "desktop" }) gone.TrySetResult(); });
        running.Disconnected += _ => gone.TrySetResult();
        await running.SendAsync(new ExitSession(), patience.Token);
        await gone.Task.WaitAsync(patience.Token);
        Console.WriteLine("The session has ended.");
        return 0;
    }
    catch (Exception e) when (e is TimeoutException or IOException or OperationCanceledException or ProtocolException or UnauthorizedAccessException)
    {
        Console.Error.WriteLine($"No running {AppInfo.Name} answered. If the desktop is missing, use --restore.");
        return 1;
    }
}

if (Option("--replay") is { } timelineFile)
{
    // Works on every system: a timeline recorded on Windows can be studied on macOS or Linux.
    if (!File.Exists(timelineFile)) { Console.Error.WriteLine($"No such file: {timelineFile}"); return 2; }
    using var reader = new StreamReader(timelineFile);
    var (records, unreadable) = FocusReplay.Load(reader);
    var replayRules = WindowClassifier.Load(Option("--rules") ?? paths.WindowRules, Console.Error.WriteLine);
    int count, changed;
    if (args.Contains("--in-simulator"))
    {
        var steps = SimReplay.Run(records, replayRules, flags);
        foreach (var step in steps) Console.WriteLine(step);
        (count, changed) = (steps.Count, steps.Count(s => !s.Same));
    }
    else
    {
        var steps = FocusReplay.Run(records, replayRules, flags);
        foreach (var step in steps) Console.WriteLine(step);
        (count, changed) = (steps.Count, steps.Count(s => !s.Same));
    }
    Console.WriteLine($"{count} foreground changes, {changed} decided differently now{(unreadable > 0 ? $", {unreadable} unreadable lines skipped" : "")}.");
    return changed == 0 ? 0 : 5;
}

var world = simulate ? new SimWorld(TimeProvider.System) : null;
// Something for the list of programs that may interrupt, as most gaming PCs have it running.
world?.StartProcess("Discord", @"C:\Users\Player\AppData\Local\Discord\app-1.0.9\Discord.exe");
var os = world is not null ? SimPlatform.Create(world) : HostPlatform.Create(paths);
if (os is null)
{
    Console.Error.WriteLine("Real sessions need Windows. On this system, use --simulate.");
    return 2;
}
if (world is null) os = os with { Quick = HostPlatform.QuickSettings(flags, log), Frames = HostPlatform.FrameMeter(flags, paths, log) };
using var frameMeter = os.Frames as IDisposable;
if (Option("--frames") is { } measured)
{
    // Measures one program's frame rate for a while and prints it: to see whether PresentMon works on this PC.
    // --read stdout|file tries one of the two ways of reading PresentMon, whatever the setting says.
    var meter = Option("--read") is { } way && world is null ? HostPlatform.FrameMeter(flags, paths, log, way) : os.Frames;
    if (meter is null) { Console.WriteLine("frames: switched off, or not available on this system"); return 2; }
    if (meter.Problem == "no-tool") { Console.WriteLine($"frames: PresentMon was not found. Put its console program (PresentMon-2.x-x64.exe) into {paths.Tools}"); return 2; }
    var seconds = int.TryParse(Option("--for"), out var asked) ? Math.Clamp(asked, 2, 120) : 10;
    int? target = int.TryParse(measured, out var number) ? number : null;
    // A program named instead of numbered may still be starting.
    for (var waited = 0; target is null && waited < 120; waited++)
    {
        var found = System.Diagnostics.Process.GetProcessesByName(Path.GetFileNameWithoutExtension(measured));
        target = found.OrderBy(p => p.Id).FirstOrDefault()?.Id;
        foreach (var p in found) p.Dispose();
        if (target is null) Thread.Sleep(500);
    }
    if (target is null) { Console.WriteLine($"frames: no program named {measured} is running"); return 2; }
    meter.Watch(target);
    var readings = 0;
    for (var second = 0; second < seconds; second++)
    {
        Thread.Sleep(1000);
        if (meter.Read() is { } rate) { readings++; Console.WriteLine($"frames: {rate.Fps:0.0} fps, lows {rate.LowFps:0.0}"); }
        else Console.WriteLine($"frames: none seen{(meter.Problem is { } problem ? $" ({problem})" : "")}");
    }
    if (readings == 0 && meter.Detail is { } detail) Console.WriteLine($"frames: {detail}");
    meter.Watch(null);
    (meter as IDisposable)?.Dispose();
    Console.WriteLine(readings > 0 ? $"frames: measured in {readings} of {seconds} seconds" : meter.Problem == "no-access"
        ? "frames: Windows did not let PresentMon listen. Add your account to the group \"Performance Log Users\", then sign out and in again."
        : "frames: nothing was measured");
    return readings > 0 ? 0 : 6;
}
var diagnostics = new DiagnosticsExport(paths, os, flags, TimeProvider.System);
if (args.Contains("--export-diagnostics"))
{
    try
    {
        var result = diagnostics.Write(Option("--export-diagnostics") is { } target && !target.StartsWith("--", StringComparison.Ordinal) ? target : null);
        Console.WriteLine($"Wrote {result.Path}");
        foreach (var entry in result.Entries) Console.WriteLine($"  {entry.Name,-52} {entry.Bytes,10:N0} bytes   {entry.Contains}");
        Console.WriteLine("User names, the PC name and anything that looks like a key or token were removed. Look inside before you share it.");
        return 0;
    }
    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
    {
        Console.Error.WriteLine($"The diagnostics file could not be written: {e.Message}");
        return 1;
    }
}
var store = new SnapshotStore(world is null ? paths.Snapshot : paths.SimSnapshot);

if (args.Contains("--restore"))
{
    var had = store.Exists;
    var report = SystemRestorer.RestoreAndClear(store, os.Shell, os.Display, os.Power, log);
    Console.WriteLine(had ? "Restored the state from before the last session." : "No session state was left behind. Made sure the desktop is running.");
    Console.WriteLine($"Desktop: {Word(report.Shell)}   Display: {Word(report.Display)}   Power plan: {Word(report.Power)}");
    return report.Shell ? 0 : 1;
}

// Before 1.0 a session leaves Explorer and the system's settings alone, unless the user asked for the full thing
// on the command line or in config.json.
// Until the user has chosen the full session (in the setup or the settings), a session is in safe mode.
var safeMode = args.Contains("--safe-mode") || (world is null && !args.Contains("--full") && !flags.IsSet(FeatureFlags.SafeMode))
    || flags.IsOn(FeatureFlags.SafeMode);

// Strict mode (experimental, off unless asked for): the session runs on a Windows desktop of its own. This copy
// stays at the door, on the user's desktop, and runs a second copy on the new one. That copy is the Host of the
// session; it finds itself on a session desktop and treats the shell accordingly.
if (world is null && !os.SessionDesktop && !safeMode && flags.IsOn(FeatureFlags.StrictDesktop)
    && !args.Contains("--no-strict") && !args.Contains("--self-test") && !StoreCommand.Wanted(args))
{
    FileStream door;
    try
    {
        Directory.CreateDirectory(paths.Root);
        door = new FileStream(paths.InstanceLock + ".door", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }
    catch (IOException)
    {
        Console.Error.WriteLine($"{AppInfo.Name} is already running.");
        return 3;
    }
    using (door)
    {
        if (HostPlatform.RunStrictSession(sessionId, args, log) is { } strict && strict.Code != ExitCodes.StrictFailed)
        {
            log.Info("strict.done", ("code", strict.Code), ("closed", string.Join(",", strict.Closed)));
            // Whatever the Host on the session's desktop had to say or start at its end, it could only have done
            // where nobody sees it. It is said and started here.
            if (strict.Code == ExitCodes.UiLost)
                HostPlatform.Tell($"{AppInfo.Name} could not show its screen and has put the desktop back. Details are in the log folder: {paths.Logs}");
            else if (!ExitCodes.Expected(strict.Code))
                HostPlatform.Tell($"{AppInfo.Name} stopped unexpectedly during a strict session. Your desktop is back."
                    + (strict.Closed.Count == 0 ? "" : $" These programs were still running on the session's screen, where they could no longer be seen, and were closed: {string.Join(", ", strict.Closed)}.")
                    + $" Details are in the log folder: {paths.Logs}");
            if (strict.Code == ExitCodes.DemoAsked) RunDemoProgram();
            else if (ExitCodes.Expected(strict.Code) && HostPlatform.InstallDownloadedUpdate(flags, log)) log.Info("host.update-handed-over");
            return strict.Code == ExitCodes.DemoAsked ? 0 : strict.Code;
        }
        // The spec's rule for uncertain Windows behavior: the most likely way, a fallback, and a log of which ran.
        log.Warn("strict.fallback");
        Console.Error.WriteLine("Strict mode could not start on this PC. The session runs the normal way.");
    }
}

// One Host per user. A second one would restore the system under the first one's session.
FileStream instance;
try
{
    Directory.CreateDirectory(paths.Root);
    instance = new FileStream(paths.InstanceLock + (simulate ? ".sim" : ""), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
}
catch (IOException)
{
    Console.Error.WriteLine($"{AppInfo.Name} is already running.");
    return 3;
}
using var instanceLock = instance;

if (store.Exists)
{
    // The last session did not end cleanly and nothing has restored the system since.
    log.Warn("startup.leftover-snapshot");
    SystemRestorer.RestoreAndClear(store, os.Shell, os.Display, os.Power, log);
}
// A limited copy of a power plan that an earlier run left behind is of no use to anyone.
var sessionPower = new SessionPower(os.Power, log);
sessionPower.CleanUp(restoreOwed: store.Exists);

if (args.Contains("--self-test"))
{
    Console.WriteLine($"{AppInfo.Name} {AppInfo.Version} self-test on {os.Name}");
    var results = new SelfTest(os, paths, s => world is null ? HostPlatform.CreateSafetyNet(s, os, "selftest", log) : new DirectSafetyNet(s, os, log),
        args.Contains("--with-explorer")).Run(result =>
    {
        Console.WriteLine(result);
        log.Info("self-test", ("check", result.Name), ("status", result.Status), ("detail", result.Detail));
    });
    var failed = results.Count(r => r.Status == CheckStatus.Fail);
    Console.WriteLine(failed == 0 ? "No check failed." : $"{failed} check(s) failed.");
    return failed == 0 ? 0 : 1;
}

using var stop = new CancellationTokenSource();
// Ctrl+C, a closed console, logoff and kill requests all end the session properly.
using var signals = new SignalHandlers(stop.Cancel);

using var safety = world is null ? HostPlatform.CreateSafetyNet(store, os, sessionId, log) : new DirectSafetyNet(store, os, log);
using var focusFile = new StreamWriter(Path.Combine(paths.Logs, $"focus-{sessionId}.jsonl")) { AutoFlush = true };
using var engine = new SessionEngine(os, safety, new(sessionId, safeMode), flags,
    WindowClassifier.Load(paths.WindowRules, w => log.Warn("rules", ("message", w))), TimeProvider.System, log, new FocusTimeline(focusFile));

// --sim-empty is the simulator without a library, to look at the screen a new installation shows.
var simEmpty = world is not null && args.Contains("--sim-empty");
// --sim-steam gives the simulator a Steam installation made of real files, read by the real Steam store code.
SimSteam? simSteam = null;
if (world is not null && args.Contains("--sim-steam"))
{
    simSteam = new SimSteam(world, Path.Combine(paths.Cache, "sim-steam"));
    foreach (var (id, name, flag) in new[] { (620u, "Portal 2", 4), (440u, "Team Fortress 2", 4), (1091500u, "Cyberpunk 2077", 4), (730u, "Counter-Strike 2", 1026), (228980u, "Steamworks Common Redistributables", 4) })
        simSteam.AddApp(id, name, flag, toDownload: flag == 4 ? 0 : 4000, downloaded: flag == 4 ? 0 : 1500);
    simSteam.SetLocalPlay(new Dictionary<uint, (int, long)> { [620] = (754, DateTimeOffset.UtcNow.AddDays(-1).ToUnixTimeSeconds()), [440] = (60, DateTimeOffset.UtcNow.AddDays(-9).ToUnixTimeSeconds()) });
}
// The plain simulator has a main store and smaller ones beside it, so that one game in several stores can be seen.
var simUserStore = world is null || simEmpty || simSteam is not null ? null : new SimUserStore(world);
using var hostLibrary = new HostLibrary(os, flags, paths, log,
    world is null ? null : simUserStore is null ? [] : [new SimStore(world), .. SimSideStore.ForDemo(world), simUserStore],
    withSteam: world is null || simSteam is not null, withOthers: world is null);
var library = hostLibrary.Library;
if (StoreCommand.Wanted(args))
    return await StoreCommand.RunAsync(args, library.Stores.OfType<IStoreSignIn>().FirstOrDefault(s => ((IStoreProvider)s).Id == "steam"), Console.In, Console.Out, CancellationToken.None);
// The simulator can't see real windows, so it gives the UI a window in its own world.
Func<Hello, (WindowHandle, int)>? mapUi = world is null ? null : _ =>
{
    var ui = world.StartProcess("ui");
    return (world.OpenWindow(ui.Pid, AppInfo.Name, "UI").Handle, ui.Pid);
};

var uiCommand = Option("--ui") is { } uiProgram ? new UiCommand(uiProgram, Options("--ui-arg"))
    : args.Contains("--no-ui") ? null : UiCommand.Installed(AppContext.BaseDirectory, AppInfo.Name) is { } installedUi ? installedUi with { Arguments = Options("--ui-arg") } : null;
if (demo && uiCommand is null)
{
    Console.Error.WriteLine("The demo needs the UI. Name its program with --ui.");
    return 2;
}

// Only an installed copy updates itself, and only after the user said yes. --sim-update lets the simulator
// pretend, so the UI's side of it can be seen anywhere.
var updateSource = flags.Get(FeatureFlags.UpdateSource) is { Length: > 0 } chosen ? chosen : AppInfo.UpdateSource;
IUpdateBackend updateBackend = world is null ? HostPlatform.Updates(updateSource, log)
    : args.Contains("--sim-update") ? new SimUpdates(AppInfo.Version, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(3)) : new NoUpdates(AppInfo.Version);
var updateChoice = world is null ? flags.Get(FeatureFlags.UpdateCheck) : "ask";
var updater = new Updater(updateBackend,
    () => updateChoice switch { "on" => UpdateChoice.On, "off" => UpdateChoice.Off, _ => UpdateChoice.Ask },
    choice => { if (world is null) FeatureFlags.Save(paths.Config, FeatureFlags.UpdateCheck, choice.ToString().ToLowerInvariant()); }, log);

// The demo is this same program again, as a simulator. Offered wherever a real Host has a UI to show it in.
var demoAsked = false;
Action? startDemo = (world is not null && !simEmpty) || uiCommand is null || Environment.ProcessPath is null ? null : () =>
{
    Volatile.Write(ref demoAsked, true);
    engine.Exit("demo");
    stop.CancelAfter(TimeSpan.FromSeconds(1));
};
// Restarting and shutting down wait until the desktop is back, so that the PC comes up again as the user left it.
var powerRequests = new PowerRequests(os.Power, () =>
{
    engine.Exit("power");
    stop.CancelAfter(TimeSpan.FromSeconds(1));
}, log);
var server = new HostServer(pipeName, sessionId, os.Name, engine, library, log, mapUi, world is null ? null : world.Signal, diagnostics, updater, startDemo, hostLibrary.RefreshSoon,
    flags.Get(FeatureFlags.ReportedPads) == "on" ? os.Input.Report : null,
    // The simulator has settings of its own, so that trying them in the demo changes nothing about the real thing.
    world is null ? paths.Config : Path.Combine(paths.Cache, "sim-config.json"), os.Audio, powerRequests.Ask,
    new GameChoices(world is null ? paths.GameChoices : Path.Combine(paths.Cache, "sim-games.json")), world is null ? os.Programs : simUserStore,
    strictDesktop: os.SessionDesktop, display: os.Display, quick: os.Quick, plans: sessionPower, frames: os.Frames,
    // The simulator has it on, so that the demo and the scripted runs show the row.
    processorLimit: world is not null || flags.IsOn(FeatureFlags.ProcessorLimit), processes: os.Processes,
    askSessionInSimulator: args.Contains("--sim-session-choice"),
    // The simulator keeps its PIN in memory, so that every demo begins without one.
    hiddenPin: new PinLock(world is null ? paths.HiddenPin : null, TimeProvider.System));
// Asked once now, so that the quick menu has brightness and radios when it is first opened.
_ = os.Quick?.Read();

// A real session is over when the desktop is back. The Host then ends, and the UI closes with it.
var lifetime = new SessionLifetime(
    // Steam is wanted in the background for as long as the session lasts, without its window.
    began: () => hostLibrary.Steam?.EnsureClient(),
    over: () =>
    {
        // The snapshot has put the power plan from before back by now. The limited copy goes.
        sessionPower.SessionEnded();
        if (world is null) stop.CancelAfter(TimeSpan.FromSeconds(1));
    });
engine.Changed += view => lifetime.Observe(view.State);

log.Info("host.started", ("version", AppInfo.Version), ("platform", os.Name), ("elevated", os.Elevated));
// The library is there at once from what it remembers. Everything fresh follows in the background.
library.Load();
var gameWasRunning = false;
engine.Changed += view =>
{
    // A game that ended has changed playtime and maybe an update state. Look right away.
    var running = view.GameId is not null;
    if (Volatile.Read(ref gameWasRunning) && !running) hostLibrary.RefreshSoon();
    Volatile.Write(ref gameWasRunning, running);
};
// Steam counts playtime by itself. For the other stores this program measures it, from the game's first window on.
var playClock = new PlayClock();
var countPlay = flags.Get(FeatureFlags.PlaytimeCount);
engine.Changed += view =>
{
    var now = DateTimeOffset.UtcNow;
    if (playClock.Observe(view.GameId, view.Phase is GamePhase.Running or GamePhase.ExitPending, now) is not var (played, minutes)) return;
    var store = library.Find(played)?.Game.Store;
    if (store is null || countPlay == "off" || (countPlay != "all" && store is StoreIds.Steam or "sim")) return;
    log.Info("library.played", ("game", played), ("minutes", minutes));
    // Saved off this thread, which has the session to look after.
    _ = Task.Run(() => library.AddPlay(played, minutes, now));
};
var libraryTask = hostLibrary.RunAsync(() => engine.View.GameId is not null, () => os.Network.IsOnline, stop.Token);
Console.WriteLine($"{(simulate ? "Simulator host" : "Host")} ready on pipe '{pipeName}'. Press Ctrl+C to stop.");

updater.Start(stop.Token);
var exitCode = 0;
var uiTask = Task.CompletedTask;
if (uiCommand is not null)
{
    var supervisor = new UiSupervisor(uiCommand, ["--pipe", pipeName, "--data", paths.Root],
        new UiRestartPolicy(TimeProvider.System), log, TimeProvider.System);
    uiTask = Task.Run(async () =>
    {
        // Until a session began, a UI that closed without an error simply had nothing to do. After that it is
        // needed for as long as the desktop is away.
        var end = await supervisor.RunAsync(code => lifetime.Entered ? engine.View.State != SessionState.Desktop : code != 0, stop.Token);
        if (end == UiEnd.GaveUp)
        {
            // A session nobody can see must not go on. The desktop comes back, and the reason is said out loud.
            exitCode = ExitCodes.UiLost;
            engine.Exit("ui-lost");
            var message = $"{AppInfo.Name} could not show its screen and has put the desktop back. Details are in the log folder: {paths.Logs}";
            Console.Error.WriteLine(message);
            // On a session desktop nobody would see the message. The copy at the door says it.
            if (!os.SessionDesktop) HostPlatform.Tell(message);
        }
        // The session is over and the desktop is back, so there is nothing to put right. But a UI that crashed
        // while closing, or whose scripted run failed, must not look like a clean end to whoever started this.
        else if (supervisor.LastCode is not (null or 0)) exitCode = ExitCodes.UiEndedBadly;
        stop.CancelAfter(end == UiEnd.GaveUp ? TimeSpan.FromMilliseconds(500) : TimeSpan.Zero);
    }, CancellationToken.None);
}

await Task.WhenAll(server.RunAsync(stop.Token), SessionLoop.RunAsync(engine, world is null ? null : world.Step, stop.Token));
// However the Host was stopped, the desktop goes back first.
engine.Shutdown("host-stopping");
await uiTask;
// On a session desktop of its own, this Host starts nothing at its end: it would start where nobody can see it.
// The copy at the door does it, told by the exit code.
if (os.SessionDesktop)
{
    if (engine.View.LastError == "strict-failed") exitCode = ExitCodes.StrictFailed;
    else if (Volatile.Read(ref demoAsked)) exitCode = ExitCodes.DemoAsked;
}
// The desktop is back. The demo starts as its own program, with the same UI this Host was using.
else if (Volatile.Read(ref demoAsked)) RunDemoProgram();
// Last of all, with the desktop back: a version that was downloaded during this run installs itself once we are gone.
// Not before the PC goes down, though: an installation that a shutdown cuts short helps nobody. It waits for the next run.
else if (powerRequests.Waiting is null && updater.InstallOnExit()) log.Info("host.update-handed-over");
powerRequests.CarryOut(engine.View.State == SessionState.Desktop);
log.Info("host.stopped", ("code", exitCode));
return exitCode;

static string Word(bool ok) => ok ? "ok" : "FAILED";

void RunDemoProgram()
{
    string[] demoArgs = ["--demo", .. Option("--ui") is { } named ? ["--ui", named] : Array.Empty<string>(), .. Options("--ui-arg").SelectMany(a => new[] { "--ui-arg", a })];
    try
    {
        var info = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
        foreach (var argument in demoArgs) info.ArgumentList.Add(argument);
        using var started = System.Diagnostics.Process.Start(info);
        log.Info("demo.started", ("pid", started?.Id));
    }
    catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { log.Error("demo.start-failed", ("error", e)); }
}

string? Option(string name)
{
    var index = Array.IndexOf(args, name);
    return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
}

string[] Options(string name) => [.. args.Select((value, index) => (value, index)).Where(a => a.index > 0 && args[a.index - 1] == name).Select(a => a.value)];

/// <summary>What the Host's exit code tells whoever started it.</summary>
internal static class ExitCodes
{
    public const int Ok = 0, AlreadyRunning = 3, UiLost = 4;
    /// <summary>Everything was put back, but the UI ended with an error code at the very end.</summary>
    public const int UiEndedBadly = 5;
    /// <summary>From a Host on a session desktop to the copy at the door: start the demo now.</summary>
    public const int DemoAsked = 20;
    /// <summary>From a Host on a session desktop: Windows would not show that desktop. Nothing stayed changed.</summary>
    public const int StrictFailed = 24;

    /// <summary>The codes a Host ends with by its own decision. Anything else means it was ended or crashed.</summary>
    public static bool Expected(int code) => code is Ok or AlreadyRunning or UiLost or UiEndedBadly or DemoAsked or StrictFailed;
}

internal sealed class SignalHandlers : IDisposable
{
    private readonly List<PosixSignalRegistration> _registrations = [];

    public SignalHandlers(Action stop)
    {
        foreach (var signal in (PosixSignal[])[PosixSignal.SIGINT, PosixSignal.SIGTERM, PosixSignal.SIGHUP, PosixSignal.SIGQUIT])
            _registrations.Add(PosixSignalRegistration.Create(signal, context => { context.Cancel = true; stop(); }));
    }

    public void Dispose() => _registrations.ForEach(r => r.Dispose());
}
