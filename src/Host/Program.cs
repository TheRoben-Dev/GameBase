using App.Core;
using App.Core.Config;
using App.Core.Diagnostics;
using App.Core.Focus;
using App.Core.Platform;
using App.Core.Safety;
using App.Core.Session;
using App.Core.Stores;
using App.Host;
using App.Platform.Sim;
using App.Protocol;
using System.Runtime.InteropServices;

const string Usage = """
    Options:
      --simulate     Run against a simulated Windows with a fake library. Works on macOS and Linux.
      --safe-mode    Never close Explorer or change system settings.
      --restore      Put the desktop back as it was before the last session, then exit.
      --self-test    Check each system feature and print pass, fail or skipped. Changes nothing.
                     Add --with-explorer to also close and restore Explorer once.
      --export-diagnostics [FILE]
                     Write one zip file with logs, settings and a system summary, with names and secrets removed,
                     and list what is in it. Nothing is sent anywhere.
      --replay FILE  Run a recorded focus timeline (logs/focus-*.jsonl) through the current window rules and
                     print what would be decided differently now. Add --rules FILE to try another rules file, and
                     --in-simulator to play the windows back in a simulated Windows with the whole session engine.
      --pipe NAME    Use another pipe name.
      --version      Print the version.
    """;

if (args.Contains("--version")) { Console.WriteLine($"{AppInfo.Name} {AppInfo.Version}"); return 0; }
if (args.Contains("--help")) { Console.WriteLine(Usage); return 0; }

var simulate = args.Contains("--simulate");
var pipeName = Option("--pipe") ?? AppInfo.PipeName();
var paths = AppPaths.Default();
var sessionId = Guid.NewGuid().ToString("N")[..12];
using var log = JsonLog.ToFile(paths.Logs, "host", sessionId);
var flags = FeatureFlags.Load(paths.Config, w => log.Warn("config", ("message", w)));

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
var os = world is not null ? SimPlatform.Create(world) : HostPlatform.Create(paths);
if (os is null)
{
    Console.Error.WriteLine("Real sessions need Windows. On this system, use --simulate.");
    return 2;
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
using var engine = new SessionEngine(os, safety, new(sessionId, args.Contains("--safe-mode")), flags,
    WindowClassifier.Load(paths.WindowRules, w => log.Warn("rules", ("message", w))), TimeProvider.System, log, new FocusTimeline(focusFile));

IReadOnlyList<IStoreProvider> stores = world is null ? [] : [new SimStore(world)];
// The simulator can't see real windows, so it gives the UI a window in its own world.
Func<Hello, (WindowHandle, int)>? mapUi = world is null ? null : _ =>
{
    var ui = world.StartProcess("ui");
    return (world.OpenWindow(ui.Pid, AppInfo.Name, "UI").Handle, ui.Pid);
};
var server = new HostServer(pipeName, sessionId, os.Name, engine, stores, log, mapUi, world is null ? null : world.Signal, diagnostics);

if (world is null)
{
    // A real session is over when the desktop is back. The Host then ends, and the UI closes with it.
    var entered = false;
    engine.Changed += view =>
    {
        if (view.State != SessionState.Desktop) entered = true;
        else if (entered) stop.CancelAfter(TimeSpan.FromSeconds(1));
    };
}

log.Info("host.started", ("version", AppInfo.Version), ("platform", os.Name), ("elevated", os.Elevated));
await server.LoadLibraryAsync(stop.Token);
Console.WriteLine($"{(simulate ? "Simulator host" : "Host")} ready on pipe '{pipeName}'. Press Ctrl+C to stop.");

await Task.WhenAll(server.RunAsync(stop.Token), SessionLoop.RunAsync(engine, world is null ? null : world.Step, stop.Token));
// However the Host was stopped, the desktop goes back first.
engine.Shutdown("host-stopping");
log.Info("host.stopped");
return 0;

static string Word(bool ok) => ok ? "ok" : "FAILED";

string? Option(string name)
{
    var index = Array.IndexOf(args, name);
    return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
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
