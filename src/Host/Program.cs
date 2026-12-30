using App.Core;
using App.Core.Config;
using App.Core.Diagnostics;
using App.Core.Focus;
using App.Core.Session;
using App.Host;
using App.Platform.Sim;

if (args.Contains("--version")) { Console.WriteLine($"{AppInfo.Name} {AppInfo.Version}"); return 0; }

if (!args.Contains("--simulate"))
{
    Console.Error.WriteLine($"Usage: {AppInfo.Name}.Host --simulate [--pipe NAME]");
    Console.Error.WriteLine("Real Windows sessions are enabled together with the Watchdog, so that no session can start without one.");
    return 2;
}

var pipeIndex = Array.IndexOf(args, "--pipe");
var pipeName = pipeIndex >= 0 && pipeIndex + 1 < args.Length ? args[pipeIndex + 1] : AppInfo.PipeName();
var paths = AppPaths.Default();
var sessionId = Guid.NewGuid().ToString("N")[..12];
using var log = JsonLog.ToFile(paths.Logs, "host", sessionId);
var flags = FeatureFlags.Load(paths.Config, w => log.Warn("config", ("message", w)));
using var focusFile = new StreamWriter(Path.Combine(paths.Logs, $"focus-{sessionId}.jsonl")) { AutoFlush = true };

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };

var world = new SimWorld(TimeProvider.System);
var platform = SimPlatform.Create(world);
using var engine = new SessionEngine(platform, flags, WindowClassifier.Load(paths.WindowRules, w => log.Warn("rules", ("message", w))),
    TimeProvider.System, log, new FocusTimeline(focusFile));
var server = new HostServer(pipeName, sessionId, platform.Name, engine, [new SimStore(world)], log, _ =>
{
    var ui = world.StartProcess("ui");
    return (world.OpenWindow(ui.Pid, AppInfo.Name, "UI").Handle, ui.Pid);
});

log.Info("host.started", ("version", AppInfo.Version), ("platform", platform.Name));
await server.LoadLibraryAsync(stop.Token);
Console.WriteLine($"Simulator host ready on pipe '{pipeName}'. Press Ctrl+C to stop.");

var loop = SessionLoop.RunAsync(engine, world.Step, stop.Token);
await Task.WhenAll(server.RunAsync(stop.Token), loop);
log.Info("host.stopped");
return 0;
