// The Watchdog. Usage:
//   --restore                       Put the desktop back now and exit. Safe to run at any time.
//   --session ID --host-pid PID     Guard a session. Commands arrive on standard input, see WatchdogRunner.
// It takes no paths and no command lines from anyone.
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using App.Core;
using App.Core.Config;
using App.Core.Diagnostics;
using App.Core.Safety;
using App.Platform.Windows;

string? Value(string name) => Array.IndexOf(args, name) is >= 0 and var i && i + 1 < args.Length ? args[i + 1] : null;

var paths = AppPaths.Default();
var session = Value("--session") is { Length: > 0 and <= 32 } id && id.All(char.IsAsciiLetterOrDigit) ? id : "manual";
using var log = JsonLog.ToFile(paths.Logs, "watchdog", session);
var store = new SnapshotStore(paths.Snapshot);
// Started on a strict session's desktop, the Watchdog guards that desktop: its way back is to show the user's own.
var shell = WindowsPlatform.Shell();
using var shellResources = shell as IDisposable;
var display = new DisplayController();
var power = new PowerController();

try
{
    if (args.Contains("--restore"))
    {
        log.Info("watchdog.manual-restore", ("snapshot", store.Exists));
        return SystemRestorer.RestoreAndClear(store, shell, display, power, log).Shell
            ? WatchdogRunner.ExitClean : WatchdogRunner.ExitRestoreIncomplete;
    }
    if (!int.TryParse(Value("--host-pid"), out var hostPid)) return 2;

    Process? host = null;
    try { host = Process.GetProcessById(hostPid); }
    catch (ArgumentException) { } // Already gone. The runner then restores at once.

    var lines = new BlockingCollection<string?>();
    new Thread(() =>
    {
        try
        {
            using var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
            while (input.ReadLine() is { } line) lines.Add(line);
        }
        catch (IOException) { }
        lines.Add(null);
    }) { IsBackground = true, Name = "host-pipe" }.Start();
    using var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };

    var flags = FeatureFlags.Load(paths.Config);
    var runner = new WatchdogRunner(store, shell, display, power, log, TimeProvider.System,
        flags.GetMs(FeatureFlags.HeartbeatTimeoutMs), () => host is { HasExited: false }, () => host?.Kill());
    log.Info("watchdog.started", ("host", hostPid));
    var code = runner.Run(
        wait => !lines.TryTake(out var line, wait) ? new(WatchdogReadKind.Timeout)
            : line is null ? new(WatchdogReadKind.Closed) : new(WatchdogReadKind.Line, line),
        output.WriteLine);
    log.Info("watchdog.stopped", ("code", code));
    return code;
}
catch (Exception e)
{
    // Whatever went wrong in here, the user still gets the desktop back.
    log.Error("watchdog.crashed", ("error", e.ToString()));
    SystemRestorer.RestoreAndClear(store, shell, display, power, log);
    return 5;
}
